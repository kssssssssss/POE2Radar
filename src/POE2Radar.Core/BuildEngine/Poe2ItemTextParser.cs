using System.Globalization;
using System.Text.RegularExpressions;

namespace POE2Radar.Core.BuildEngine;

public enum Poe2ItemCategory
{
    Unknown,
    Equipment,
    Flask,
    Currency,
    Gem,
    QuestItem,
    Charm,
    Waystone,
}

public enum SafeCraftOrbKind
{
    None,
    Transmutation,
    Augmentation,
    Alchemy,
    Regal,
    Whetstone,
    ArmourerScrap,
    ArcanistEtcher,
}

public enum Poe2GemKind
{
    None,
    UncutSkill,
    UncutSupport,
    UncutSpirit,
    CutSkill,
    CutSupport,
    CutSpirit,
}

public sealed record ParsedPoe2Item(
    string RawText,
    string Name,
    string BaseType,
    string ItemClass,
    string Rarity,
    Poe2ItemCategory Category,
    EquipmentSlot? Slot,
    bool IsUnidentified,
    bool IsScrollOfWisdom,
    bool IsProtectedFromSale,
    EquipmentItem? Equipment,
    bool IsPermanentStatConsumable = false,
    SafeCraftOrbKind CraftOrbKind = SafeCraftOrbKind.None,
    bool IsHighValueProtectedCurrency = false,
    int ModLineCount = 0,
    int QualityPct = 0,
    Poe2GemKind GemKind = Poe2GemKind.None,
    int GemLevel = 0,
    int GemRequiredStr = 0,
    int GemRequiredDex = 0,
    int GemRequiredInt = 0,
    int FlaskRecoveryAmount = 0,
    int FlaskRequiredLevel = 1,
    bool FlaskHasInstantRecovery = false)
{
    public bool IsSellableGear =>
        !IsProtectedFromSale && !IsPermanentStatConsumable && Category is Poe2ItemCategory.Equipment or Poe2ItemCategory.Flask;

    public bool IsUncutGem =>
        GemKind is Poe2GemKind.UncutSkill or Poe2GemKind.UncutSupport or Poe2GemKind.UncutSpirit;

    public bool IsCutGem =>
        GemKind is Poe2GemKind.CutSkill or Poe2GemKind.CutSupport or Poe2GemKind.CutSpirit;

    /// <summary>
    /// Valuable or non-immediately-usable items that should be deposited into the player's town Stash
    /// rather than carried forever or sold: Uniques, High-Value Currencies, Runes/Essences/other non-scroll Currency,
    /// Gems, Waystones, and Charms (excludes Scrolls of Wisdom, Quest Items, Permanent Stat Consumables, and low-tier crafting orbs).
    /// </summary>
    public bool IsStashCandidate =>
        !IsScrollOfWisdom
        && !IsPermanentStatConsumable
        && Category != Poe2ItemCategory.QuestItem
        && (string.Equals(Rarity, "Unique", StringComparison.OrdinalIgnoreCase)
            || IsHighValueProtectedCurrency
            || (Category == Poe2ItemCategory.Currency && CraftOrbKind == SafeCraftOrbKind.None)
            || Category is Poe2ItemCategory.Gem or Poe2ItemCategory.Waystone or Poe2ItemCategory.Charm);
}

public sealed record VendorPurchaseDecision(
    bool ShouldBuy,
    EquipmentSlot TargetSlot,
    double PriorityScore,
    string ReasonZh,
    string ReasonEn,
    bool HasPremiumAffix = false);

public sealed record TownGearUpgradeDecision(
    bool ShouldEquip,
    EquipmentSlot TargetSlot,
    SwapVerdict Verdict,
    string ReasonZh,
    string ReasonEn,
    double ScoreDelta = 0.0);

/// <summary>
/// Pure-domain bilingual parser (EN / Traditional ZH / Simplified ZH) for Path of Exile 2's
/// native <c>Ctrl+C</c> clipboard item text, coupled with a build-aware upgrade comparator that
/// delegates directly to <see cref="EquipmentEvaluator.CompareSwap"/>.
/// </summary>
public static partial class Poe2ItemTextParser
{
    private static readonly string[] SeparatorMarkers = ["--------"];

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*[-~至到]\s*(\d+(?:\.\d+)?)")]
    private static partial Regex RangeRegex();

    [GeneratedRegex(@"[+\-]?\d+(?:\.\d+)?")]
    private static partial Regex NumberRegex();

    public static ParsedPoe2Item? Parse(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return null;

        var normalized = rawText.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (normalized.Length < 8)
            return null;

        var sections = normalized
            .Split(SeparatorMarkers, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(lines => lines.Length > 0)
            .ToList();

        if (sections.Count == 0)
            return null;

        var header = sections[0];
        var itemClass = "";
        var rarity = "Normal";
        var titleLines = new List<string>();

        foreach (var line in header)
        {
            if (TryReadPrefixedValue(line, ["Item Class:", "物品種類:", "物品種類：", "物品类别:", "物品类别："], out var cls))
                itemClass = cls;
            else if (TryReadPrefixedValue(line, ["Rarity:", "稀有度:", "稀有度："], out var rar))
                rarity = NormalizeRarity(rar);
            else
                titleLines.Add(line);
        }

        // Must look like a PoE2 Ctrl+C item card (Item Class or Rarity line present)
        if (string.IsNullOrWhiteSpace(itemClass) && !header.Any(l =>
                l.StartsWith("Rarity:", StringComparison.OrdinalIgnoreCase)
                || l.StartsWith("稀有度", StringComparison.Ordinal)))
        {
            return null;
        }

        var name = titleLines.Count > 0 ? titleLines[0] : "";
        var baseType = titleLines.Count > 1 ? titleLines[^1] : name;

        var isUnidentified = sections.Any(sec => sec.Any(IsUnidentifiedLine));
        var isScrollOfWisdom = ContainsAny(name, ["Scroll of Wisdom", "知識卷軸", "知识卷轴"])
            || ContainsAny(baseType, ["Scroll of Wisdom", "知識卷軸", "知识卷轴"]);

        var (category, slot, canonicalType, isTwoHanded) = ClassifyItemClass(itemClass, rarity, name, baseType, normalized);
        var (gemKind, gemLevel, gemReqStr, gemReqDex, gemReqInt) = ClassifyGem(category, itemClass, name, baseType, sections);
        if (gemKind != Poe2GemKind.None)
            category = Poe2ItemCategory.Gem;
        var isPermanentStatConsumable = DetectPermanentStatConsumable(category, name, baseType, normalized);
        var (craftOrbKind, isHighValueCurrency) = ClassifyCraftingCurrency(category, name, baseType);

        // Protect all Currency, Gems, Quest Items, Permanent Stat Consumables, Charms, Waystones, Scrolls of Wisdom, and Unique items from auto-sale
        var isProtected = isScrollOfWisdom
            || isPermanentStatConsumable
            || isHighValueCurrency
            || craftOrbKind != SafeCraftOrbKind.None
            || category is Poe2ItemCategory.Currency or Poe2ItemCategory.Gem or Poe2ItemCategory.QuestItem
                or Poe2ItemCategory.Charm or Poe2ItemCategory.Waystone or Poe2ItemCategory.Unknown
            || string.Equals(rarity, "Unique", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rarity, "Currency", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rarity, "Gem", StringComparison.OrdinalIgnoreCase);

        if (category == Poe2ItemCategory.Flask && slot is EquipmentSlot.LifeFlask or EquipmentSlot.ManaFlask)
        {
            var (recAmt, fReqLv, fInstant, fModCount) = ParseFlaskDetails(sections, slot.Value, name, baseType);
            return new ParsedPoe2Item(
                normalized, name, baseType, itemClass, rarity, category, slot,
                isUnidentified, isScrollOfWisdom, isProtected, Equipment: null,
                IsPermanentStatConsumable: isPermanentStatConsumable,
                CraftOrbKind: SafeCraftOrbKind.None,
                IsHighValueProtectedCurrency: false,
                ModLineCount: fModCount,
                FlaskRecoveryAmount: recAmt,
                FlaskRequiredLevel: fReqLv,
                FlaskHasInstantRecovery: fInstant);
        }

        if (category == Poe2ItemCategory.Charm && slot == EquipmentSlot.Charm1)
        {
            var (cReqLv, cModCount) = ParseCharmDetails(sections);
            return new ParsedPoe2Item(
                normalized, name, baseType, itemClass, rarity, category, slot,
                isUnidentified, isScrollOfWisdom, isProtected, Equipment: null,
                IsPermanentStatConsumable: isPermanentStatConsumable,
                CraftOrbKind: SafeCraftOrbKind.None,
                IsHighValueProtectedCurrency: false,
                ModLineCount: cModCount,
                FlaskRequiredLevel: cReqLv);
        }

        if (category != Poe2ItemCategory.Equipment || slot is null)
        {
            return new ParsedPoe2Item(
                normalized, name, baseType, itemClass, rarity, category, slot,
                isUnidentified, isScrollOfWisdom, isProtected, Equipment: null,
                IsPermanentStatConsumable: isPermanentStatConsumable,
                CraftOrbKind: craftOrbKind,
                IsHighValueProtectedCurrency: isHighValueCurrency,
                GemKind: gemKind,
                GemLevel: gemLevel,
                GemRequiredStr: gemReqStr,
                GemRequiredDex: gemReqDex,
                GemRequiredInt: gemReqInt);
        }

        // Parse numeric properties, requirements, granted skills, and explicit/implicit mods
        double physMin = 0, physMax = 0, elemMin = 0, elemMax = 0;
        double aps = 1.2, critChance = 5.0;
        bool hasWeaponDamage = false;
        double armour = 0, evasion = 0, energyShield = 0;
        int spirit = 0;
        int itemLevel = 1, reqLevel = 1, reqStr = 0, reqDex = 0, reqInt = 0;
        int sockets = 0, qualityPct = 0, modLineCount = 0;
        var grantedSkillIds = new List<string>();
        int grantedFreeMinions = 0;

        double life = 0, lifePct = 0, mana = 0, manaPct = 0, esFlat = 0, esPct = 0;
        double evFlat = 0, evPct = 0, armFlat = 0, armPct = 0;
        double fireRes = 0, coldRes = 0, lightRes = 0, chaosRes = 0;
        double moveSpeed = 0, atkSpeed = 0, castSpeed = 0, projSpeed = 0;
        double flatAtk = 0, flatSpell = 0, incDmg = 0, physDmgPct = 0, elemDmgPct = 0;
        double spellDmgPct = 0, minionDmgPct = 0, projDmgPct = 0, critBonus = 0;
        int str = 0, dex = 0, intel = 0;
        int projLevels = 0, spellLevels = 0, minionLevels = 0, allLevels = 0;
        double lifeRegen = 0, manaRegenPct = 0;

        for (int sIdx = 1; sIdx < sections.Count; sIdx++)
        {
            var sec = sections[sIdx];
            if (sec.Length == 0 || sec.Any(IsUnidentifiedLine))
                continue;

            var isReqSection = sec[0].StartsWith("Requirements", StringComparison.OrdinalIgnoreCase)
                || sec[0].StartsWith("需求", StringComparison.Ordinal);

            foreach (var rawLine in sec)
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;

                if (TryReadPrefixedValue(line, ["Item Level:", "物品等級:", "物品等級：", "物品等级:", "物品等级："], out var ilvlStr)
                    && TryReadFirstNumber(ilvlStr, out var ilvlVal))
                {
                    itemLevel = Math.Max(1, (int)Math.Round(ilvlVal));
                    continue;
                }

                if (isReqSection)
                {
                    if (TryReadPrefixedValue(line, ["Level:", "等級:", "等級：", "等级:", "等级："], out var lvStr) && TryReadFirstNumber(lvStr, out var lvVal))
                        reqLevel = Math.Max(1, (int)Math.Round(lvVal));
                    else if (TryReadPrefixedValue(line, ["Str:", "Strength:", "力量:", "力量："], out var strStr) && TryReadFirstNumber(strStr, out var strVal))
                        reqStr = Math.Max(0, (int)Math.Round(strVal));
                    else if (TryReadPrefixedValue(line, ["Dex:", "Dexterity:", "敏捷:", "敏捷："], out var dexStr) && TryReadFirstNumber(dexStr, out var dexVal))
                        reqDex = Math.Max(0, (int)Math.Round(dexVal));
                    else if (TryReadPrefixedValue(line, ["Int:", "Intelligence:", "智慧:", "智慧：", "智力:", "智力："], out var intStr) && TryReadFirstNumber(intStr, out var intVal))
                        reqInt = Math.Max(0, (int)Math.Round(intVal));
                    else
                    {
                        // Single-line requirements header (e.g. "需求: 等級 6, 力量 26" or "Requires Level 6, 26 Str")
                        if (ContainsAny(line, ["Level", "等級", "等级"]) && TryReadNumberAfter(line, ["Level", "等級", "等级"], out var rlv0))
                            reqLevel = Math.Max(reqLevel, (int)Math.Round(rlv0));
                        if (ContainsAny(line, ["Str", "Strength", "力量"]) && TryReadNumberAfter(line, ["Strength", "Str", "力量"], out var rstr0))
                            reqStr = Math.Max(reqStr, (int)Math.Round(rstr0));
                        if (ContainsAny(line, ["Dex", "Dexterity", "敏捷"]) && TryReadNumberAfter(line, ["Dexterity", "Dex", "敏捷"], out var rdex0))
                            reqDex = Math.Max(reqDex, (int)Math.Round(rdex0));
                        if (ContainsAny(line, ["Int", "Intelligence", "智慧", "智力"]) && TryReadNumberAfter(line, ["Intelligence", "Int", "智慧", "智力"], out var rint0))
                            reqInt = Math.Max(reqInt, (int)Math.Round(rint0));
                    }
                    continue;
                }

                // Inline single-line requirements (e.g. "Requires Level 4, 12 Dex" or "需求: 等級 6, 力量 26")
                if (line.StartsWith("Requires ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("需求", StringComparison.Ordinal))
                {
                    if (ContainsAny(line, ["Level", "等級", "等级"]) && TryReadNumberAfter(line, ["Level", "等級", "等级"], out var rlv))
                        reqLevel = Math.Max(reqLevel, (int)Math.Round(rlv));
                    if (ContainsAny(line, ["Str", "Strength", "力量"]) && TryReadNumberAfter(line, ["Strength", "Str", "力量"], out var rstr))
                        reqStr = Math.Max(reqStr, (int)Math.Round(rstr));
                    if (ContainsAny(line, ["Dex", "Dexterity", "敏捷"]) && TryReadNumberAfter(line, ["Dexterity", "Dex", "敏捷"], out var rdex))
                        reqDex = Math.Max(reqDex, (int)Math.Round(rdex));
                    if (ContainsAny(line, ["Int", "Intelligence", "智慧", "智力"]) && TryReadNumberAfter(line, ["Intelligence", "Int", "智慧", "智力"], out var rint))
                        reqInt = Math.Max(reqInt, (int)Math.Round(rint));
                    continue;
                }

                if (TryReadPrefixedValue(line, ["Quality:", "品質:", "品質：", "品质:", "品质："], out var qualStr)
                    && TryReadFirstNumber(qualStr, out var qualVal))
                {
                    qualityPct = Math.Clamp((int)Math.Round(qualVal), 0, 30);
                    continue;
                }

                if (TryReadPrefixedValue(line, ["Sockets:", "插槽:", "插槽："], out var sockStr))
                {
                    sockets = Math.Max(sockets, sockStr.Count(c => char.IsLetter(c)));
                    continue;
                }

                // Weapon properties
                if (TryReadPrefixedValue(line, ["Physical Damage:", "物理傷害:", "物理傷害：", "物理伤害:", "物理伤害："], out var pdStr))
                {
                    foreach (Match m in RangeRegex().Matches(pdStr))
                    {
                        physMin += ParseDouble(m.Groups[1].Value);
                        physMax += ParseDouble(m.Groups[2].Value);
                        hasWeaponDamage = true;
                    }
                    continue;
                }
                if (TryReadPrefixedValue(line, ["Elemental Damage:", "元素傷害:", "元素傷害：", "元素伤害:", "元素伤害：",
                    "Fire Damage:", "火焰傷害:", "火焰伤害:", "Cold Damage:", "冰冷傷害:", "冰冷伤害:",
                    "Lightning Damage:", "閃電傷害:", "闪电伤害:", "Chaos Damage:", "混沌傷害:", "混沌伤害:"], out var edStr))
                {
                    foreach (Match m in RangeRegex().Matches(edStr))
                    {
                        elemMin += ParseDouble(m.Groups[1].Value);
                        elemMax += ParseDouble(m.Groups[2].Value);
                        hasWeaponDamage = true;
                    }
                    continue;
                }
                if (TryReadPrefixedValue(line, ["Attacks per Second:", "每秒攻擊次數:", "每秒攻擊次數：", "每秒攻击次数:", "每秒攻击次数："], out var apsStr)
                    && TryReadFirstNumber(apsStr, out var apsVal) && apsVal is >= 0.3 and <= 10.0)
                {
                    aps = apsVal;
                    continue;
                }
                if (TryReadPrefixedValue(line, ["Critical Hit Chance:", "Critical Strike Chance:", "暴擊率:", "暴擊率：", "暴击率:", "暴击率："], out var critStr)
                    && TryReadFirstNumber(critStr, out var critVal) && critVal is >= 0.5 and <= 100.0)
                {
                    critChance = critVal;
                    continue;
                }

                // Base defences & Spirit header lines
                if (TryReadPrefixedValue(line, ["Armour:", "護甲:", "護甲：", "护甲:", "护甲："], out var armStr) && TryReadFirstNumber(armStr, out var armV))
                {
                    armour = Math.Max(armour, armV);
                    continue;
                }
                if (TryReadPrefixedValue(line, ["Evasion Rating:", "閃避值:", "閃避值：", "闪避值:", "闪避值："], out var evStr) && TryReadFirstNumber(evStr, out var evV))
                {
                    evasion = Math.Max(evasion, evV);
                    continue;
                }
                if (TryReadPrefixedValue(line, ["Energy Shield:", "能量護盾:", "能量護盾：", "能量护盾:", "能量护盾："], out var esStr) && TryReadFirstNumber(esStr, out var esV))
                {
                    energyShield = Math.Max(energyShield, esV);
                    continue;
                }
                if (TryReadPrefixedValue(line, ["Spirit:", "精魂:", "精魂："], out var spStr) && TryReadFirstNumber(spStr, out var spV))
                {
                    spirit = Math.Max(spirit, (int)Math.Round(spV));
                    continue;
                }

                // Granted skills (critical for Witch Minion Rattling Sceptres!)
                if (ContainsAny(line, ["Grants Skill", "賦予技能", "赋予技能"]))
                {
                    if (ContainsAny(line, ["Skeletal Warrior", "骷髏戰士", "骷髅战士"]))
                    {
                        if (!grantedSkillIds.Contains("skeletal_warrior"))
                            grantedSkillIds.Add("skeletal_warrior");
                        grantedFreeMinions = Math.Max(grantedFreeMinions, 2);
                    }
                    else if (ContainsAny(line, ["Skeletal", "骷髏", "骷髅", "Minion", "召喚", "召唤"]))
                    {
                        if (!grantedSkillIds.Contains("item_minion_skill"))
                            grantedSkillIds.Add("item_minion_skill");
                        grantedFreeMinions = Math.Max(grantedFreeMinions, 1);
                    }
                    continue;
                }

                // Explicit / implicit affix lines (EN + ZH-TW + ZH-CN)
                if (!line.StartsWith("Item Level", StringComparison.OrdinalIgnoreCase)
                    && !line.StartsWith("物品等級", StringComparison.Ordinal)
                    && !line.StartsWith("物品等级", StringComparison.Ordinal)
                    && !line.Contains("(implicit)", StringComparison.OrdinalIgnoreCase)
                    && !line.Contains("(固定詞綴)", StringComparison.Ordinal)
                    && !line.Contains("(固定词缀)", StringComparison.Ordinal)
                    && !line.StartsWith("Note:", StringComparison.OrdinalIgnoreCase)
                    && NumberRegex().IsMatch(line))
                {
                    modLineCount++;
                }
                ParseModLine(
                    line,
                    ref life, ref lifePct, ref mana, ref manaPct, ref esFlat, ref esPct,
                    ref evFlat, ref evPct, ref armFlat, ref armPct,
                    ref fireRes, ref coldRes, ref lightRes, ref chaosRes,
                    ref moveSpeed, ref spirit, ref atkSpeed, ref castSpeed, ref projSpeed,
                    ref flatAtk, ref flatSpell, ref incDmg, ref physDmgPct, ref elemDmgPct,
                    ref spellDmgPct, ref minionDmgPct, ref projDmgPct, ref critBonus,
                    ref str, ref dex, ref intel,
                    ref projLevels, ref spellLevels, ref minionLevels, ref allLevels,
                    ref lifeRegen, ref manaRegenPct);
            }
        }

        // Rattling Sceptre base type check (grants free Skeletal Warriors even if header phrasing varies)
        if (ContainsAny(baseType, ["Rattling Sceptre", "雜響權杖", "杂响权杖", "震顫權杖", "震颤权杖"]) && grantedFreeMinions == 0)
        {
            grantedSkillIds.Add("skeletal_warrior");
            grantedFreeMinions = 2;
        }

        var isWeaponSlot = slot is EquipmentSlot.MainHand || hasWeaponDamage;
        WeaponDamageProfile? weaponProfile = isWeaponSlot && hasWeaponDamage
            ? new WeaponDamageProfile(physMin, physMax, elemMin, elemMax, aps, critChance)
            : null;

        var stats = new StatBlock
        {
            Strength = str,
            Dexterity = dex,
            Intelligence = intel,
            Life = life,
            LifePct = lifePct,
            Mana = mana,
            ManaPct = manaPct,
            EnergyShield = energyShield + esFlat,
            EnergyShieldPct = esPct,
            Evasion = evasion + evFlat,
            EvasionPct = evPct,
            Armour = armour + armFlat,
            ArmourPct = armPct,
            FireRes = fireRes,
            ColdRes = coldRes,
            LightningRes = lightRes,
            ChaosRes = chaosRes,
            MovementSpeedPct = moveSpeed,
            Spirit = spirit,
            AttackSpeedPct = atkSpeed,
            CastSpeedPct = castSpeed,
            ProjectileSpeedPct = projSpeed,
            FlatAddedAttackDamage = flatAtk,
            FlatAddedSpellDamage = flatSpell,
            IncreasedDamagePct = incDmg,
            PhysicalDamagePct = physDmgPct,
            ElementalDamagePct = elemDmgPct,
            ProjectileDamagePct = projDmgPct,
            SpellDamagePct = spellDmgPct,
            MinionDamagePct = minionDmgPct,
            CritDamageBonusPct = critBonus,
            ProjectileSkillLevels = projLevels,
            SpellSkillLevels = spellLevels,
            MinionSkillLevels = minionLevels,
            AllSkillLevels = allLevels,
            LifeRegenPerSec = lifeRegen,
            ManaRegenPct = manaRegenPct,
        };

        var equipItem = new EquipmentItem
        {
            Id = $"{slot}:{baseType}",
            Name = name,
            NameZh = name,
            Slot = slot.Value,
            ItemType = canonicalType,
            ItemLevel = itemLevel,
            RequiredLevel = reqLevel,
            RequiredAttributes = new AttributeSet(reqStr, reqDex, reqInt),
            Stats = stats,
            Weapon = weaponProfile,
            IsTwoHanded = isTwoHanded,
            GrantedSkillIds = grantedSkillIds,
            GrantedFreeMinionCount = grantedFreeMinions,
        };

        return new ParsedPoe2Item(
            normalized, name, baseType, itemClass, rarity, category, slot,
            isUnidentified, isScrollOfWisdom, isProtected, equipItem,
            IsPermanentStatConsumable: false,
            CraftOrbKind: SafeCraftOrbKind.None,
            IsHighValueProtectedCurrency: false,
            ModLineCount: modLineCount,
            QualityPct: qualityPct);
    }

    private static (int RecoveryAmount, int RequiredLevel, bool HasInstant, int ModCount) ParseFlaskDetails(
        List<string[]> sections,
        EquipmentSlot slot,
        string name,
        string baseType)
    {
        int recovery = 0;
        int reqLevel = 1;
        bool hasInstant = false;
        int modCount = 0;
        var targetKeywords = slot == EquipmentSlot.LifeFlask
            ? new[] { "Life", "生命" }
            : new[] { "Mana", "魔力" };

        for (int sIdx = 1; sIdx < sections.Count; sIdx++)
        {
            var sec = sections[sIdx];
            if (sec.Length == 0 || sec.Any(IsUnidentifiedLine)) continue;
            var isReqSection = sec[0].StartsWith("Requirements", StringComparison.OrdinalIgnoreCase)
                || sec[0].StartsWith("需求", StringComparison.Ordinal);

            foreach (var rawLine in sec)
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;

                if (isReqSection || line.StartsWith("Requires ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("需求", StringComparison.Ordinal))
                {
                    if (ContainsAny(line, ["Level", "等級", "等级"]) && TryReadNumberAfter(line, ["Level", "等級", "等级"], out var rlv))
                        reqLevel = Math.Max(reqLevel, (int)Math.Round(rlv));
                    continue;
                }

                // EN: "Recovers 130 Life over 3 Seconds" | ZH: "在 3 秒內恢復 130 生命" / "恢復 130 (augmented) 生命" / "回復 75 魔力"
                if (ContainsAny(line, ["Recovers", "恢復", "恢复", "回復", "回复"]) && ContainsAny(line, targetKeywords))
                {
                    if (TryReadNumberAfter(line, ["Recovers", "恢復", "恢复", "回復", "回复"], out var rAmt) && rAmt >= 15)
                        recovery = Math.Max(recovery, (int)Math.Round(rAmt));
                    continue;
                }

                if (ContainsAny(line, ["Instant Recovery", "Instant", "立即恢復", "立即恢复", "立即回復", "即時恢復"]))
                    hasInstant = true;

                if (line.StartsWith("{", StringComparison.Ordinal) || line.Contains('%') || line.StartsWith("+", StringComparison.Ordinal))
                    modCount++;
            }
        }

        // Base-type tier fallback when recovery text format varies across locales
        if (recovery <= 0)
        {
            var combined = $"{name} {baseType}";
            recovery = ContainsAny(combined, ["Ultimate", "終極", "终极"]) ? 920
                : ContainsAny(combined, ["Transcendent", "超凡"]) ? 700
                : ContainsAny(combined, ["Gargantuan", "龐大", "庞大"]) ? 550
                : ContainsAny(combined, ["Colossal", "巨像", "超巨"]) ? 430
                : ContainsAny(combined, ["Giant", "巨型"]) ? 310
                : ContainsAny(combined, ["Grand", "宏偉", "宏伟", "大型"]) ? 230
                : ContainsAny(combined, ["Greater", "良質", "良质", "優質", "优质", "高階", "高阶"]) ? 160
                : ContainsAny(combined, ["Medium", "中型"]) ? 110
                : ContainsAny(combined, ["Lesser", "小型", "次級", "次级"]) ? 70
                : 50;
        }

        return (recovery, reqLevel, hasInstant, modCount);
    }

    private static TownGearUpgradeDecision EvaluateFlaskUpgrade(
        CharacterState baseCharacter,
        ParsedPoe2Item candidate,
        ParsedPoe2Item? equipped)
    {
        var slot = candidate.Slot!.Value;
        var charLevel = Math.Max(1, baseCharacter.Level);
        if (candidate.FlaskRequiredLevel > charLevel)
        {
            return new TownGearUpgradeDecision(false, slot, SwapVerdict.BlockedByRequirements,
                $"药剂需求等级 {candidate.FlaskRequiredLevel} 高于当前角色等级 {charLevel}",
                $"Flask requires Lv {candidate.FlaskRequiredLevel} > current Lv {charLevel}");
        }

        double ScoreFlask(ParsedPoe2Item? f)
        {
            if (f is null) return 0.0;
            var s = (double)f.FlaskRecoveryAmount;
            if (f.FlaskHasInstantRecovery) s += Math.Max(25.0, f.FlaskRecoveryAmount * 0.25);
            if (string.Equals(f.Rarity, "Unique", StringComparison.OrdinalIgnoreCase)) s += 60.0;
            else if (string.Equals(f.Rarity, "Magic", StringComparison.OrdinalIgnoreCase)) s += 14.0 + Math.Min(20.0, f.ModLineCount * 6.0);
            return s;
        }

        var candScore = ScoreFlask(candidate);
        var curScore = ScoreFlask(equipped);
        var delta = candScore - curScore;
        var recGain = candidate.FlaskRecoveryAmount - (equipped?.FlaskRecoveryAmount ?? 0);

        // Require a real recovery tier jump (+25 or +18%) OR empty slot OR Magic/Instant upgrade on equal/better recovery
        var isClearUpgrade = equipped is null
            || (recGain >= 25 && delta >= 20.0)
            || (equipped.FlaskRecoveryAmount > 0 && recGain >= equipped.FlaskRecoveryAmount * 0.18 && delta >= 18.0)
            || (recGain >= 0 && delta >= 18.0);

        if (isClearUpgrade)
        {
            return new TownGearUpgradeDecision(true, slot, SwapVerdict.Upgrade,
                $"恢复量 {equipped?.FlaskRecoveryAmount ?? 0}->{candidate.FlaskRecoveryAmount} (综合 +{delta:F0})",
                $"Recovery {equipped?.FlaskRecoveryAmount ?? 0}->{candidate.FlaskRecoveryAmount} (+{delta:F0})",
                delta);
        }

        return new TownGearUpgradeDecision(false, slot, SwapVerdict.Downgrade,
            $"药剂恢复量未显著高于当前 ({candidate.FlaskRecoveryAmount} vs {equipped?.FlaskRecoveryAmount ?? 0})",
            $"Flask not an upgrade ({candidate.FlaskRecoveryAmount} vs {equipped?.FlaskRecoveryAmount ?? 0})",
            delta);
    }

    private static (int RequiredLevel, int ModCount) ParseCharmDetails(List<string[]> sections)
    {
        int reqLevel = 1;
        int modCount = 0;
        for (int sIdx = 1; sIdx < sections.Count; sIdx++)
        {
            var sec = sections[sIdx];
            if (sec.Length == 0 || sec.Any(IsUnidentifiedLine)) continue;
            var isReqSection = sec[0].StartsWith("Requirements", StringComparison.OrdinalIgnoreCase)
                || sec[0].StartsWith("需求", StringComparison.Ordinal);

            foreach (var rawLine in sec)
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;
                if (isReqSection)
                {
                    if (TryReadPrefixedValue(line, ["Level:", "等級:", "等級：", "等级:", "等级："], out var lvStr)
                        && TryReadFirstNumber(lvStr, out var lvVal))
                        reqLevel = Math.Max(reqLevel, (int)Math.Round(lvVal));
                    else if (ContainsAny(line, ["Level", "等級", "等级"])
                        && TryReadNumberAfter(line, ["Level", "等級", "等级"], out var rlv0))
                        reqLevel = Math.Max(reqLevel, (int)Math.Round(rlv0));
                    continue;
                }
                if ((line.StartsWith("Requires ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("需求", StringComparison.Ordinal))
                    && ContainsAny(line, ["Level", "等級", "等级"])
                    && TryReadNumberAfter(line, ["Level", "等級", "等级"], out var rlv))
                {
                    reqLevel = Math.Max(reqLevel, (int)Math.Round(rlv));
                    continue;
                }
                if (line.StartsWith("Item Level:", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("物品等級", StringComparison.Ordinal)
                    || line.StartsWith("物品等级", StringComparison.Ordinal)
                    || line.StartsWith("Lasts ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("持續 ", StringComparison.Ordinal)
                    || line.StartsWith("持续 ", StringComparison.Ordinal)
                    || line.StartsWith("Consumes ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("消耗 ", StringComparison.Ordinal)
                    || line.StartsWith("Currently has ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("目前有 ", StringComparison.Ordinal)
                    || line.StartsWith("Used when ", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("當你", StringComparison.Ordinal)
                    || line.StartsWith("当你", StringComparison.Ordinal)
                    || line.StartsWith("Automatically used", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (ContainsAny(line, ["%", "+", "increased", "reduced", "more", "Guard", "Charge", "Duration", "增加", "減少", "减少", "充能", "持續", "持续", "抗性", "護盾", "护盾"]))
                    modCount++;
            }
        }
        return (reqLevel, modCount);
    }

    private static double ScoreCharm(ParsedPoe2Item? charm)
    {
        if (charm is null) return 0.0;
        var combined = $"{charm.Name} {charm.BaseType} {charm.RawText}";
        double score = 50.0;

        // Prioritize campaign Boss-killer defensive Charms: Freeze immunity & Cold/Fire/Lightning/Chaos Resistance
        if (ContainsAny(combined, ["Thawing", "解凍", "解冻", "Frozen", "冰凍", "冰冻"]))
            score = Math.Max(score, 100.0);
        else if (ContainsAny(combined, ["Sapphire", "藍寶石", "蓝宝石", "藍玉", "蓝玉", "Cold Resistance", "冰冷抗性", "冰抗"]))
            score = Math.Max(score, 94.0);
        else if (ContainsAny(combined, ["Ruby", "紅玉", "红玉", "紅寶石", "红宝石", "Fire Resistance", "火焰抗性", "火抗"]))
            score = Math.Max(score, 86.0);
        else if (ContainsAny(combined, ["Topaz", "黃玉", "黄玉", "Lightning Resistance", "閃電抗性", "闪电抗性"]))
            score = Math.Max(score, 82.0);
        else if (ContainsAny(combined, ["Amethyst", "紫晶", "Chaos Resistance", "混沌抗性"]))
            score = Math.Max(score, 80.0);
        else if (ContainsAny(combined, ["Stone", "堅石", "坚石", "Staunching", "止血", "Antidote", "解毒", "Grounding", "避雷", "Dousing", "滅火", "灭火", "Silver", "白銀", "白银", "Golden", "黃金", "黄金"]))
            score = Math.Max(score, 72.0);

        if (string.Equals(charm.Rarity, "Unique", StringComparison.OrdinalIgnoreCase))
            score += 45.0;
        else if (string.Equals(charm.Rarity, "Magic", StringComparison.OrdinalIgnoreCase))
            score += 16.0 + Math.Min(24.0, charm.ModLineCount * 6.0);

        return score;
    }

    private static TownGearUpgradeDecision EvaluateCharmUpgrade(
        CharacterState baseCharacter,
        ParsedPoe2Item candidate,
        ParsedPoe2Item? equipped)
    {
        var slot = candidate.Slot ?? EquipmentSlot.Charm1;
        var charLevel = Math.Max(1, baseCharacter.Level);
        if (candidate.FlaskRequiredLevel > charLevel)
        {
            return new TownGearUpgradeDecision(false, slot, SwapVerdict.BlockedByRequirements,
                $"护符需求等级 {candidate.FlaskRequiredLevel} 高于当前角色等级 {charLevel}",
                $"Charm requires Lv {candidate.FlaskRequiredLevel} > current Lv {charLevel}");
        }

        var candScore = ScoreCharm(candidate);
        var curScore = ScoreCharm(equipped);
        var delta = candScore - curScore;

        if (equipped is null || delta >= 12.0)
        {
            return new TownGearUpgradeDecision(true, slot, SwapVerdict.Upgrade,
                equipped is null
                    ? $"补齐空护符槽: {candidate.Name} (评分 {candScore:F0})"
                    : $"护符评分 {curScore:F0}->{candScore:F0} (+{delta:F0})",
                equipped is null
                    ? $"Fill empty charm slot: {candidate.Name} (score {candScore:F0})"
                    : $"Charm score {curScore:F0}->{candScore:F0} (+{delta:F0})",
                delta);
        }

        return new TownGearUpgradeDecision(false, slot, SwapVerdict.Downgrade,
            $"护符未优于当前已装备护符 ({candScore:F0} vs {curScore:F0})",
            $"Charm not an upgrade ({candScore:F0} vs {curScore:F0})",
            delta);
    }

    private static (Poe2GemKind Kind, int GemLevel, int ReqStr, int ReqDex, int ReqInt) ClassifyGem(
        Poe2ItemCategory category,
        string itemClass,
        string name,
        string baseType,
        List<string[]> sections)
    {
        var combinedHeader = $"{itemClass} {name} {baseType}";
        var looksUncut = ContainsAny(combinedHeader, [
            "Uncut Skill Gem", "Uncut Support Gem", "Uncut Spirit Gem", "Uncut Buff Gem",
            "未切割", "未銘刻", "未铭刻"
        ]);
        if (category != Poe2ItemCategory.Gem && !looksUncut)
            return (Poe2GemKind.None, 0, 0, 0, 0);

        Poe2GemKind kind;
        if (looksUncut)
        {
            if (ContainsAny(combinedHeader, ["Support", "輔助", "辅助"]))
                kind = Poe2GemKind.UncutSupport;
            else if (ContainsAny(combinedHeader, ["Spirit", "Buff", "精魂", "增益"]))
                kind = Poe2GemKind.UncutSpirit;
            else
                kind = Poe2GemKind.UncutSkill;
        }
        else if (ContainsAny(itemClass, ["Support", "輔助", "辅助"]) || ContainsAny(name, ["Support Gem", "輔助寶石", "辅助宝石"]))
        {
            kind = Poe2GemKind.CutSupport;
        }
        else if (ContainsAny(itemClass, ["Spirit", "Buff", "精魂", "增益"]))
        {
            kind = Poe2GemKind.CutSpirit;
        }
        else
        {
            kind = Poe2GemKind.CutSkill;
        }

        int gemLevel = 1;
        if (TryReadNumberAfter(combinedHeader, ["Level", "等級", "等级"], out var headerLvVal) && headerLvVal >= 1)
            gemLevel = Math.Max(1, (int)Math.Round(headerLvVal));
        int reqStr = 0, reqDex = 0, reqInt = 0;
        for (int sIdx = 1; sIdx < sections.Count; sIdx++)
        {
            var sec = sections[sIdx];
            var isReqSection = sec.Length > 0
                && (sec[0].StartsWith("Requirements", StringComparison.OrdinalIgnoreCase)
                    || sec[0].StartsWith("需求", StringComparison.Ordinal));
            foreach (var rawLine in sec)
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;

                // Gem level / uncut level ("Level: 1", "等級: 3", "Skill Gem Level: 5", "技能寶石等級: 3")
                if (!isReqSection
                    && TryReadPrefixedValue(line, [
                        "Level:", "等級:", "等級：", "等级:", "等级：",
                        "Skill Gem Level:", "技能寶石等級:", "技能寶石等級：", "技能宝石等级:", "技能宝石等级：",
                        "Support Gem Level:", "輔助寶石等級:", "輔助寶石等級：", "辅助宝石等级:", "辅助宝石等级：",
                        "Spirit Gem Level:", "精魂寶石等級:", "精魂寶石等級：", "精魂宝石等级:", "精魂宝石等级："
                    ], out var lvStr)
                    && TryReadFirstNumber(lvStr, out var lvVal))
                {
                    gemLevel = Math.Max(1, (int)Math.Round(lvVal));
                }
                else if (isReqSection)
                {
                    if (TryReadPrefixedValue(line, ["Str:", "Strength:", "力量:", "力量："], out var sStr) && TryReadFirstNumber(sStr, out var sv))
                        reqStr = Math.Max(reqStr, (int)Math.Round(sv));
                    else if (TryReadPrefixedValue(line, ["Dex:", "Dexterity:", "敏捷:", "敏捷："], out var dStr) && TryReadFirstNumber(dStr, out var dv))
                        reqDex = Math.Max(reqDex, (int)Math.Round(dv));
                    else if (TryReadPrefixedValue(line, ["Int:", "Intelligence:", "智慧:", "智慧：", "智力:", "智力："], out var iStr) && TryReadFirstNumber(iStr, out var iv))
                        reqInt = Math.Max(reqInt, (int)Math.Round(iv));
                }
                else if (ContainsAny(line, ["Reservation:", "保留:", "保留：", "精魂保留", "Spirit:"])
                         && kind == Poe2GemKind.CutSkill)
                {
                    kind = Poe2GemKind.CutSpirit;
                }
                else if (ContainsAny(line, ["Requires:", "需求:"]) || line.StartsWith("Requires ", StringComparison.OrdinalIgnoreCase))
                {
                    if (ContainsAny(line, ["Str", "Strength", "力量"]) && TryReadNumberAfter(line, ["Str", "Strength", "力量"], out var rvS))
                        reqStr = Math.Max(reqStr, (int)Math.Round(rvS));
                    if (ContainsAny(line, ["Dex", "Dexterity", "敏捷"]) && TryReadNumberAfter(line, ["Dex", "Dexterity", "敏捷"], out var rvD))
                        reqDex = Math.Max(reqDex, (int)Math.Round(rvD));
                    if (ContainsAny(line, ["Int", "Intelligence", "智慧", "智力"]) && TryReadNumberAfter(line, ["Int", "Intelligence", "智慧", "智力"], out var rvI))
                        reqInt = Math.Max(reqInt, (int)Math.Round(rvI));
                }
            }
        }

        // Support gem attribute color hint ("+5 Strength" / "力量輔助" / "智慧輔助" / "敏捷輔助")
        if (kind == Poe2GemKind.CutSupport && reqStr == 0 && reqDex == 0 && reqInt == 0)
        {
            var full = string.Join("\n", sections.SelectMany(s => s));
            if (ContainsAny(full, ["Strength Support", "力量輔助", "力量辅助"])) reqStr = 5;
            else if (ContainsAny(full, ["Dexterity Support", "敏捷輔助", "敏捷辅助"])) reqDex = 5;
            else if (ContainsAny(full, ["Intelligence Support", "智慧輔助", "智力辅助"])) reqInt = 5;
        }

        return (kind, gemLevel, reqStr, reqDex, reqInt);
    }

    private static bool DetectPermanentStatConsumable(Poe2ItemCategory category, string name, string baseType, string rawText)
    {
        if (category is Poe2ItemCategory.Equipment or Poe2ItemCategory.Flask or Poe2ItemCategory.Currency
            or Poe2ItemCategory.Gem or Poe2ItemCategory.Charm or Poe2ItemCategory.Waystone)
            return false;
        var title = $"{name} {baseType}";
        if (ContainsAny(title, [
            "Head of the Winter Wolf", "凜冬狼的頭顱", "凛冬狼的头颅",
            "Book of Specialisation", "專精之書", "专精之书",
            "Lesser Candlemass", "Candlemass", "烈焰紅寶石", "烈焰红宝石",
            "Venom Draught", "毒液藥劑", "毒液药剂",
            "Gembloom Skull", "寶石花顱骨", "宝石花颅骨",
            "Sacrificial Heart", "祭品之心",
            "Djinns' Seal", "Spirit Skull"
        ]))
            return true;

        var hasRightClick = ContainsAny(rawText, ["Right click", "Right-click", "右鍵點擊", "右键点击", "點擊右鍵", "点击右键"]);
        var hasPermanentWording = ContainsAny(rawText, ["permanently", "永久"]);
        var hasPermStat = ContainsAny(rawText, [
            "Cold Resistance", "冰冷抗性", "Fire Resistance", "火焰抗性",
            "Lightning Resistance", "閃電抗性", "闪电抗性", "maximum Life", "最大生命",
            "Spirit", "精魂", "Passive Skill", "Weapon Set Skill", "天賦點", "天赋点", "技能點", "技能点"
        ]);
        return hasRightClick && hasPermanentWording && hasPermStat;
    }

    private static (SafeCraftOrbKind Orb, bool IsHighValueProtected) ClassifyCraftingCurrency(
        Poe2ItemCategory category, string name, string baseType)
    {
        if (category is not (Poe2ItemCategory.Currency or Poe2ItemCategory.Unknown))
            return (SafeCraftOrbKind.None, false);

        var title = $"{name} {baseType}";
        // Strictly protect rare / precious endgame currencies from any automatic spending!
        if (ContainsAny(title, [
            "Mirror of Kalandra", "卡蘭德的魔鏡", "卡兰德的魔镜", "魔鏡", "魔镜",
            "Divine Orb", "神聖石", "神圣石",
            "Chaos Orb", "混沌石",
            "Exalted Orb", "崇高石",
            "Orb of Annulment", "無效石", "无效石", "剝離石", "剥离石",
            "Orb of Chance", "機會石", "机会石",
            "Vaal Orb", "瓦爾寶珠", "瓦尔宝珠",
            "Hinekora", "海妮科拉", "Fracturing", "破裂石"
        ]))
            return (SafeCraftOrbKind.None, true);

        if (category != Poe2ItemCategory.Currency && !ContainsAny(title, ["Orb", "石", "磨刀", "護甲片", "护甲片", "蝕刻", "蚀刻"]))
            return (SafeCraftOrbKind.None, false);

        // Exclude PoE2's rare Greater / Perfect tiered orbs (e.g. Greater/Perfect Transmutation, Augmentation, Regal)
        // so they are NEVER consumed as cheap low-tier campaign crafting currency.
        if (ContainsAny(title, ["Greater", "Perfect", "高階", "高阶", "完美"]))
            return (SafeCraftOrbKind.None, true);

        // Low-tier deterministic campaign upgrade currencies (zero downside on Normal/Magic/low-quality gear)
        if (ContainsAny(title, ["Orb of Transmutation", "蛻變石", "蜕变石"]))
            return (SafeCraftOrbKind.Transmutation, false);
        if (ContainsAny(title, ["Orb of Augmentation", "增幅石"]))
            return (SafeCraftOrbKind.Augmentation, false);
        if (ContainsAny(title, ["Orb of Alchemy", "點金石", "点金石"]))
            return (SafeCraftOrbKind.Alchemy, false);
        if (ContainsAny(title, ["Regal Orb", "富豪石"]))
            return (SafeCraftOrbKind.Regal, false);
        if (ContainsAny(title, ["Blacksmith's Whetstone", "磨刀石"]))
            return (SafeCraftOrbKind.Whetstone, false);
        if (ContainsAny(title, ["Armourer's Scrap", "護甲片", "护甲片"]))
            return (SafeCraftOrbKind.ArmourerScrap, false);
        if (ContainsAny(title, ["Arcanist's Etcher", "奧術師蝕刻師", "奥术师蚀刻师"]))
            return (SafeCraftOrbKind.ArcanistEtcher, false);

        return (SafeCraftOrbKind.None, false);
    }

    /// <summary>
    /// Evaluates whether a vendor shop item is worth spending Gold on for the active build:
    /// prioritizes campaign power spikes (+Skill Levels, Movement Speed Boots, +Spirit Sceptres/Armour,
    /// strong weapon/life/resistance upgrades) while respecting class compatibility, level requirements, and Gold budget.
    /// </summary>
    public static VendorPurchaseDecision DecideVendorPurchase(
        BuildProfile profile,
        CharacterState baseCharacter,
        ParsedPoe2Item shopItem,
        ParsedPoe2Item? equippedPrimary,
        ParsedPoe2Item? equippedSecondary = null,
        ParsedPoe2Item? equippedMainHandContext = null,
        ParsedPoe2Item? equippedOffHandContext = null,
        int playerGold = 0,
        int? shopPriceGold = null)
    {
        if (shopItem.Category == Poe2ItemCategory.Flask && !shopItem.IsUnidentified
            && shopItem.Slot is EquipmentSlot.LifeFlask or EquipmentSlot.ManaFlask)
        {
            if (playerGold < 40 || (shopPriceGold.HasValue && shopPriceGold.Value > playerGold))
                return new VendorPurchaseDecision(false, shopItem.Slot.Value, 0, "金币不足", "Insufficient gold");
            var flaskDec = DecideUpgrade(profile, baseCharacter, shopItem, equippedPrimary);
            var recGain = shopItem.FlaskRecoveryAmount - (equippedPrimary?.FlaskRecoveryAmount ?? 0);
            var worthBuying = flaskDec.ShouldEquip && (
                equippedPrimary is null
                || recGain >= 20
                || (shopItem.Slot == EquipmentSlot.LifeFlask && shopItem.FlaskHasInstantRecovery && !equippedPrimary.FlaskHasInstantRecovery && recGain >= 0));
            if (worthBuying)
            {
                var pScore = 45.0 + flaskDec.ScoreDelta + (shopItem.Slot == EquipmentSlot.LifeFlask ? 25.0 : 10.0);
                return new VendorPurchaseDecision(true, shopItem.Slot.Value, pScore,
                    $"商店药剂升级 [{shopItem.Slot.Value}] ({flaskDec.ReasonZh}): {shopItem.Name}",
                    $"Vendor flask upgrade [{shopItem.Slot.Value}] ({flaskDec.ReasonEn}): {shopItem.Name}",
                    HasPremiumAffix: shopItem.Slot == EquipmentSlot.LifeFlask && flaskDec.ScoreDelta >= 40.0);
            }
            return new VendorPurchaseDecision(false, shopItem.Slot.Value, 0, flaskDec.ReasonZh, flaskDec.ReasonEn);
        }

        if (shopItem.Category == Poe2ItemCategory.Charm && !shopItem.IsUnidentified && shopItem.Slot == EquipmentSlot.Charm1)
        {
            if (playerGold < 40 || (shopPriceGold.HasValue && shopPriceGold.Value > playerGold))
                return new VendorPurchaseDecision(false, EquipmentSlot.Charm1, 0, "金币不足", "Insufficient gold");
            var charmDec = DecideUpgrade(profile, baseCharacter, shopItem, equippedPrimary);
            var worthBuying = charmDec.ShouldEquip && (equippedPrimary is null || charmDec.ScoreDelta >= 15.0);
            if (worthBuying)
            {
                var pScore = 55.0 + charmDec.ScoreDelta + (equippedPrimary is null ? 30.0 : 0.0);
                return new VendorPurchaseDecision(true, EquipmentSlot.Charm1, pScore,
                    $"商店护符升级 [Charm1] ({charmDec.ReasonZh}): {shopItem.Name}",
                    $"Vendor charm upgrade [Charm1] ({charmDec.ReasonEn}): {shopItem.Name}",
                    HasPremiumAffix: charmDec.ScoreDelta >= 80.0);
            }
            return new VendorPurchaseDecision(false, EquipmentSlot.Charm1, 0, charmDec.ReasonZh, charmDec.ReasonEn);
        }

        if (shopItem.Category != Poe2ItemCategory.Equipment || shopItem.IsUnidentified || shopItem.Equipment is null || shopItem.Slot is null)
            return new VendorPurchaseDecision(false, shopItem.Slot ?? EquipmentSlot.MainHand, 0, "非可购买装备", "Not equippable shop gear");

        if (playerGold < 60 || (shopPriceGold.HasValue && shopPriceGold.Value > playerGold))
            return new VendorPurchaseDecision(false, shopItem.Slot.Value, 0, "金币不足", "Insufficient gold");

        var baseDecision = DecideUpgrade(profile, baseCharacter, shopItem, equippedPrimary, equippedSecondary, equippedMainHandContext, equippedOffHandContext);
        if (baseDecision.Verdict == SwapVerdict.BlockedByRequirements)
            return new VendorPurchaseDecision(false, baseDecision.TargetSlot, 0, baseDecision.ReasonZh, baseDecision.ReasonEn);

        var candStats = shopItem.Equipment.Stats;
        var curEquip = baseDecision.TargetSlot == EquipmentSlot.Ring2
            ? equippedSecondary?.Equipment
            : (baseDecision.TargetSlot == EquipmentSlot.OffHand && equippedOffHandContext is not null
                ? equippedOffHandContext.Equipment
                : equippedPrimary?.Equipment);
        var curStats = curEquip?.Stats;

        var isMinionOrSpell = profile.ClassName.Equals("Witch", StringComparison.OrdinalIgnoreCase)
            || profile.ClassName.Equals("Sorceress", StringComparison.OrdinalIgnoreCase)
            || profile.Id.Contains("minion", StringComparison.OrdinalIgnoreCase)
            || profile.PrimaryWeaponTypes.Any(w => w.Contains("Wand", StringComparison.OrdinalIgnoreCase)
                || w.Contains("Sceptre", StringComparison.OrdinalIgnoreCase)
                || w.Contains("Staff", StringComparison.OrdinalIgnoreCase));

        var minionLevelGain = isMinionOrSpell
            ? (candStats.MinionSkillLevels + candStats.AllSkillLevels)
              - ((curStats?.MinionSkillLevels ?? 0) + (curStats?.AllSkillLevels ?? 0))
            : 0;
        var candRelevantSkillLevels = isMinionOrSpell
            ? candStats.MinionSkillLevels + candStats.SpellSkillLevels + candStats.AllSkillLevels
            : candStats.ProjectileSkillLevels + candStats.AllSkillLevels;
        var curRelevantSkillLevels = curStats is null ? 0 : (isMinionOrSpell
            ? curStats.MinionSkillLevels + curStats.SpellSkillLevels + curStats.AllSkillLevels
            : curStats.ProjectileSkillLevels + curStats.AllSkillLevels);

        var skillLevelGain = candRelevantSkillLevels - curRelevantSkillLevels;
        var msGain = baseDecision.TargetSlot == EquipmentSlot.Boots
            ? candStats.MovementSpeedPct - (curStats?.MovementSpeedPct ?? 0.0)
            : 0.0;
        var spiritGain = isMinionOrSpell
            ? candStats.Spirit - (curStats?.Spirit ?? 0)
            : 0;
        var lifeGain = candStats.Life - (curStats?.Life ?? 0.0);
        var resGain = (candStats.FireRes + candStats.ColdRes + candStats.LightningRes)
            - ((curStats?.FireRes ?? 0.0) + (curStats?.ColdRes ?? 0.0) + (curStats?.LightningRes ?? 0.0));

        if (baseDecision.Verdict == SwapVerdict.Downgrade)
            return new VendorPurchaseDecision(false, baseDecision.TargetSlot, 0, baseDecision.ReasonZh, baseDecision.ReasonEn);
        if (!baseDecision.ShouldEquip && baseDecision.ReasonEn.Contains("does not match", StringComparison.OrdinalIgnoreCase))
            return new VendorPurchaseDecision(false, baseDecision.TargetSlot, 0, baseDecision.ReasonZh, baseDecision.ReasonEn);
        if (!baseDecision.ShouldEquip && (baseDecision.ReasonEn.Contains("Quiver", StringComparison.OrdinalIgnoreCase) || baseDecision.ReasonEn.Contains("offhand", StringComparison.OrdinalIgnoreCase)))
            return new VendorPurchaseDecision(false, baseDecision.TargetSlot, 0, baseDecision.ReasonZh, baseDecision.ReasonEn);

        // User directive: +Max Spirit & +Minion Skill Levels on Sceptres/Amulets/Helms/Body are top priority!
        var hasPremiumAffix = minionLevelGain >= 1
            || skillLevelGain >= 1
            || (baseDecision.TargetSlot == EquipmentSlot.Boots && candStats.MovementSpeedPct >= 10.0 && msGain >= 5.0)
            || (isMinionOrSpell && spiritGain >= 10);

        var priorityScore = baseDecision.ScoreDelta
            + Math.Max(0, minionLevelGain) * 140.0
            + skillLevelGain * 85.0
            + Math.Max(0.0, msGain) * 5.0
            + Math.Max(0, spiritGain) * 3.5
            + Math.Max(0.0, lifeGain) * 0.6
            + Math.Max(0.0, resGain) * 0.5;

        var emptySlotMagicOrBetter = curEquip is null
            && !string.Equals(shopItem.Rarity, "Normal", StringComparison.OrdinalIgnoreCase);
        // Never leave jewellery/gear slots empty when we have gold (e.g. Sapphire Ring, Lapis Amulet, Charm)
        var emptySlotFillableWithGold = curEquip is null
            && baseDecision.ShouldEquip
            && playerGold >= 100
            && (baseDecision.ScoreDelta >= 3.0
                || baseDecision.TargetSlot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2 or EquipmentSlot.Amulet or EquipmentSlot.Belt or EquipmentSlot.Helm or EquipmentSlot.BodyArmour or EquipmentSlot.Gloves or EquipmentSlot.Boots);
        // Never fight bare-handed: if MainHand is completely empty, allow buying even a Normal build-matching weapon
        // (lower priority than Magic/Rare/Premium upgrades so vendor scan always picks the best Wand/Bow first).
        var emptyMainHandWeapon = curEquip is null
            && baseDecision.TargetSlot == EquipmentSlot.MainHand
            && baseDecision.ShouldEquip;

        var allowPremiumBuy = hasPremiumAffix && baseDecision.Verdict is SwapVerdict.Upgrade or SwapVerdict.Sidegrade;
        if (allowPremiumBuy || emptyMainHandWeapon || emptySlotFillableWithGold || (baseDecision.ShouldEquip && (baseDecision.ScoreDelta >= 7.0 || emptySlotMagicOrBetter)))
        {
            var tagZh = skillLevelGain >= 1 ? $"+{skillLevelGain} 技能等级"
                : (msGain >= 5.0 && baseDecision.TargetSlot == EquipmentSlot.Boots ? $"+{candStats.MovementSpeedPct:F0}% 移动速度"
                : (spiritGain >= 20 ? $"+{spiritGain} 精魂" : (emptyMainHandWeapon ? "补齐空主手武器" : (emptySlotFillableWithGold ? "补齐空装备栏" : $"评分 +{baseDecision.ScoreDelta:F1}"))));
            return new VendorPurchaseDecision(true, baseDecision.TargetSlot, priorityScore,
                $"商店高价值提升 [{baseDecision.TargetSlot}] ({tagZh}): {shopItem.Name}",
                $"Vendor upgrade [{baseDecision.TargetSlot}] ({tagZh}): {shopItem.Name}",
                HasPremiumAffix: hasPremiumAffix);
        }

        return new VendorPurchaseDecision(false, baseDecision.TargetSlot, priorityScore,
            $"商店提升幅度不足以消费金币 ({baseDecision.ReasonZh})",
            $"Vendor gain insufficient for gold spend ({baseDecision.ReasonEn})");
    }

    public sealed record ClassGearAffinity(
        string ClassName,
        string PrimaryStat,
        double StrPerLevel,
        double DexPerLevel,
        double IntPerLevel,
        double ArmourWeight,
        double EvasionWeight,
        double EnergyShieldWeight,
        string[] PreferredMainWeapons,
        string[] RejectedMainWeapons,
        string[] AllowedOffHands);

    /// <summary>
    /// Typed class-identity affinity table for PoE2 classes so weapon selection, offhand filtering,
    /// attribute requirement realism, and Armour/Evasion/EnergyShield defence scoring always respect
    /// the character's actual class (e.g. Witch = INT/ES + Wand/Sceptre, Ranger = DEX/Evasion + Bow/Quiver).
    /// </summary>
    public static ClassGearAffinity ResolveClassGearAffinity(BuildProfile profile)
    {
        var cls = (profile.ClassName ?? "").Trim();
        var isMinion = profile.Scaling.PrimaryOffenseMode.Equals("Minion", StringComparison.OrdinalIgnoreCase)
            || profile.ArchetypeTags.Any(t => t.Contains("Minion", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Summoner", StringComparison.OrdinalIgnoreCase));

        if (cls.Equals("Witch", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Witch",
                PrimaryStat: "Int",
                StrPerLevel: 1.0, DexPerLevel: 1.0, IntPerLevel: 4.0,
                ArmourWeight: 0.20, EvasionWeight: 0.25, EnergyShieldWeight: 1.35,
                PreferredMainWeapons: isMinion ? ["Wand", "Sceptre"] : ["Wand", "Staff", "Sceptre"],
                RejectedMainWeapons: ["Spear", "Bow", "Crossbow", "Quarterstaff", "Mace", "Sword", "Axe", "Dagger", "Claw", "Flail", "OneHandWeapon", "TwoHandWeapon", "TalismanWeapon"],
                AllowedOffHands: isMinion ? ["Sceptre", "Focus"] : ["Sceptre", "Focus"]);
        }
        if (cls.Equals("Sorceress", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Sorceress",
                PrimaryStat: "Int",
                StrPerLevel: 1.0, DexPerLevel: 1.0, IntPerLevel: 4.0,
                ArmourWeight: 0.20, EvasionWeight: 0.25, EnergyShieldWeight: 1.35,
                PreferredMainWeapons: ["Wand", "Staff"],
                RejectedMainWeapons: ["Spear", "Bow", "Crossbow", "Quarterstaff", "Mace", "Sword", "Axe", "Dagger", "Claw", "Flail", "OneHandWeapon", "TwoHandWeapon", "TalismanWeapon"],
                AllowedOffHands: ["Focus", "Sceptre"]);
        }
        if (cls.Equals("Ranger", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Ranger",
                PrimaryStat: "Dex",
                StrPerLevel: 1.0, DexPerLevel: 4.0, IntPerLevel: 1.0,
                ArmourWeight: 0.25, EvasionWeight: 1.35, EnergyShieldWeight: 0.25,
                PreferredMainWeapons: ["Bow"],
                RejectedMainWeapons: ["Wand", "Sceptre", "Staff", "Mace", "Axe", "TwoHandWeapon", "OneHandWeapon", "Quarterstaff"],
                AllowedOffHands: ["Quiver"]);
        }
        if (cls.Equals("Huntress", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Huntress",
                PrimaryStat: "Dex",
                StrPerLevel: 1.0, DexPerLevel: 4.0, IntPerLevel: 1.0,
                ArmourWeight: 0.25, EvasionWeight: 1.35, EnergyShieldWeight: 0.25,
                PreferredMainWeapons: ["Spear", "Bow"],
                RejectedMainWeapons: ["Wand", "Sceptre", "Staff", "Mace", "Axe", "TwoHandWeapon"],
                AllowedOffHands: ["Buckler", "Shield", "Quiver"]);
        }
        if (cls.Equals("Monk", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Monk",
                PrimaryStat: "DexInt",
                StrPerLevel: 1.0, DexPerLevel: 2.8, IntPerLevel: 2.8,
                ArmourWeight: 0.25, EvasionWeight: 1.15, EnergyShieldWeight: 1.15,
                PreferredMainWeapons: ["Quarterstaff"],
                RejectedMainWeapons: ["Bow", "Crossbow", "Wand", "Sceptre", "Staff", "Mace", "Axe"],
                AllowedOffHands: []);
        }
        if (cls.Equals("Mercenary", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Mercenary",
                PrimaryStat: "StrDex",
                StrPerLevel: 2.8, DexPerLevel: 2.8, IntPerLevel: 1.0,
                ArmourWeight: 1.15, EvasionWeight: 1.15, EnergyShieldWeight: 0.20,
                PreferredMainWeapons: ["Crossbow"],
                RejectedMainWeapons: ["Wand", "Sceptre", "Staff", "Bow", "Quarterstaff"],
                AllowedOffHands: []);
        }
        if (cls.Equals("Warrior", StringComparison.OrdinalIgnoreCase))
        {
            return new ClassGearAffinity(
                ClassName: "Warrior",
                PrimaryStat: "Str",
                StrPerLevel: 4.0, DexPerLevel: 1.0, IntPerLevel: 1.0,
                ArmourWeight: 1.35, EvasionWeight: 0.25, EnergyShieldWeight: 0.20,
                PreferredMainWeapons: ["OneHandWeapon", "TwoHandWeapon", "Mace"],
                RejectedMainWeapons: ["Wand", "Sceptre", "Staff", "Bow", "Crossbow", "Quarterstaff"],
                AllowedOffHands: ["Shield"]);
        }

        return new ClassGearAffinity(
            ClassName: cls,
            PrimaryStat: "Balanced",
            StrPerLevel: 2.5, DexPerLevel: 2.5, IntPerLevel: 2.5,
            ArmourWeight: 0.8, EvasionWeight: 0.8, EnergyShieldWeight: 0.8,
            PreferredMainWeapons: [],
            RejectedMainWeapons: [],
            AllowedOffHands: []);
    }

    private static AttributeSet EstimateClassAttributes(BuildProfile profile, CharacterState ch)
    {
        var aff = ResolveClassGearAffinity(profile);
        var lv = Math.Max(1, ch.Level);
        var estStr = Math.Max(ch.BaseAttributes.Strength, (int)Math.Round(profile.BaseAttributes.Strength + lv * aff.StrPerLevel));
        var estDex = Math.Max(ch.BaseAttributes.Dexterity, (int)Math.Round(profile.BaseAttributes.Dexterity + lv * aff.DexPerLevel));
        var estInt = Math.Max(ch.BaseAttributes.Intelligence, (int)Math.Round(profile.BaseAttributes.Intelligence + lv * aff.IntPerLevel));
        return new AttributeSet(estStr, estDex, estInt);
    }

    private static double ComputeClassDefenceAffinityScore(ClassGearAffinity aff, EquipmentItem item)
    {
        if (item.Slot is not (EquipmentSlot.Helm or EquipmentSlot.BodyArmour or EquipmentSlot.Gloves or EquipmentSlot.Boots))
            return 0.0;

        var arm = item.Stats.Armour;
        var eva = item.Stats.Evasion;
        var es = item.Stats.EnergyShield;
        var total = arm + eva + es;
        if (total <= 0.1) return 0.0;

        var weighted = (arm * aff.ArmourWeight + eva * aff.EvasionWeight + es * aff.EnergyShieldWeight) / total;
        // Neutral baseline = 0.80; strong class-matching base (e.g. pure ES on Witch -> 1.35) gets +14,
        // pure off-class base (e.g. pure Armour on Witch -> 0.20) gets -15.
        return (weighted - 0.80) * 25.0;
    }

    private static bool IsOffClassMainWeapon(ClassGearAffinity aff, string? itemType)
    {
        if (string.IsNullOrWhiteSpace(itemType) || aff.RejectedMainWeapons.Length == 0)
            return false;
        return aff.RejectedMainWeapons.Any(r =>
            itemType.Equals(r, StringComparison.OrdinalIgnoreCase)
            || itemType.Contains(r, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Decides whether <paramref name="candidate"/> is a net build upgrade over the currently equipped
    /// item(s) using <see cref="EquipmentEvaluator.CompareSwap"/> plus class-aware weapon, offhand,
    /// attribute-budget, defence-affinity, and level guards.
    /// </summary>
    public static TownGearUpgradeDecision DecideUpgrade(
        BuildProfile profile,
        CharacterState baseCharacter,
        ParsedPoe2Item candidate,
        ParsedPoe2Item? equippedPrimary,
        ParsedPoe2Item? equippedSecondary = null,
        ParsedPoe2Item? equippedMainHandContext = null,
        ParsedPoe2Item? equippedOffHandContext = null)
    {
        if (candidate.Category == Poe2ItemCategory.Flask && !candidate.IsUnidentified
            && candidate.Slot is EquipmentSlot.LifeFlask or EquipmentSlot.ManaFlask)
        {
            return EvaluateFlaskUpgrade(baseCharacter, candidate, equippedPrimary);
        }

        if (candidate.Category == Poe2ItemCategory.Charm && !candidate.IsUnidentified
            && candidate.Slot == EquipmentSlot.Charm1)
        {
            return EvaluateCharmUpgrade(baseCharacter, candidate, equippedPrimary);
        }

        if (candidate.Category != Poe2ItemCategory.Equipment || candidate.IsUnidentified || candidate.Equipment is null || candidate.Slot is null)
        {
            return new TownGearUpgradeDecision(false, candidate.Slot ?? EquipmentSlot.MainHand, SwapVerdict.Downgrade,
                "非已鉴定可穿戴装备", "Not an identified equippable item");
        }

        var candItem = candidate.Equipment.Clone();
        var charLevel = Math.Max(1, baseCharacter.Level);
        if (candItem.RequiredLevel > charLevel)
        {
            return new TownGearUpgradeDecision(false, candItem.Slot, SwapVerdict.BlockedByRequirements,
                $"需求等级 {candItem.RequiredLevel} 高于当前角色等级 {charLevel}",
                $"Requires Lv {candItem.RequiredLevel} > current Lv {charLevel}");
        }

        var classAffinity = ResolveClassGearAffinity(profile);
        var estAttrs = baseCharacter.KnownMissingFields.Contains("EquippedItems")
            ? EstimateClassAttributes(profile, baseCharacter)
            : baseCharacter.BaseAttributes;

        // Class-aware attribute requirement guard: prevent an INT Witch from trying to equip high-STR Warrior
        // plate/shields or high-DEX Huntress/Ranger bows/spears/leather (and vice-versa for Ranger/Warrior).
        var reqAttrs = candItem.RequiredAttributes;
        if (reqAttrs.Strength > estAttrs.Strength
            || reqAttrs.Dexterity > estAttrs.Dexterity
            || reqAttrs.Intelligence > estAttrs.Intelligence)
        {
            return new TownGearUpgradeDecision(false, candItem.Slot, SwapVerdict.BlockedByRequirements,
                $"不符合职业 {classAffinity.ClassName} 属性预算（需求 力{reqAttrs.Strength}/敏{reqAttrs.Dexterity}/智{reqAttrs.Intelligence}，估算 {estAttrs.Strength}/{estAttrs.Dexterity}/{estAttrs.Intelligence}）",
                $"Exceeds {classAffinity.ClassName} attribute budget (req {reqAttrs.Strength}/{reqAttrs.Dexterity}/{reqAttrs.Intelligence} vs est {estAttrs.Strength}/{estAttrs.Dexterity}/{estAttrs.Intelligence})");
        }

        // Enforce class & build weapon / offhand compatibility so a Witch never equips a Huntress Spear or
        // Warrior Shield or 2H Staff that strips her +100 Spirit Sceptre, and a Bow Ranger never equips a Wand/Mace.
        var targetSlot = candItem.Slot;
        var isBowProfile = profile.PrimaryWeaponTypes.Any(w => w.Contains("Bow", StringComparison.OrdinalIgnoreCase) && !w.Contains("Crossbow", StringComparison.OrdinalIgnoreCase));
        var isSceptreProfile = profile.PrimaryWeaponTypes.Any(w => w.Contains("Sceptre", StringComparison.OrdinalIgnoreCase));
        var isMinionSceptreProfile = isSceptreProfile && (
            profile.Scaling.PrimaryOffenseMode.Equals("Minion", StringComparison.OrdinalIgnoreCase)
            || profile.ArchetypeTags.Any(t =>
                t.Contains("Minion", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Summoner", StringComparison.OrdinalIgnoreCase)
                || t.Contains("Spirit", StringComparison.OrdinalIgnoreCase)));
        var hasOneHandMainPairing = profile.PrimaryWeaponTypes.Any(w =>
            w.Contains("Wand", StringComparison.OrdinalIgnoreCase)
            || (w.Contains("Spear", StringComparison.OrdinalIgnoreCase) && !IsOffClassMainWeapon(classAffinity, "Spear")));

        if (candItem.ItemType.Equals("Sceptre", StringComparison.OrdinalIgnoreCase) && isSceptreProfile)
        {
            var mhType = equippedMainHandContext?.Equipment?.ItemType ?? "";
            if (!mhType.Equals("Sceptre", StringComparison.OrdinalIgnoreCase)
                && equippedMainHandContext?.Equipment?.IsTwoHanded != true
                && (!string.IsNullOrEmpty(mhType) || hasOneHandMainPairing))
            {
                targetSlot = EquipmentSlot.OffHand;
                candItem.Slot = EquipmentSlot.OffHand;
                equippedPrimary = equippedOffHandContext;
            }
        }

        if (targetSlot == EquipmentSlot.MainHand)
        {
            if (IsOffClassMainWeapon(classAffinity, candItem.ItemType))
            {
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.Downgrade,
                    $"主手武器 {candItem.ItemType} 不符合职业 {classAffinity.ClassName} 定位",
                    $"MainHand {candItem.ItemType} does not match class {classAffinity.ClassName}");
            }

            if (candItem.IsTwoHanded && !isBowProfile && (isMinionSceptreProfile
                || string.Equals(equippedOffHandContext?.Equipment?.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)))
            {
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.Downgrade,
                    $"召唤/权杖流派禁止装备双手武器 {candItem.ItemType}（会卸下副手精魂权杖）",
                    $"2H {candItem.ItemType} rejected for Sceptre/Minion build (would unequip OffHand Sceptre)");
            }

            if (profile.PrimaryWeaponTypes.Count > 0
                && !profile.PrimaryWeaponTypes.Any(w => candItem.ItemType.Contains(w, StringComparison.OrdinalIgnoreCase)
                                                     || w.Contains(candItem.ItemType, StringComparison.OrdinalIgnoreCase)))
            {
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.Downgrade,
                    $"主手类型 {candItem.ItemType} 不符合当前流派武器 ({string.Join("/", profile.PrimaryWeaponTypes)})",
                    $"MainHand type {candItem.ItemType} does not match profile weapons");
            }
        }
        else if (targetSlot == EquipmentSlot.OffHand)
        {
            var isQuiver = candItem.ItemType.Equals("Quiver", StringComparison.OrdinalIgnoreCase);
            if (isQuiver && !isBowProfile)
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.Downgrade, "非弓流派不装备箭袋", "Quiver rejected for non-bow build");
            if (!isQuiver && isBowProfile)
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.Downgrade, "弓流派副手仅装备箭袋", "Non-quiver offhand rejected for bow build");
            if (classAffinity.AllowedOffHands.Length > 0
                && !classAffinity.AllowedOffHands.Any(a => candItem.ItemType.Equals(a, StringComparison.OrdinalIgnoreCase)))
            {
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.Downgrade,
                    $"副手类型 {candItem.ItemType} 不符合职业 {classAffinity.ClassName} 副手定位 ({string.Join("/", classAffinity.AllowedOffHands)})",
                    $"OffHand {candItem.ItemType} does not match class {classAffinity.ClassName} offhand ({string.Join("/", classAffinity.AllowedOffHands)})");
            }
            if (equippedMainHandContext?.Equipment is { IsTwoHanded: true } mh2h
                && !(mh2h.ItemType.Contains("Bow", StringComparison.OrdinalIgnoreCase) && isQuiver))
            {
                return new TownGearUpgradeDecision(false, targetSlot, SwapVerdict.BlockedByRequirements,
                    "当前主手为双手武器，不可同时装备该副手", "Cannot equip offhand with current 2H mainhand");
            }
        }

        // Handle Rings: evaluate against BOTH Ring1 and Ring2 and pick the strongest upgrade (empty slot first)
        if (targetSlot is EquipmentSlot.Ring1 or EquipmentSlot.Ring2)
        {
            if (equippedPrimary?.Equipment is null)
                return new TownGearUpgradeDecision(true, EquipmentSlot.Ring1, SwapVerdict.Upgrade, "戒指槽1为空，直接装备", "Ring1 slot is empty", 50.0);
            if (equippedSecondary?.Equipment is null)
                return new TownGearUpgradeDecision(true, EquipmentSlot.Ring2, SwapVerdict.Upgrade, "戒指槽2为空，直接装备", "Ring2 slot is empty", 50.0);

            var c1 = candItem.Clone(); c1.Slot = EquipmentSlot.Ring1;
            var c2 = candItem.Clone(); c2.Slot = EquipmentSlot.Ring2;
            var d1 = EvaluateSingleSlot(profile, baseCharacter, classAffinity, c1, equippedPrimary.Equipment, equippedMainHandContext?.Equipment, equippedOffHandContext?.Equipment);
            var d2 = EvaluateSingleSlot(profile, baseCharacter, classAffinity, c2, equippedSecondary.Equipment, equippedMainHandContext?.Equipment, equippedOffHandContext?.Equipment);
            return d2.ScoreDelta > d1.ScoreDelta ? d2 : d1;
        }

        // Replacing an off-class MainHand weapon (e.g. Witch accidentally holding a Huntress Spear) with a true
        // class-matching weapon (e.g. Wand) is an immediate priority upgrade!
        if (targetSlot == EquipmentSlot.MainHand
            && equippedPrimary?.Equipment is { } curMhEq
            && IsOffClassMainWeapon(classAffinity, curMhEq.ItemType)
            && !IsOffClassMainWeapon(classAffinity, candItem.ItemType))
        {
            return new TownGearUpgradeDecision(true, targetSlot, SwapVerdict.Upgrade,
                $"替换跨职业主手 {curMhEq.ItemType} 为本职业武器 {candItem.ItemType} ({candidate.Name})",
                $"Replacing off-class {curMhEq.ItemType} with class weapon {candItem.ItemType} ({candidate.Name})", 120.0);
        }

        // PoE2 Sceptre-in-MainHand pairing: when caller explicitly inspected both weapon slots
        // (equippedMainHandContext != null) and confirmed MainHand holds a Sceptre while OffHand is empty,
        // equipping a class-matching 1H Wand slides the Sceptre straight into OffHand (keeping +100 Spirit!).
        if (targetSlot == EquipmentSlot.MainHand
            && isSceptreProfile
            && !candItem.IsTwoHanded
            && !candItem.ItemType.Equals("Sceptre", StringComparison.OrdinalIgnoreCase)
            && !IsOffClassMainWeapon(classAffinity, candItem.ItemType)
            && equippedMainHandContext?.Equipment is { } mhCtxEq
            && string.Equals(mhCtxEq.ItemType, "Sceptre", StringComparison.OrdinalIgnoreCase)
            && equippedOffHandContext?.Equipment is null)
        {
            return new TownGearUpgradeDecision(true, targetSlot, SwapVerdict.Upgrade,
                $"装备主手法杖 {candidate.Name} 并同步将原主手权杖滑入空副手",
                $"Equipping 1H {candItem.ItemType} ({candidate.Name}) while sliding MainHand Sceptre to empty OffHand", 150.0);
        }

        // Empty equipment slot (for any valid class-matching piece) -> immediate upgrade, ranked by class & build fit
        if (equippedPrimary?.Equipment is null)
        {
            var emptyRank = 50.0 + ComputeClassDefenceAffinityScore(classAffinity, candItem);
            if (targetSlot == EquipmentSlot.MainHand
                && classAffinity.PreferredMainWeapons.Any(w => candItem.ItemType.Equals(w, StringComparison.OrdinalIgnoreCase)))
            {
                emptyRank += 120.0;
            }
            if (targetSlot == EquipmentSlot.OffHand && isSceptreProfile)
            {
                if (candItem.ItemType.Equals("Sceptre", StringComparison.OrdinalIgnoreCase))
                    emptyRank += 200.0;
                else if (candItem.ItemType.Equals("Focus", StringComparison.OrdinalIgnoreCase))
                    emptyRank += 80.0;
            }
            if (candidate.Rarity.Equals("Unique", StringComparison.OrdinalIgnoreCase)) emptyRank += 40.0;
            else if (candidate.Rarity.Equals("Rare", StringComparison.OrdinalIgnoreCase)) emptyRank += 25.0;
            else if (candidate.Rarity.Equals("Magic", StringComparison.OrdinalIgnoreCase)) emptyRank += 10.0;
            emptyRank += Math.Min(30.0, candItem.RequiredLevel * 1.5 + candidate.ModLineCount * 3.0);
            return new TownGearUpgradeDecision(true, targetSlot, SwapVerdict.Upgrade,
                $"槽位 {targetSlot} 为空，直接装备本职业适配装备 {candidate.Name}",
                $"Slot {targetSlot} is empty; equipping class-fit {candidate.Name}", emptyRank);
        }

        return EvaluateSingleSlot(profile, baseCharacter, classAffinity, candItem, equippedPrimary.Equipment,
            equippedMainHandContext?.Equipment, equippedOffHandContext?.Equipment);
    }

    private static TownGearUpgradeDecision EvaluateSingleSlot(
        BuildProfile profile,
        CharacterState baseCharacter,
        ClassGearAffinity classAffinity,
        EquipmentItem candidate,
        EquipmentItem currentEquipped,
        EquipmentItem? mainHandCtx,
        EquipmentItem? offHandCtx)
    {
        var sim = baseCharacter.Clone();
        // When running live without full attribute memory reads, use class-scaled attribute estimates
        // (primary stat scales 4/lv, off-class stats scale 1/lv) rather than flat uniform stats across all classes.
        if (sim.KnownMissingFields.Contains("EquippedItems"))
            sim.BaseAttributes = EstimateClassAttributes(profile, sim);

        var curClone = currentEquipped.Clone();
        curClone.Slot = candidate.Slot;
        sim.EquippedItems[candidate.Slot] = curClone;
        if (mainHandCtx is not null && candidate.Slot != EquipmentSlot.MainHand)
            sim.EquippedItems[EquipmentSlot.MainHand] = mainHandCtx.Clone();
        if (offHandCtx is not null && candidate.Slot != EquipmentSlot.OffHand)
            sim.EquippedItems[EquipmentSlot.OffHand] = offHandCtx.Clone();

        var cmp = EquipmentEvaluator.CompareSwap(profile, sim, candidate);
        var affinityDelta = ComputeClassDefenceAffinityScore(classAffinity, candidate)
            - ComputeClassDefenceAffinityScore(classAffinity, currentEquipped);
        var scoreDelta = cmp.DpsDeltaPct + cmp.EhpDeltaPct + cmp.MovementSpeedDelta + affinityDelta;

        var verdict = cmp.Verdict;
        if (verdict == SwapVerdict.Sidegrade && affinityDelta >= 12.0 && cmp.NewlyBrokenRequirements.Count == 0)
            verdict = SwapVerdict.Upgrade;
        else if (verdict == SwapVerdict.Upgrade && affinityDelta <= -12.0 && scoreDelta < 5.0)
            verdict = SwapVerdict.Sidegrade;

        var shouldEquip = verdict == SwapVerdict.Upgrade;
        var zh = cmp.Reasons.LastOrDefault()?.Zh ?? verdict.ToString();
        var en = cmp.Reasons.LastOrDefault()?.En ?? verdict.ToString();
        return new TownGearUpgradeDecision(shouldEquip, candidate.Slot, verdict, zh, en, scoreDelta);
    }

    private static (Poe2ItemCategory Category, EquipmentSlot? Slot, string CanonicalType, bool IsTwoHanded) ClassifyItemClass(
        string itemClass, string rarity, string name, string baseType, string rawText = "")
    {
        var combined = $"{itemClass} {name} {baseType}";

        if (ContainsAny(itemClass, ["Quest", "任務物品", "任务物品"]))
            return (Poe2ItemCategory.QuestItem, null, "QuestItem", false);
        // Check Gem/Uncut BEFORE Currency because PoE2 Uncut Skill/Support/Spirit Gems carry Rarity: Currency!
        if (ContainsAny(itemClass, ["Gem", "寶石", "宝石", "Uncut", "未切割", "未銘刻", "未铭刻"])
            || ContainsAny(combined, [
                "Uncut Skill Gem", "Uncut Support Gem", "Uncut Spirit Gem",
                "未切割的技能", "未切割的輔助", "未切割的精魂", "未切割的辅助", "未切割的", "未銘刻的",
                "未切割技能", "未銘刻技能", "未切割輔助", "未銘刻輔助", "未切割精魂", "未銘刻精魂"
            ])
            || string.Equals(rarity, "Gem", StringComparison.OrdinalIgnoreCase))
            return (Poe2ItemCategory.Gem, null, "Gem", false);
        if (ContainsAny(itemClass, ["Currency", "通貨", "通货", "Rune", "符文", "Soul Core", "靈魂核心", "灵魂核心", "Essence", "精髓", "Omen", "預兆", "预兆"])
            || string.Equals(rarity, "Currency", StringComparison.OrdinalIgnoreCase))
            return (Poe2ItemCategory.Currency, null, "Currency", false);
        if (ContainsAny(itemClass, ["Waystone", "換界石", "换界石", "Tablet", "碑牌", "Map", "地圖", "地图"]))
            return (Poe2ItemCategory.Waystone, null, "Waystone", false);
        if (ContainsAny(itemClass, ["Talisman", "魔符"]))
        {
            var isWeaponTalisman = ContainsAny(rawText, ["Physical Damage:", "物理傷害:", "物理伤害:", "Attacks per Second:", "每秒攻擊次數:", "每秒攻击次数:"]);
            return isWeaponTalisman
                ? (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "TalismanWeapon", true)
                : (Poe2ItemCategory.Charm, EquipmentSlot.Charm1, "Charm", false);
        }
        if (ContainsAny(itemClass, ["Charm", "護符", "护符"]))
            return (Poe2ItemCategory.Charm, EquipmentSlot.Charm1, "Charm", false);
        if (ContainsAny(itemClass, ["Life Flask", "生命藥劑", "生命药剂"]))
            return (Poe2ItemCategory.Flask, EquipmentSlot.LifeFlask, "LifeFlask", false);
        if (ContainsAny(itemClass, ["Mana Flask", "魔力藥劑", "魔力药剂"]))
            return (Poe2ItemCategory.Flask, EquipmentSlot.ManaFlask, "ManaFlask", false);
        if (ContainsAny(itemClass, ["Flask", "藥劑", "药剂"]))
            return (Poe2ItemCategory.Flask, null, "Flask", false);

        // Equipment slots (EN + Traditional ZH + Simplified ZH PoE2 client Item Class names)
        if (ContainsAny(itemClass, ["Quiver", "箭袋"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.OffHand, "Quiver", false);
        if (ContainsAny(itemClass, ["Crossbow", "十字弓", "弩"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Crossbow", true);
        if (ContainsAny(itemClass, ["Bow", "弓"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Bow", true);
        if (ContainsAny(itemClass, ["Sceptre", "權杖", "权杖"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Sceptre", false);
        if (ContainsAny(itemClass, ["Wand", "法杖"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Wand", false);
        if (ContainsAny(itemClass, ["Quarterstaff", "Quarterstaves", "細杖", "细杖", "長棍", "长棍", "戰杖", "战杖"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Quarterstaff", true);
        if (ContainsAny(itemClass, ["Staff", "Staves", "長杖", "长杖"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Staff", true);
        if (ContainsAny(itemClass, ["Shield", "盾", "Buckler", "輕盾", "轻盾"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.OffHand, "Shield", false);
        if (ContainsAny(itemClass, ["Focus", "Foci", "法器", "聚能器"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.OffHand, "Focus", false);
        if (ContainsAny(itemClass, ["Trap", "陷阱"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Trap", false);
        if (ContainsAny(itemClass, ["Spear", "長矛", "长矛", "矛"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "Spear", false);
        if (ContainsAny(itemClass, ["Two Hand", "雙手", "双手"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "TwoHandWeapon", true);
        if (ContainsAny(itemClass, ["One Hand", "單手", "单手", "Mace", "Sword", "Axe", "Dagger", "Claw", "Flail", "錘", "鎚", "锤", "劍", "剑", "斧", "匕首", "爪", "連枷", "连枷"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "OneHandWeapon", false);

        if (ContainsAny(itemClass, ["Helmet", "頭部", "头部", "頭盔", "头盔", "頭環", "头环"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Helm, "Helm", false);
        if (ContainsAny(itemClass, ["Body Armour", "身體護甲", "身体护甲", "胸甲", "護甲", "护甲"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.BodyArmour, "BodyArmour", false);
        if (ContainsAny(itemClass, ["Glove", "手套", "護手", "护手"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Gloves, "Gloves", false);
        if (ContainsAny(itemClass, ["Boot", "鞋子", "靴子", "長靴", "长靴"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Boots, "Boots", false);
        if (ContainsAny(itemClass, ["Belt", "腰帶", "腰带"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Belt, "Belt", false);
        if (ContainsAny(itemClass, ["Amulet", "項鍊", "项链", "護身符", "护身符"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Amulet, "Amulet", false);
        if (ContainsAny(itemClass, ["Ring", "戒指", "指環", "指环"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Ring1, "Ring", false);

        // Fallback if Item Class was empty or localized differently
        if (ContainsAny(combined, ["Scroll of Wisdom", "知識卷軸", "知识卷轴"]))
            return (Poe2ItemCategory.Currency, null, "Currency", false);
        if (ContainsAny(combined, ["兜帽", "頭盔", "头盔", "頭環", "头环", "巨盔"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Helm, "Helm", false);
        if (ContainsAny(combined, ["便鞋", "長靴", "长靴", "鞋子", "護脛", "护胫"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Boots, "Boots", false);
        if (ContainsAny(combined, ["手套", "護手", "护手", "腕甲"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.Gloves, "Gloves", false);
        if (ContainsAny(combined, ["長袍", "长袍", "胸甲", "外套", "鎖甲", "锁甲"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.BodyArmour, "BodyArmour", false);
        if (ContainsAny(combined, ["巨錘", "巨鎚", "鍛造錘", "鍛造鎚", "闊劍", "短弓", "十字弓", "細杖", "陷阱"]))
            return (Poe2ItemCategory.Equipment, EquipmentSlot.MainHand, "OneHandWeapon", false);

        return (Poe2ItemCategory.Unknown, null, "Unknown", false);
    }

    private static void ParseModLine(
        string line,
        ref double life, ref double lifePct, ref double mana, ref double manaPct, ref double esFlat, ref double esPct,
        ref double evFlat, ref double evPct, ref double armFlat, ref double armPct,
        ref double fireRes, ref double coldRes, ref double lightRes, ref double chaosRes,
        ref double moveSpeed, ref int spirit, ref double atkSpeed, ref double castSpeed, ref double projSpeed,
        ref double flatAtk, ref double flatSpell, ref double incDmg, ref double physDmgPct, ref double elemDmgPct,
        ref double spellDmgPct, ref double minionDmgPct, ref double projDmgPct, ref double critBonus,
        ref int str, ref int dex, ref int intel,
        ref int projLevels, ref int spellLevels, ref int minionLevels, ref int allLevels,
        ref double lifeRegen, ref double manaRegenPct)
    {
        // Added flat range damage mods (e.g. "Adds 4 to 9 Fire Damage to Attacks" / "附加 4 至 9 火焰傷害")
        var rangeMatch = RangeRegex().Match(line);
        if (rangeMatch.Success && ContainsAny(line, ["Adds ", "附加"]))
        {
            var avg = (ParseDouble(rangeMatch.Groups[1].Value) + ParseDouble(rangeMatch.Groups[2].Value)) * 0.5;
            if (ContainsAny(line, ["Spell", "法術", "法术"]))
                flatSpell += avg;
            else
                flatAtk += avg;
            return;
        }

        if (!TryReadFirstNumber(line, out var val))
            return;
        if (val < 0 && !line.Contains("reduced", StringComparison.OrdinalIgnoreCase) && !line.Contains("減少", StringComparison.Ordinal))
            val = Math.Abs(val);

        var isPct = line.Contains('%');

        // Skill levels
        if (ContainsAny(line, ["Level of all", "所有", "技能等級", "技能等级"]) && ContainsAny(line, ["Skill", "技能"]))
        {
            var lv = (int)Math.Round(val);
            if (ContainsAny(line, ["Minion", "召喚物", "召唤物"])) minionLevels += lv;
            else if (ContainsAny(line, ["Projectile", "投射物"])) projLevels += lv;
            else if (ContainsAny(line, ["Spell", "法術", "法术"])) spellLevels += lv;
            else allLevels += lv;
            return;
        }

        // Resistances
        if (ContainsAny(line, ["all Elemental Resistances", "全部元素抗性", "所有元素抗性"]))
        {
            fireRes += val; coldRes += val; lightRes += val;
            return;
        }
        if (ContainsAny(line, ["Fire Resistance", "火焰抗性", "火抗"])) { fireRes += val; return; }
        if (ContainsAny(line, ["Cold Resistance", "冰冷抗性", "冰抗"])) { coldRes += val; return; }
        if (ContainsAny(line, ["Lightning Resistance", "閃電抗性", "闪电抗性", "电抗"])) { lightRes += val; return; }
        if (ContainsAny(line, ["Chaos Resistance", "混沌抗性"])) { chaosRes += val; return; }

        // Movement speed & Spirit
        if (ContainsAny(line, ["Movement Speed", "移動速度", "移动速度"])) { moveSpeed += val; return; }
        if (ContainsAny(line, ["Spirit", "精魂"]))
        {
            if (!isPct) spirit += (int)Math.Round(val);
            else if (spirit <= 0) spirit += (int)Math.Round(val);
            return;
        }

        // Life / Mana / Regen
        if (ContainsAny(line, ["Life Regeneration", "Regenerate", "生命回復", "生命回复"]) && ContainsAny(line, ["Life", "生命"]))
        {
            lifeRegen += val; return;
        }
        if (ContainsAny(line, ["Mana Regeneration", "魔力回復", "魔力回复"])) { manaRegenPct += val; return; }
        if (ContainsAny(line, ["maximum Life", "最大生命"])) { if (isPct) lifePct += val; else life += val; return; }
        if (ContainsAny(line, ["maximum Mana", "最大魔力"])) { if (isPct) manaPct += val; else mana += val; return; }

        // Defences
        if (ContainsAny(line, ["Energy Shield", "能量護盾", "能量护盾"])) { if (isPct) esPct += val; else esFlat += val; return; }
        if (ContainsAny(line, ["Evasion", "閃避", "闪避"])) { if (isPct) evPct += val; else evFlat += val; return; }
        if (ContainsAny(line, ["Armour", "護甲", "护甲"])) { if (isPct) armPct += val; else armFlat += val; return; }

        // Offense speeds & damage
        if (ContainsAny(line, ["Attack Speed", "攻擊速度", "攻击速度"])) { atkSpeed += val; return; }
        if (ContainsAny(line, ["Cast Speed", "施法速度"])) { castSpeed += val; return; }
        if (ContainsAny(line, ["Projectile Speed", "投射物速度"])) { projSpeed += val; return; }
        if (ContainsAny(line, ["Minions deal", "召喚物造成", "召唤物造成", "Minion Damage", "召喚物傷害", "召唤物伤害"])) { minionDmgPct += val; return; }
        if (ContainsAny(line, ["Spell Damage", "法術傷害", "法术伤害"])) { spellDmgPct += val; return; }
        if (ContainsAny(line, ["Projectile Damage", "投射物傷害", "投射物伤害"])) { projDmgPct += val; return; }
        if (ContainsAny(line, ["Elemental Damage", "元素傷害", "元素伤害"])) { elemDmgPct += val; return; }
        if (ContainsAny(line, ["Physical Damage", "物理傷害", "物理伤害"]) && isPct) { physDmgPct += val; return; }
        if (ContainsAny(line, ["Critical Damage Bonus", "暴擊傷害加成", "暴击伤害加成"])) { critBonus += val; return; }
        if (ContainsAny(line, ["increased Damage", "增加傷害", "增加伤害"]) && isPct) { incDmg += val; return; }

        // Attributes
        if (ContainsAny(line, ["all Attributes", "全能力", "所有能力", "全属性", "所有属性"]))
        {
            var a = (int)Math.Round(val); str += a; dex += a; intel += a; return;
        }
        if (ContainsAny(line, ["to Strength", "力量"])) { str += (int)Math.Round(val); return; }
        if (ContainsAny(line, ["to Dexterity", "敏捷"])) { dex += (int)Math.Round(val); return; }
        if (ContainsAny(line, ["to Intelligence", "智慧", "智力"])) { intel += (int)Math.Round(val); return; }
    }

    private static string NormalizeRarity(string raw)
    {
        var t = raw.Trim();
        if (ContainsAny(t, ["Unique", "傳奇", "传奇", "獨特", "独特"])) return "Unique";
        if (ContainsAny(t, ["Rare", "稀有"])) return "Rare";
        if (ContainsAny(t, ["Magic", "魔法"])) return "Magic";
        if (ContainsAny(t, ["Currency", "通貨", "通货"])) return "Currency";
        if (ContainsAny(t, ["Gem", "寶石", "宝石"])) return "Gem";
        return "Normal";
    }

    private static bool IsUnidentifiedLine(string line)
    {
        var t = line.Trim();
        return t.Equals("Unidentified", StringComparison.OrdinalIgnoreCase)
            || t.Equals("未鑑定", StringComparison.Ordinal)
            || t.Equals("未鉴定", StringComparison.Ordinal);
    }

    private static bool TryReadPrefixedValue(string line, string[] prefixes, out string value)
    {
        for (int i = 0; i < prefixes.Length; i++)
        {
            if (line.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase))
            {
                value = line[prefixes[i].Length..].Trim();
                return true;
            }
        }
        value = "";
        return false;
    }

    private static bool TryReadFirstNumber(string text, out double value)
    {
        var m = NumberRegex().Match(text);
        if (m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;
        value = 0;
        return false;
    }

    private static bool TryReadNumberAfter(string line, string[] markers, out double value)
    {
        for (int i = 0; i < markers.Length; i++)
        {
            var idx = line.IndexOf(markers[i], StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && TryReadFirstNumber(line[(idx + markers[i].Length)..], out value))
                return true;
        }
        value = 0;
        return false;
    }

    private static double ParseDouble(string s)
        => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static bool ContainsAny(string haystack, string[] needles)
    {
        if (string.IsNullOrEmpty(haystack)) return false;
        for (int i = 0; i < needles.Length; i++)
            if (haystack.Contains(needles[i], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
