using POE2Radar.Core.Combat;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.BuildEngine;

public sealed record BagGemCandidate(
    int BagIndex,
    int ScreenX,
    int ScreenY,
    ParsedPoe2Item Parsed);

public sealed record PlannedGemCut(
    int BagIndex,
    string TargetGemId,
    string TargetNameEn,
    string TargetNameZh,
    IReadOnlyList<string> MatchAliases,
    string PanelKind, // "Skill" | "Support" | "Spirit"
    bool IsUpgrade,
    string ReasonZh,
    IReadOnlyList<string>? FallbackTargetNames = null);

public sealed record PlannedSkillEquip(
    int BagIndex,
    string GemName,
    Poe2Live.UiRect TargetEmptySlotRect,
    string ReasonZh);

public sealed record PlannedSupportCandidate(
    int RowIndex,
    string SkillTitle,
    int SocketIndex,
    Poe2Live.UiRect SocketRect);

public sealed record PlannedSupportSocket(
    int BagIndex,
    string SupportName,
    int TargetRowIndex,
    string TargetSkillTitle,
    int TargetSocketIndex,
    Poe2Live.UiRect TargetSocketRect,
    string ReasonZh,
    IReadOnlyList<PlannedSupportCandidate>? FallbackTargets = null);

public sealed record PlannedSpiritIncrease(
    int RowIndex,
    string SkillTitle,
    int CurrentCount,
    Poe2Live.UiRect PlusButtonRect,
    int Priority,
    string ReasonZh);

public sealed record PlannedSpiritDecrease(
    int RowIndex,
    string SkillTitle,
    int CurrentCount,
    Poe2Live.UiRect MinusButtonRect,
    string ReasonZh);

public sealed record PlannedSpiritBuffToggle(
    int RowIndex,
    string SkillTitle,
    string GemId,
    string BuffNameHint,
    Poe2Live.UiRect IconRect,
    string ReasonZh);

public sealed record PlannedSkillBarBinding(
    string TargetKey,
    Poe2Live.UiRect TargetSlotRect,
    string DesiredSkillId,
    string DesiredSkillName,
    IReadOnlyList<string> IconStems,
    bool FallbackAnyUnboundGemSkill,
    string ReasonZh);

/// <summary>
/// Canonical EN / Traditional-ZH / Simplified-ZH / SkillIcon-DDS registry bridging build JSON profiles,
/// PoE2's localized Skills panel titles, Gemcutting cards, and language-independent <c>SkillIcons/*.dds</c> paths.
/// </summary>
public static class SkillAliasCatalog
{
    public sealed record SkillAliasEntry(
        string SkillId,
        string CanonicalName,
        string Role,
        string[] Names,
        string[] IconStems,
        bool IsCommandSkill = false);

    private static readonly SkillAliasEntry[] Entries =
    [
        // Witch / Occult / Minion
        new("unearth", "Unearth", "combo",
            ["Unearth", "屍術矢", "尸术矢", "开掘", "開掘", "掘墓骨刺"],
            ["WitchUnearth", "Unearth"]),
        new("contagion", "Contagion", "clear",
            ["Contagion", "瘟疫", "傳染", "传染"],
            ["Contagion", "WitchContagion"]),
        new("essence_drain", "Essence Drain", "combo",
            ["Essence Drain", "精華吸取", "精华吸取", "靈魂吸取", "灵魂吸取"],
            ["EssenceDrain", "WitchEssenceDrain"]),
        new("chaos_bolt", "Chaos Bolt", "clear",
            ["Chaos Bolt", "混沌弩箭", "混沌箭"],
            ["ChaosBoltWeaponSkill", "ChaosBolt"]),
        new("bone_blast", "Bone Blast", "clear",
            ["Bone Blast", "骸骨爆破", "骨爆"],
            ["BoneBlastWeaponSkill", "BoneBlast"]),
        new("power_siphon", "Power Siphon", "clear",
            ["Power Siphon", "力量抽取", "吸取力量"],
            ["PowerSiphonWeaponSkill", "PowerSiphon"]),
        new("mana_drain", "Mana Drain", "utility",
            ["Mana Drain", "魔力吸取", "法力吸取", "魔力虹吸"],
            ["ManaDrainWeaponSkill", "ManaDrain"]),
        new("lightning_bolt", "Lightning Bolt", "clear",
            ["Lightning Bolt", "閃電彈", "闪电弹"],
            ["LightningBoltWeaponSkill", "LightningBolt"]),
        new("volatile_dead", "Volatile Dead", "clear",
            ["Volatile Dead", "靈體火球", "灵体火球"],
            ["VolatileDeadWeaponSkill", "VolatileDead"]),
        new("firebolt", "Firebolt", "clear",
            ["Firebolt", "火焰彈", "火焰弹", "火焰箭"],
            ["FireboltWeaponSkill", "Firebolt"]),
        new("freezing_shards", "Freezing Shards", "clear",
            ["Freezing Shards", "冰凍裂片", "冰冻裂片"],
            ["FreezingShardsWeaponSkill", "FreezingShards"]),
        new("skeletal_warrior", "Skeletal Warrior", "minion",
            ["Skeletal Warrior", "骷髏戰士", "骷髅战士", "魔侍戰士", "魔侍战士"],
            ["WitchSkeletonWarrior", "SkeletalWarrior"]),
        new("skeletal_sniper", "Skeletal Sniper", "burst",
            ["Skeletal Sniper", "骷髏狙擊手", "骷髅狙击手", "魔侍神射手", "魔侍狙擊手", "號令：毒氣箭矢", "号令：毒气箭矢", "Command: Gas Arrow", "毒氣箭矢", "毒气箭矢"],
            ["WitchArcherSkeleton", "SkeletalSniper", "SkeletonArcher"], IsCommandSkill: true),
        new("skeletal_arsonist", "Skeletal Arsonist", "burst",
            ["Skeletal Arsonist", "骷髏縱火者", "骷髅纵火者", "魔侍縱火者"],
            ["WitchArsonistSkeleton", "SkeletalArsonist"], IsCommandSkill: true),
        new("skeletal_cleric", "Skeletal Cleric", "minion",
            ["Skeletal Cleric", "骷髏牧師", "骷髅牧师", "魔侍牧師"],
            ["WitchClericSkeleton", "SkeletalCleric"]),
        new("skeletal_frost_mage", "Skeletal Frost Mage", "burst",
            ["Skeletal Frost Mage", "骷髏寒冰法師", "骷髅寒冰法师"],
            ["WitchFrostMageSkeleton", "SkeletalFrostMage"], IsCommandSkill: true),
        new("skeletal_storm_mage", "Skeletal Storm Mage", "burst",
            ["Skeletal Storm Mage", "骷髏風暴法師", "骷髅风暴法师"],
            ["WitchStormMageSkeleton", "SkeletalStormMage"], IsCommandSkill: true),
        new("skeletal_reaver", "Skeletal Reaver", "burst",
            ["Skeletal Reaver", "骷髏掠奪者", "骷髅掠夺者"],
            ["WitchReaverSkeleton", "SkeletalReaver"], IsCommandSkill: true),
        new("skeletal_brute", "Skeletal Brute", "burst",
            ["Skeletal Brute", "骷髏巨獸", "骷髅巨兽"],
            ["WitchBruteSkeleton", "SkeletalBrute"], IsCommandSkill: true),
        new("bonestorm", "Bonestorm", "burst",
            ["Bonestorm", "骸骨風暴", "骸骨风暴", "骨風暴"],
            ["Bonestorm", "WitchBonestorm"]),
        new("bone_cage", "Bone Cage", "combo",
            ["Bone Cage", "骸骨之牢", "骨牢"],
            ["BoneCage", "WitchBoneCage"]),
        new("detonate_dead", "Detonate Dead", "burst",
            ["Detonate Dead", "屍體爆破", "尸体爆破", "引爆屍體"],
            ["DetonateDead"]),
        new("soul_offering", "Soul Offering", "buff",
            ["Soul Offering", "靈魂奉獻", "灵魂奉献"],
            ["SoulOffering"]),
        new("enfeeble", "Enfeeble", "combo",
            ["Enfeeble", "衰弱"],
            ["Enfeeble"]),
        new("despair", "Despair", "combo",
            ["Despair", "絕望", "绝望"],
            ["Despair"]),
        new("spark", "Spark", "clear",
            ["Spark", "電球", "电球"],
            ["Spark"]),
        new("fireball", "Fireball", "clear",
            ["Fireball", "火球"],
            ["Fireball"]),
        new("flame_wall", "Flame Wall", "combo",
            ["Flame Wall", "烈焰之牆", "烈焰之墙", "烈炎之牆", "火焰之牆", "火焰之墙", "烈焰墙", "烈焰牆"],
            ["FlameWall", "FireWall"]),
        new("explosive_spear", "Explosive Spear", "burst",
            ["Explosive Spear", "爆炸長矛", "爆炸长矛", "爆破战矛", "爆破戰矛", "爆裂長矛"],
            ["ExplosiveSpear"]),
        new("frost_bomb", "Frost Bomb", "combo",
            ["Frost Bomb", "寒霜爆", "冰霜炸彈", "冰霜炸弹"],
            ["FrostBomb"]),
        new("elemental_weakness", "Elemental Weakness", "combo",
            ["Elemental Weakness", "元素要害", "元素詛咒", "元素诅咒"],
            ["ElementalWeakness"]),
        new("pain_offering", "Pain Offering", "buff",
            ["Pain Offering", "苦痛奉獻", "苦痛奉献", "苦痛祭獻", "苦痛祭献"],
            ["PainOffering"]),
        new("raging_spirits", "Raging Spirits", "minion",
            ["Raging Spirits", "憤怒狂靈", "愤怒狂灵", "狂怒之靈", "狂怒之灵"],
            ["RagingSpirits", "SummonRagingSpirit"]),
        new("bind_spectre", "Bind Spectre", "minion",
            ["Bind Spectre", "束縛幽魂", "束缚幽魂", "束縛靈體", "束缚灵体"],
            ["BindSpectre", "RaiseSpectre"]),

        // Ranger / Deadeye
        new("lightning_arrow", "Lightning Arrow", "clear",
            ["Lightning Arrow", "閃電箭矢", "闪电箭矢", "閃電箭", "闪电箭"],
            ["LightningArrow"]),
        new("lightning_rod", "Lightning Rod", "combo",
            ["Lightning Rod", "雷霆之杖", "避雷針", "避雷针", "引雷箭"],
            ["LightningRod"]),
        new("freezing_salvo", "Freezing Salvo", "burst",
            ["Freezing Salvo", "冰凍齊射", "冰冻齐射", "霜凍齊射", "霜冻齐射"],
            ["FreezingSalvo"]),
        new("barrage", "Barrage", "buff",
            ["Barrage", "彈幕", "弹幕"],
            ["Barrage"]),
        new("voltaic_mark", "Voltaic Mark", "combo",
            ["Voltaic Mark", "電流印記", "电流印记", "雷霆印記", "流电印记", "流電印記"],
            ["VoltaicMark"]),
        new("tornado_shot", "Tornado Shot", "burst",
            ["Tornado Shot", "龍捲射擊", "龙卷射击"],
            ["TornadoShot"]),
        new("herald_of_thunder", "Herald of Thunder", "buff",
            ["Herald of Thunder", "閃電之捷", "闪电之捷"],
            ["HeraldOfThunder"]),
        new("herald_of_ice", "Herald of Ice", "buff",
            ["Herald of Ice", "寒冰之捷", "冰霜之捷"],
            ["HeraldOfIce"]),
        new("wind_dancer", "Wind Dancer", "buff",
            ["Wind Dancer", "風魔舞者", "风魔舞者", "風舞者", "风舞者"],
            ["WindDancer"]),

        // Monk
        new("ice_strike", "Ice Strike", "clear",
            ["Ice Strike", "冰擊", "冰击", "寒冰打擊", "寒冰打击"],
            ["IceStrike"]),
        new("frozen_locus", "Frozen Locus", "combo",
            ["Frozen Locus", "寒冰軌跡", "寒冰轨迹"],
            ["FrozenLocus"]),
        new("glacial_cascade", "Glacial Cascade", "clear",
            ["Glacial Cascade", "冰川之刺"],
            ["GlacialCascade"]),
        new("shattering_palm", "Shattering Palm", "combo",
            ["Shattering Palm", "碎冰掌"],
            ["ShatteringPalm"]),
        new("tempest_bell", "Tempest Bell", "burst",
            ["Tempest Bell", "風暴之鐘", "风暴之钟"],
            ["TempestBell"]),
        new("killing_palm", "Killing Palm", "combo",
            ["Killing Palm", "斃命掌", "毙命掌", "奪命掌"],
            ["KillingPalm"]),

        // Supports (EN + TW + CN)
        new("swift_affliction_1", "Swift Affliction I", "support",
            ["Swift Affliction", "極速苦痛", "迅速折磨", "極速腐化", "极速苦痛", "极速腐化"], []),
        new("fortress_1", "Fortress I", "support",
            ["Fortress", "圓形陣地", "圆形阵地", "堡壘", "堡垒", "要塞", "壁壘", "壁垒"], []),
        new("chain_1", "Chain I", "support",
            ["Chain", "連鎖", "连锁"], []),
        new("rapid_attacks_1", "Rapid Attacks I", "support",
            ["Rapid Attacks", "疾速攻擊", "疾速攻击", "快速攻擊"], []),
        new("elemental_armament_1", "Elemental Armament I", "support",
            ["Elemental Armament", "元素武裝", "元素武装"], []),
        new("multishot_1", "Scattershot / Multishot I", "support",
            ["Scattershot", "Multishot", "散射", "多重射擊", "多重射击"], []),
        new("concentrated_area", "Concentrated Area", "support",
            ["Concentrated Area", "Concentrated Effect", "集中效應", "集中效应", "集中範圍", "集中范围"], []),
        new("fire_infusion_1", "Fire Infusion", "support",
            ["Fire Infusion", "火焰灌注", "火焰注能"], []),
        new("lightning_infusion", "Lightning Infusion", "support",
            ["Lightning Infusion", "閃電灌注", "闪电灌注"], []),
        new("cold_infusion", "Cold Infusion", "support",
            ["Cold Infusion", "冰霜灌注", "冰冷灌注"], []),
        new("glaciation", "Glaciation", "support",
            ["Glaciation", "冰川化", "冰結"], []),
        new("short_fuse_1", "Short Fuse I", "support",
            ["Short Fuse", "短暫引信", "短暂引信", "縮短引信"], []),
        new("wildshards_1", "Wildshards I", "support",
            ["Wildshards", "狂野碎片"], []),
        new("pierce_1", "Pierce", "support",
            ["Pierce", "穿透"], []),
        new("arcane_tempo_1", "Arcane Tempo", "support",
            ["Arcane Tempo", "奧術節奏", "奥术节奏"], []),
        new("minion_damage_1", "Feeding Frenzy / Minion Damage I", "support",
            ["Minion Damage", "Feeding Frenzy", "進食狂熱", "进食狂热", "狂熱進食", "召喚物傷害", "召唤物伤害", "狂噬", "嗜血狂熱", "嗜血狂热"], []),
        new("martial_tempo_1", "Martial Tempo", "support",
            ["Martial Tempo", "武藝節奏", "武艺节奏"], []),
        new("meat_shield_1", "Meat Shield", "support",
            ["Meat Shield", "肉盾"], []),
    ];

    private static readonly Dictionary<char, char> TradToSimp = new()
    {
        ['屍'] = '尸', ['術'] = '术', ['髏'] = '髅', ['戰'] = '战', ['氣'] = '气',
        ['號'] = '号', ['寶'] = '宝', ['輔'] = '辅', ['靈'] = '灵', ['體'] = '体',
        ['牆'] = '墙', ['連'] = '连', ['鎖'] = '锁', ['傷'] = '伤', ['喚'] = '唤',
        ['藝'] = '艺', ['節'] = '节', ['奧'] = '奥', ['獻'] = '献', ['憤'] = '愤',
        ['銘'] = '铭', ['級'] = '级', ['劍'] = '剑', ['錘'] = '锤', ['閃'] = '闪',
        ['電'] = '电', ['凍'] = '冻', ['雙'] = '双', ['權'] = '权', ['傳'] = '传',
        ['精'] = '精', ['華'] = '华', ['狙'] = '狙', ['擊'] = '击', ['長'] = '长',
        ['彈'] = '弹', ['風'] = '风', ['鐘'] = '钟', ['縱'] = '纵', ['師'] = '师',
        ['暫'] = '暂', ['極'] = '极', ['熱'] = '热', ['縛'] = '缚', ['詛'] = '诅',
        ['齊'] = '齐', ['針'] = '针', ['記'] = '记', ['斃'] = '毙', ['奪'] = '夺',
        ['衝'] = '冲', ['擊'] = '击', ['鐵'] = '铁', ['護'] = '护', ['萬'] = '万',
    };

    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        // Strip parenthetical explanatory notes used in profile NameZh (e.g. "开掘（掘墓骨刺+临时骨构）" -> "开掘")
        var s = raw.Trim();
        var parenIdx = s.IndexOfAny(['(', '（']);
        if (parenIdx > 0) s = s[..parenIdx].Trim();
        var chars = new List<char>(s.Length);
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch) || ch is ':' or '：' or '-' or '_' or '\'' or '’')
                continue;
            var lower = char.ToLowerInvariant(ch);
            chars.Add(TradToSimp.TryGetValue(lower, out var simp) ? simp : lower);
        }
        return new string(chars.ToArray());
    }

    public static SkillAliasEntry? FindBySkillId(string? skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId)) return null;
        for (int i = 0; i < Entries.Length; i++)
            if (string.Equals(Entries[i].SkillId, skillId, StringComparison.OrdinalIgnoreCase))
                return Entries[i];
        return null;
    }

    public static SkillAliasEntry? FindByIconPath(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath)) return null;
        var stem = ExtractIconStem(iconPath);
        if (string.IsNullOrEmpty(stem)) return null;
        for (int i = 0; i < Entries.Length; i++)
        {
            var stems = Entries[i].IconStems;
            for (int j = 0; j < stems.Length; j++)
            {
                if (stem.Contains(stems[j], StringComparison.OrdinalIgnoreCase)
                    || stems[j].Contains(stem, StringComparison.OrdinalIgnoreCase))
                    return Entries[i];
            }
        }
        return null;
    }

    public static SkillAliasEntry? FindByLocalizedName(string? name)
    {
        var norm = Normalize(name);
        if (string.IsNullOrEmpty(norm)) return null;
        for (int i = 0; i < Entries.Length; i++)
        {
            var names = Entries[i].Names;
            for (int j = 0; j < names.Length; j++)
            {
                var n = Normalize(names[j]);
                if (n.Length >= 2 && (norm.Equals(n, StringComparison.Ordinal)
                    || norm.Contains(n, StringComparison.Ordinal)
                    || n.Contains(norm, StringComparison.Ordinal)))
                    return Entries[i];
            }
        }
        return null;
    }

    public static string ExtractIconStem(string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath)) return "";
        var p = iconPath.Trim();
        var pipe = p.IndexOf('|');
        if (pipe > 0) p = p[..pipe];
        var slash = p.LastIndexOfAny(['/', '\\']);
        if (slash >= 0) p = p[(slash + 1)..];
        if (p.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
            p = p[..^4];
        return p;
    }

    public static List<string> CollectAliases(GemSpec? spec, string? fallbackId = null)
    {
        var list = new List<string>();
        void Add(string? v)
        {
            if (string.IsNullOrWhiteSpace(v)) return;
            var t = v.Trim();
            var paren = t.IndexOfAny(['(', '（']);
            if (paren > 0) t = t[..paren].Trim();
            if (t.Length > 0 && !list.Contains(t, StringComparer.OrdinalIgnoreCase))
                list.Add(t);
        }

        var id = spec?.Id ?? fallbackId;
        var entry = FindBySkillId(id);
        if (entry is not null)
        {
            foreach (var n in entry.Names) Add(n);
        }
        if (spec is not null)
        {
            Add(spec.Name);
            Add(spec.NameZh);
            // Strip Roman numeral tier suffix ("Swift Affliction I" -> "Swift Affliction") as secondary alias
            if (spec.Name.EndsWith(" I", StringComparison.Ordinal) || spec.Name.EndsWith(" II", StringComparison.Ordinal))
                Add(spec.Name[..spec.Name.LastIndexOf(' ')]);
        }
        return list;
    }

    public static bool NameMatchesSpec(string? observedName, GemSpec? spec, string? fallbackId = null)
    {
        var obsNorm = Normalize(observedName);
        if (string.IsNullOrEmpty(obsNorm)) return false;

        foreach (var alias in CollectAliases(spec, fallbackId))
        {
            var aNorm = Normalize(alias);
            if (aNorm.Length < 2) continue;
            if (obsNorm.Equals(aNorm, StringComparison.Ordinal)
                || obsNorm.Contains(aNorm, StringComparison.Ordinal)
                || aNorm.Contains(obsNorm, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static IReadOnlyList<string> GetIconStems(GemSpec? spec, string? fallbackId = null)
    {
        var entry = FindBySkillId(spec?.Id ?? fallbackId);
        if (entry is not null && entry.IconStems.Length > 0)
            return entry.IconStems;
        if (spec is not null && !string.IsNullOrWhiteSpace(spec.Name))
        {
            var compact = new string(spec.Name.Where(char.IsLetterOrDigit).ToArray());
            if (compact.Length >= 3) return [compact];
        }
        return Array.Empty<string>();
    }

    public static (string CanonicalName, IReadOnlyList<string> Aliases, IReadOnlyList<string> IconStems) ResolveQuery(string query)
    {
        var raw = (query ?? "").Trim();
        if (raw.Length == 0)
            return ("", Array.Empty<string>(), Array.Empty<string>());

        var stripped = raw;
        if (stripped.EndsWith("Player", StringComparison.OrdinalIgnoreCase) && stripped.Length > 6)
            stripped = stripped[..^6];
        if (stripped.StartsWith("WeaponGranted", StringComparison.OrdinalIgnoreCase) && stripped.Length > 13)
            stripped = stripped[13..];
        if (stripped.StartsWith("Summon", StringComparison.OrdinalIgnoreCase) && stripped.Length > 6)
            stripped = stripped[6..];
        if (stripped.StartsWith("Command", StringComparison.OrdinalIgnoreCase) && stripped.Length > 7)
            stripped = stripped[7..];

        var normRaw = Normalize(raw);
        var normStripped = Normalize(stripped);
        SkillAliasEntry? matched = FindBySkillId(raw);
        if (matched is null)
        {
            for (int i = 0; i < Entries.Length && matched is null; i++)
            {
                var e = Entries[i];
                if (Normalize(e.SkillId) == normRaw || Normalize(e.SkillId) == normStripped
                    || Normalize(e.CanonicalName) == normRaw || Normalize(e.CanonicalName) == normStripped)
                {
                    matched = e;
                    break;
                }
                for (int j = 0; j < e.Names.Length; j++)
                {
                    var n = Normalize(e.Names[j]);
                    if (n == normRaw || n == normStripped
                        || (normStripped.Length >= 4 && (n.Contains(normStripped, StringComparison.Ordinal) || normStripped.Contains(n, StringComparison.Ordinal))))
                    {
                        matched = e;
                        break;
                    }
                }
                if (matched is not null) break;
                for (int j = 0; j < e.IconStems.Length; j++)
                {
                    var st = Normalize(e.IconStems[j]);
                    if (st == normRaw || st == normStripped || st.Contains(normStripped, StringComparison.Ordinal))
                    {
                        matched = e;
                        break;
                    }
                }
            }
        }

        var aliases = new List<string>();
        var stems = new List<string>();
        void AddUnique(List<string> list, string v)
        {
            var t = v.Trim();
            if (t.Length > 0 && !list.Contains(t, StringComparer.OrdinalIgnoreCase))
                list.Add(t);
        }

        if (matched is not null)
        {
            AddUnique(aliases, matched.CanonicalName);
            foreach (var n in matched.Names) AddUnique(aliases, n);
            foreach (var st in matched.IconStems) AddUnique(stems, st);
        }
        AddUnique(aliases, raw);
        if (!string.Equals(stripped, raw, StringComparison.OrdinalIgnoreCase))
            AddUnique(aliases, stripped);
        var compact = new string(stripped.Where(char.IsLetterOrDigit).ToArray());
        if (compact.Length >= 3)
            AddUnique(stems, compact);

        return (matched?.CanonicalName ?? raw, aliases, stems);
    }
}

/// <summary>
/// Pure, idempotent combat-preparation planner covering uncut gem engraving, cut skill equipping,
/// support gem socketing, unused Spirit minion allocation, and live skill-bar keybinding + rotation sync.
/// </summary>
public static class CombatPrepPlanner
{
    private static readonly string[] PreferredActiveKeys = ["Q", "W", "E", "R", "T", "RMB"];

    public static bool IsSkillBoundOnBar(Poe2Live.SkillBarUiInfo? bar, GemSpec? spec, string? skillId = null)
    {
        if (bar is null || bar.Slots.Count == 0) return false;
        var stems = SkillAliasCatalog.GetIconStems(spec, skillId);
        if (stems.Count == 0) return false;
        for (int i = 0; i < bar.Slots.Count; i++)
        {
            var s = bar.Slots[i];
            if (!s.IsBound || string.IsNullOrEmpty(s.IconPath)) continue;
            var iconStem = SkillAliasCatalog.ExtractIconStem(s.IconPath);
            for (int j = 0; j < stems.Count; j++)
            {
                if (iconStem.Contains(stems[j], StringComparison.OrdinalIgnoreCase)
                    || stems[j].Contains(iconStem, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    public static bool IsSkillOwnedInPanel(Poe2Live.SkillsPanelUiInfo? panel, GemSpec? spec, string? skillId = null)
    {
        if (panel is null || panel.Rows.Count == 0) return false;
        for (int i = 0; i < panel.Rows.Count; i++)
        {
            var row = panel.Rows[i];
            if (SkillAliasCatalog.NameMatchesSpec(row.Title, spec, skillId)
                || (!string.IsNullOrEmpty(row.CommandSubSkillTitle)
                    && SkillAliasCatalog.NameMatchesSpec(row.CommandSubSkillTitle, spec, skillId)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Maps a PoE2 active/spirit skill's character UnlockLevel to its minimum Uncut Gem Tier (I/III/V/VII/IX/XI/XIII),
    /// verified live on TW PoE2 1.0 GemCutting UI (Row I = UnlockLevel 1-4, Row III = UnlockLevel 5-8 e.g. Essence Drain).
    /// Prevents Lv 1-2 uncut gems from endlessly clicking greyed-out Tier III+ cards like Essence Drain.
    /// </summary>
    public static int EstimateRequiredUncutGemTier(int unlockLevel) => unlockLevel switch
    {
        <= 2 => 1,
        <= 6 => 3,
        <= 11 => 5,
        <= 16 => 7,
        <= 22 => 9,
        <= 28 => 11,
        _ => 13,
    };

    /// <summary>
    /// Plans which uncut Skill / Spirit / Support gems in the bag should be engraved via <c>UiRoot[57/58/59]</c>.
    /// Idempotent: skips any skill already socketed in <c>SkillsPanel</c> or already sitting cut in the bag.
    /// </summary>
    public static IReadOnlyList<PlannedGemCut> PlanUncutGemEngraving(
        BuildProfile profile,
        BuildStage stage,
        int charLevel,
        Poe2Live.SkillsPanelUiInfo? skillsPanel,
        IReadOnlyList<BagGemCandidate> bagGems,
        Poe2Live.SkillBarUiInfo? skillBar = null)
    {
        var plan = new List<PlannedGemCut>();
        if (bagGems.Count == 0) return plan;

        var plannedSkillIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool AlreadyInBagCut(GemSpec spec) =>
            bagGems.Any(b => b.Parsed.IsCutGem && SkillAliasCatalog.NameMatchesSpec(b.Parsed.Name, spec, spec.Id));

        foreach (var bg in bagGems)
        {
            if (!bg.Parsed.IsUncutGem) continue;

            if (bg.Parsed.GemKind == Poe2GemKind.UncutSkill)
            {
                // If the character is wielding a caster weapon (Wand/Staff skill present on HUD skill bar or G panel)
                // without any Spear weapon skill, skip Spear-only attacks (e.g. Explosive Spear) so a Wand+Sceptre Witch
                // engraves Contagion / Essence Drain first.
                static bool IsCasterWeaponToken(string s) =>
                    s.Contains("ChaosBolt", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("Chaos Bolt", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("混沌箭", StringComparison.Ordinal)
                    || s.Contains("混沌弩箭", StringComparison.Ordinal)
                    || s.Contains("BoneBlast", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("Bone Blast", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("骸骨爆破", StringComparison.Ordinal)
                    || s.Contains("VolatileDead", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("Firebolt", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("FreezingShards", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("LivingBomb", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("PowerSiphon", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("ManaDrain", StringComparison.OrdinalIgnoreCase)
                    || s.Contains("魔力吸取", StringComparison.Ordinal)
                    || s.Contains("LightningBolt", StringComparison.OrdinalIgnoreCase);

                var hasCasterWeaponSkill = (skillBar?.Slots.Any(sl => sl.IsBound && IsCasterWeaponToken(sl.IconPath)) == true)
                    || (skillsPanel?.Rows.Any(r => r.IsItemGranted && IsCasterWeaponToken(r.Title)) == true);
                var hasSpearWeaponSkill = (skillBar?.Slots.Any(sl => sl.IsBound && sl.IconPath.Contains("Spear", StringComparison.OrdinalIgnoreCase)) == true)
                    || (skillsPanel?.Rows.Any(r => r.IsItemGranted && (r.Title.Contains("Spear", StringComparison.OrdinalIgnoreCase) || r.Title.Contains("長矛", StringComparison.Ordinal) || r.Title.Contains("长矛", StringComparison.Ordinal))) == true);
                // Never waste an Uncut Skill Gem on Spear-only skills (e.g. Explosive Spear) on a Witch or caster
                // until a Spear is actually equipped; engrave Contagion / Essence Drain first!
                var skipSpearOnlySkills = !hasSpearWeaponSkill
                    && (hasCasterWeaponSkill
                        || string.Equals(profile.ClassName, "Witch", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(profile.ClassName, "Sorceress", StringComparison.OrdinalIgnoreCase));

                // 0) Persistent Skeleton / Spectre minions in PoE2 are engraved from UNCUT SKILL GEMS
                //    (e.g. Skeletal Arsonist at Tier 3 / Lv 3 Uncut Skill Gem, Skeletal Sniper at Tier 1),
                //    even though they reserve Spirit once socketed! Prioritize missing ranged core minions
                //    (Arsonist / Sniper / Spectre) FIRST!
                GemSpec? pick = null;
                var isUpgrade = false;
                foreach (var spiritId in stage.SpiritOrderDefault)
                {
                    var mSpec = profile.FindGem(spiritId);
                    if (mSpec is null) continue;
                    if (mSpec.Tags.Any(t => t.Equals("ItemGranted", StringComparison.OrdinalIgnoreCase))) continue;
                    var isSkillCutMinion = mSpec.Tags.Any(t =>
                        t.Equals("Skeleton", StringComparison.OrdinalIgnoreCase)
                        || t.Equals("Spectre", StringComparison.OrdinalIgnoreCase));
                    if (!isSkillCutMinion) continue;
                    if (mSpec.Id.Contains("warrior", StringComparison.OrdinalIgnoreCase)) continue;
                    if (mSpec.UnlockLevel > Math.Max(charLevel, bg.Parsed.GemLevel)) continue;
                    if (bg.Parsed.GemLevel > 0 && bg.Parsed.GemLevel < EstimateRequiredUncutGemTier(mSpec.UnlockLevel)) continue;
                    if (plannedSkillIds.Contains(mSpec.Id)) continue;
                    if (IsSkillOwnedInPanel(skillsPanel, mSpec, mSpec.Id)
                        || IsSkillBoundOnBar(skillBar, mSpec, mSpec.Id)
                        || AlreadyInBagCut(mSpec)) continue;
                    pick = mSpec;
                    break;
                }

                // 0.5) High-tier Uncut Skill Gems (Lv >= 3): once all REQUIRED core active skills (e.g. Contagion / Flame Wall)
                //      are already owned, ALWAYS upgrade existing core ranged persistent minions (Skeletal Arsonist FIRST,
                //      then Skeletal Sniper) BEFORE spending a high-level gem on optional active spells like Essence Drain or Frost Bomb!
                var hasMissingRequiredActive = stage.SkillSetups.Any(setup =>
                {
                    if (!setup.Required) return false;
                    var spec = profile.FindGem(setup.SkillId);
                    if (spec is null || spec.Kind != GemKind.Active) return false;
                    if (skipSpearOnlySkills && spec.Id.Contains("spear", StringComparison.OrdinalIgnoreCase)) return false;
                    if (spec.UnlockLevel > Math.Max(charLevel, bg.Parsed.GemLevel)) return false;
                    if (bg.Parsed.GemLevel > 0 && bg.Parsed.GemLevel < EstimateRequiredUncutGemTier(spec.UnlockLevel)) return false;
                    if (plannedSkillIds.Contains(spec.Id)) return false;
                    return !IsSkillOwnedInPanel(skillsPanel, spec, spec.Id)
                        && !IsSkillBoundOnBar(skillBar, spec, spec.Id)
                        && !AlreadyInBagCut(spec);
                });
                if (pick is null && !hasMissingRequiredActive && skillsPanel is { Rows.Count: > 0 } && bg.Parsed.GemLevel >= 3)
                {
                    foreach (var spiritId in stage.SpiritOrderDefault)
                    {
                        var mSpec = profile.FindGem(spiritId);
                        if (mSpec is null || mSpec.Id.Contains("warrior", StringComparison.OrdinalIgnoreCase)) continue;
                        var isSkillCutMinion = mSpec.Tags.Any(t =>
                            t.Equals("Skeleton", StringComparison.OrdinalIgnoreCase)
                            || t.Equals("Spectre", StringComparison.OrdinalIgnoreCase));
                        if (!isSkillCutMinion) continue;
                        var mRow = skillsPanel.Rows.FirstOrDefault(r => !r.IsItemGranted && SkillAliasCatalog.NameMatchesSpec(r.Title, mSpec, mSpec.Id));
                        if (mRow is not null && mRow.GemLevel < bg.Parsed.GemLevel && plannedSkillIds.Add($"upg:{mSpec.Id}"))
                        {
                            pick = mSpec;
                            isUpgrade = true;
                            break;
                        }
                    }
                }

                // 1) Missing active skill from current stage (unlocked for char level & uncut gem level)
                if (pick is null)
                {
                    foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
                    {
                        var spec = profile.FindGem(setup.SkillId);
                        if (spec is null || spec.Kind != GemKind.Active) continue;
                        if (skipSpearOnlySkills && spec.Id.Contains("spear", StringComparison.OrdinalIgnoreCase)) continue;
                        if (spec.UnlockLevel > Math.Max(charLevel, bg.Parsed.GemLevel)) continue;
                        if (bg.Parsed.GemLevel > 0 && bg.Parsed.GemLevel < EstimateRequiredUncutGemTier(spec.UnlockLevel)) continue;
                        if (plannedSkillIds.Contains(spec.Id)) continue;
                        if (IsSkillOwnedInPanel(skillsPanel, spec, spec.Id)
                            || IsSkillBoundOnBar(skillBar, spec, spec.Id)
                            || AlreadyInBagCut(spec)) continue;
                        pick = spec;
                        break;
                    }
                }

                // 2) If all active skills for stage are already owned, check if a higher-level uncut gem can upgrade one.
                //    Live PoE2 meta: prioritize upgrading persistent minion gems (e.g. Skeletal Arsonist / Sniper)
                //    and core damage skills (Essence Drain / Flame Wall), while avoiding upgrading Contagion early (mana spike).
                if (pick is null && skillsPanel is { Rows.Count: > 0 } && bg.Parsed.GemLevel > 1)
                {
                    foreach (var spiritId in stage.SpiritOrderDefault)
                    {
                        var mSpec = profile.FindGem(spiritId);
                        if (mSpec is null || mSpec.Id.Contains("warrior", StringComparison.OrdinalIgnoreCase)) continue;
                        var mRow = skillsPanel.Rows.FirstOrDefault(r => !r.IsItemGranted && SkillAliasCatalog.NameMatchesSpec(r.Title, mSpec, mSpec.Id));
                        if (mRow is not null && mRow.GemLevel < bg.Parsed.GemLevel && plannedSkillIds.Add($"upg:{mSpec.Id}"))
                        {
                            pick = mSpec;
                            isUpgrade = true;
                            break;
                        }
                    }

                    if (pick is null)
                    {
                        foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
                        {
                            var spec = profile.FindGem(setup.SkillId);
                            if (spec is null || spec.Kind != GemKind.Active) continue;
                            if (string.Equals(spec.Id, "contagion", StringComparison.OrdinalIgnoreCase) && charLevel < 20) continue;
                            if (spec.MaxRecommendedLevel.HasValue && bg.Parsed.GemLevel > spec.MaxRecommendedLevel.Value) continue;
                            var row = skillsPanel.Rows.FirstOrDefault(r => !r.IsItemGranted && SkillAliasCatalog.NameMatchesSpec(r.Title, spec, spec.Id));
                            if (row is not null && row.GemLevel < bg.Parsed.GemLevel && plannedSkillIds.Add($"upg:{spec.Id}"))
                            {
                                pick = spec;
                                isUpgrade = true;
                                break;
                            }
                        }
                    }
                }

                if (pick is not null)
                {
                    if (!isUpgrade) plannedSkillIds.Add(pick.Id);
                    plan.Add(new PlannedGemCut(
                        bg.BagIndex, pick.Id, pick.Name, pick.NameZh,
                        SkillAliasCatalog.CollectAliases(pick, pick.Id),
                        "Skill", isUpgrade,
                        isUpgrade
                            ? $"使用 {bg.Parsed.GemLevel} 级未铭刻技能宝石升级 {pick.NameZh}"
                            : $"铭刻阶段核心技能宝石 {pick.NameZh} ({pick.Name})"));
                }
            }
            else if (bg.Parsed.GemKind == Poe2GemKind.UncutSpirit)
            {
                GemSpec? pick = null;
                var isSpiritUpgrade = false;
                foreach (var spiritId in stage.SpiritOrderDefault)
                {
                    var spec = profile.FindGem(spiritId);
                    if (spec is null || spec.Kind != GemKind.Spirit) continue;
                    if (spec.Tags.Any(t => t.Equals("ItemGranted", StringComparison.OrdinalIgnoreCase))) continue;
                    // Skeleton / Spectre minions are engraved from Uncut Skill Gems, NOT Uncut Spirit Gems!
                    if (spec.Tags.Any(t => t.Equals("Skeleton", StringComparison.OrdinalIgnoreCase)
                        || t.Equals("Spectre", StringComparison.OrdinalIgnoreCase))) continue;
                    if (spec.UnlockLevel > Math.Max(charLevel, bg.Parsed.GemLevel)) continue;
                    if (bg.Parsed.GemLevel > 0 && bg.Parsed.GemLevel < EstimateRequiredUncutGemTier(spec.UnlockLevel)) continue;
                    if (plannedSkillIds.Contains(spec.Id)) continue;
                    if (IsSkillOwnedInPanel(skillsPanel, spec, spec.Id)
                        || IsSkillBoundOnBar(skillBar, spec, spec.Id)
                        || AlreadyInBagCut(spec)) continue;
                    pick = spec;
                    break;
                }

                if (pick is null && skillsPanel is { Rows.Count: > 0 } && bg.Parsed.GemLevel > 1)
                {
                    foreach (var spiritId in stage.SpiritOrderDefault)
                    {
                        var spec = profile.FindGem(spiritId);
                        if (spec is null || spec.Kind != GemKind.Spirit) continue;
                        if (spec.Tags.Any(t => t.Equals("ItemGranted", StringComparison.OrdinalIgnoreCase))) continue;
                        if (spec.Tags.Any(t => t.Equals("Skeleton", StringComparison.OrdinalIgnoreCase)
                            || t.Equals("Spectre", StringComparison.OrdinalIgnoreCase))) continue;
                        var mRow = skillsPanel.Rows.FirstOrDefault(r => !r.IsItemGranted && SkillAliasCatalog.NameMatchesSpec(r.Title, spec, spec.Id));
                        if (mRow is not null && mRow.GemLevel < bg.Parsed.GemLevel && plannedSkillIds.Add($"upg:{spec.Id}"))
                        {
                            pick = spec;
                            isSpiritUpgrade = true;
                            break;
                        }
                    }
                }

                if (pick is not null)
                {
                    if (!isSpiritUpgrade) plannedSkillIds.Add(pick.Id);
                    plan.Add(new PlannedGemCut(
                        bg.BagIndex, pick.Id, pick.Name, pick.NameZh,
                        SkillAliasCatalog.CollectAliases(pick, pick.Id),
                        "Spirit", IsUpgrade: isSpiritUpgrade,
                        isSpiritUpgrade
                            ? $"使用高等级精魂宝石升级 {pick.NameZh} ({pick.Name} -> Lv{bg.Parsed.GemLevel})"
                            : $"铭刻阶段核心精魂宝石 {pick.NameZh} ({pick.Name})"));
                }
            }
            else if (bg.Parsed.GemKind == Poe2GemKind.UncutSupport)
            {
                var candidates = new List<GemSpec>();
                var seenSupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void TryAddSupportCandidate(GemSpec? sup, int maxLv)
                {
                    if (sup is null || sup.Kind != GemKind.Support) return;
                    if (sup.UnlockLevel > maxLv) return;
                    if (plannedSkillIds.Contains(sup.Id) || AlreadyInBagCut(sup) || !seenSupIds.Add(sup.Id)) return;
                    if (!HasSupportAttributeCapacity(skillsPanel, sup.BaseRequirements.Strength, sup.BaseRequirements.Dexterity, sup.BaseRequirements.Intelligence))
                        return;
                    candidates.Add(sup);
                }

                int setupMaxLv = Math.Max(charLevel, bg.Parsed.GemLevel * 12);
                foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
                {
                    var parentSpec = profile.FindGem(setup.SkillId);
                    var parentRow = skillsPanel?.Rows.FirstOrDefault(r => SkillAliasCatalog.NameMatchesSpec(r.Title, parentSpec, setup.SkillId));
                    if (parentRow is not null && !parentRow.SupportSockets.Any(s => !s.IsOccupied))
                        continue;

                    foreach (var supId in setup.SupportOrder)
                        TryAddSupportCandidate(profile.FindGem(supId), setupMaxLv);
                }

                int fallbackMaxLv = Math.Max(charLevel, 4);
                foreach (var sup in profile.Gems.Where(g => g.Kind == GemKind.Support).OrderBy(g => g.UpgradePriority))
                    TryAddSupportCandidate(sup, fallbackMaxLv);

                if (candidates.Count > 0)
                {
                    var pick = candidates[0];
                    var fallbacks = candidates.Skip(1).Take(5).Select(c => c.Name).ToArray();
                    plannedSkillIds.Add(pick.Id);
                    plan.Add(new PlannedGemCut(
                        bg.BagIndex, pick.Id, pick.Name, pick.NameZh,
                        SkillAliasCatalog.CollectAliases(pick, pick.Id),
                        "Support", IsUpgrade: false,
                        $"铭刻推荐辅助宝石 {pick.NameZh} ({pick.Name})",
                        fallbacks));
                }
            }
        }

        return plan;
    }

    /// <summary>
    /// Plans socketing cut Skill / Spirit gems from the bag into empty rows in <c>UiRoot[50]</c>.
    /// Skips duplicates of skills already equipped in the Skills panel.
    /// </summary>
    public static IReadOnlyList<PlannedSkillEquip> PlanCutSkillEquipping(
        BuildProfile profile,
        BuildStage stage,
        Poe2Live.SkillsPanelUiInfo? skillsPanel,
        IReadOnlyList<BagGemCandidate> bagGems)
    {
        var plan = new List<PlannedSkillEquip>();
        if (skillsPanel is null || skillsPanel.EmptySkillGemSlots.Count == 0 || bagGems.Count == 0)
            return plan;

        var equippedNorms = new HashSet<string>(
            skillsPanel.Rows.Select(r => SkillAliasCatalog.Normalize(r.Title)).Where(s => s.Length > 0),
            StringComparer.Ordinal);
        int nextEmptySlot = 0;

        foreach (var bg in bagGems)
        {
            if (nextEmptySlot >= skillsPanel.EmptySkillGemSlots.Count) break;
            if (bg.Parsed.GemKind is not (Poe2GemKind.CutSkill or Poe2GemKind.CutSpirit)) continue;

            var gemNorm = SkillAliasCatalog.Normalize(bg.Parsed.Name);
            if (string.IsNullOrEmpty(gemNorm)) continue;

            // Duplicate guard: never equip a second copy of a skill already present in G!
            if (equippedNorms.Contains(gemNorm)) continue;
            var aliasEntry = SkillAliasCatalog.FindByLocalizedName(bg.Parsed.Name);
            var spec = aliasEntry is not null ? profile.FindGem(aliasEntry.SkillId) : null;
            if (spec is not null && IsSkillOwnedInPanel(skillsPanel, spec, spec.Id)) continue;
            if (aliasEntry is not null && IsSkillOwnedInPanel(skillsPanel, null, aliasEntry.SkillId)) continue;

            // Only equip gems that belong to our build profile (or any Spirit/Minion/Spell gem matching class)
            var isStageOrProfileGem = spec is not null
                || stage.SkillSetups.Any(s => SkillAliasCatalog.NameMatchesSpec(bg.Parsed.Name, profile.FindGem(s.SkillId), s.SkillId))
                || stage.SpiritOrderDefault.Any(id => SkillAliasCatalog.NameMatchesSpec(bg.Parsed.Name, profile.FindGem(id), id));
            if (!isStageOrProfileGem && skillsPanel.Rows.Count >= 4)
                continue;

            equippedNorms.Add(gemNorm);
            plan.Add(new PlannedSkillEquip(
                bg.BagIndex,
                bg.Parsed.Name,
                skillsPanel.EmptySkillGemSlots[nextEmptySlot++],
                $"将背包中的已铭刻宝石 \"{bg.Parsed.Name}\" 嵌入技能栏空槽"));
        }

        return plan;
    }

    /// <summary>
    /// Plans socketing cut Support Gems from the bag into open support sockets (<c>row.2..6</c>)
    /// of equipped skills in <c>UiRoot[50]</c>, respecting PoE2's Str/Dex/Int support gem capacity.
    /// </summary>
    public static IReadOnlyList<PlannedSupportSocket> PlanSupportSocketing(
        BuildProfile profile,
        BuildStage stage,
        Poe2Live.SkillsPanelUiInfo? skillsPanel,
        IReadOnlyList<BagGemCandidate> bagGems,
        IReadOnlySet<(string SupportName, int RowIndex)>? rejectedPairs = null)
    {
        var plan = new List<PlannedSupportSocket>();
        if (skillsPanel is null || skillsPanel.Rows.Count == 0 || bagGems.Count == 0)
            return plan;

        var strRem = skillsPanel.SupportCapStrMax > 0 ? Math.Max(0, skillsPanel.SupportCapStrMax - skillsPanel.SupportCapStrUsed) : int.MaxValue;
        var dexRem = skillsPanel.SupportCapDexMax > 0 ? Math.Max(0, skillsPanel.SupportCapDexMax - skillsPanel.SupportCapDexUsed) : int.MaxValue;
        var intRem = skillsPanel.SupportCapIntMax > 0 ? Math.Max(0, skillsPanel.SupportCapIntMax - skillsPanel.SupportCapIntUsed) : int.MaxValue;

        var usedSockets = new HashSet<(int RowIdx, int SockIdx)>();

        foreach (var bg in bagGems)
        {
            if (bg.Parsed.GemKind != Poe2GemKind.CutSupport) continue;

            var (attrKind, hasCap) = CheckAndIdentifySupportAttr(bg.Parsed, profile, strRem, dexRem, intRem);
            if (!hasCap) continue;

            var normSupName = bg.Parsed.Name.Trim().ToLowerInvariant();
            var candidates = new List<PlannedSupportCandidate>();
            var seenRows = new HashSet<int>();

            void TryAddRow(Poe2Live.SkillPanelRowInfo? row)
            {
                if (row is null || !seenRows.Add(row.RowIndex)) return;
                if (rejectedPairs is not null && rejectedPairs.Contains((normSupName, row.RowIndex))) return;
                var openSock = row.SupportSockets.FirstOrDefault(s =>
                    !s.IsOccupied && !usedSockets.Contains((row.RowIndex, s.SocketIndex)));
                if (openSock is not null)
                    candidates.Add(new PlannedSupportCandidate(row.RowIndex, row.Title, openSock.SocketIndex, openSock.Rect));
            }

            var supAlias = SkillAliasCatalog.FindByLocalizedName(bg.Parsed.Name);
            foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
            {
                var matchesSetupSupport = setup.SupportOrder.Any(supId =>
                    SkillAliasCatalog.NameMatchesSpec(bg.Parsed.Name, profile.FindGem(supId), supId)
                    || (supAlias is not null && string.Equals(supAlias.SkillId, supId, StringComparison.OrdinalIgnoreCase)));
                if (!matchesSetupSupport) continue;

                var row = skillsPanel.Rows.FirstOrDefault(r =>
                    SkillAliasCatalog.NameMatchesSpec(r.Title, profile.FindGem(setup.SkillId), setup.SkillId));
                TryAddRow(row);
            }

            if (IsMinionTaggedSupport(bg.Parsed))
            {
                var orderedMinionRows = skillsPanel.Rows
                    .Where(r => r.IsMinionRow)
                    .OrderBy(r => r.IsItemGranted ? 2 : (r.Title.Contains("縱火", StringComparison.Ordinal) || r.Title.Contains("纵火", StringComparison.Ordinal) || r.Title.Contains("Arsonist", StringComparison.OrdinalIgnoreCase) ? 0 : 1));
                foreach (var row in orderedMinionRows)
                    TryAddRow(row);
            }

            var orderedFallbackRows = skillsPanel.Rows
                .OrderBy(r => r.IsItemGranted ? 4
                    : (r.Title.Contains("靈魂吸取", StringComparison.Ordinal) || r.Title.Contains("精华吸取", StringComparison.Ordinal) || r.Title.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase) || r.Title.Contains("縱火", StringComparison.Ordinal) || r.Title.Contains("纵火", StringComparison.Ordinal) || r.Title.Contains("Arsonist", StringComparison.OrdinalIgnoreCase) ? 0
                    : (r.Title.Contains("憤怒狂靈", StringComparison.Ordinal) || r.Title.Contains("愤怒狂灵", StringComparison.Ordinal) || r.Title.Contains("Raging Spirits", StringComparison.OrdinalIgnoreCase) || r.Title.Contains("烈焰", StringComparison.Ordinal) || r.Title.Contains("Flame", StringComparison.OrdinalIgnoreCase) ? 1
                    : (r.Title.Contains("狙擊", StringComparison.Ordinal) || r.Title.Contains("狙击", StringComparison.Ordinal) || r.Title.Contains("Sniper", StringComparison.OrdinalIgnoreCase) ? 2 : 3))));
            foreach (var row in orderedFallbackRows)
                TryAddRow(row);

            if (candidates.Count > 0)
            {
                var primary = candidates[0];
                var fallbacks = candidates.Count > 1 ? candidates.Skip(1).ToList() : null;
                usedSockets.Add((primary.RowIndex, primary.SocketIndex));
                if (attrKind == AttributeKind.Strength && strRem < int.MaxValue) strRem--;
                else if (attrKind == AttributeKind.Dexterity && dexRem < int.MaxValue) dexRem--;
                else if (attrKind == AttributeKind.Intelligence && intRem < int.MaxValue) intRem--;

                plan.Add(new PlannedSupportSocket(
                    bg.BagIndex,
                    bg.Parsed.Name,
                    primary.RowIndex,
                    primary.SkillTitle,
                    primary.SocketIndex,
                    primary.SocketRect,
                    $"将辅助宝石 \"{bg.Parsed.Name}\" 嵌入技能 \"{primary.SkillTitle}\" 第 {primary.SocketIndex + 1} 辅助孔",
                    fallbacks));
            }
        }

        return plan;
    }

    /// <summary>
    /// Plans persistent minion Spirit <c>+</c> allocations in <c>UiRoot[50]</c> ordered by the build stage's
    /// <see cref="BuildStage.SpiritOrderDefault"/>. Returns empty if unused Spirit is below 20.
    /// </summary>
    public static IReadOnlyList<PlannedSpiritDecrease> PlanSpiritReclaimFromMelee(
        BuildProfile profile,
        BuildStage stage,
        Poe2Live.SkillsPanelUiInfo? skillsPanel)
    {
        var plan = new List<PlannedSpiritDecrease>();
        if (skillsPanel is null || skillsPanel.Rows.Count == 0)
            return plan;

        var warriorSpec = profile.FindGem("skeletal_warrior");
        var hasRangedOrCoreMinion = skillsPanel.Rows.Any(r =>
            r.IsMinionRow
            && !SkillAliasCatalog.NameMatchesSpec(r.Title, warriorSpec, "skeletal_warrior"));
        if (!hasRangedOrCoreMinion)
            return plan;

        if (skillsPanel.SpiritAvailable >= skillsPanel.SpiritMax)
            return plan;

        foreach (var row in skillsPanel.Rows)
        {
            if (!row.IsMinionRow || row.MinusButtonRect is not { IsValid: true })
                continue;
            if (!SkillAliasCatalog.NameMatchesSpec(row.Title, warriorSpec, "skeletal_warrior"))
                continue;
            // NEVER reclaim 0-Spirit weapon/sceptre-granted free Skeletal Warriors (IsItemGranted == true):
            // decrementing them saves 0 Spirit while deleting our 2 free melee meatshields!
            if (row.IsItemGranted)
                continue;
            // For paid socketed Skeletal Warrior gems (!IsItemGranted), reclaim ALL wasted Spirit into ranged summons!
            if (row.MinionCount > 0)
            {
                plan.Add(new PlannedSpiritDecrease(
                    row.RowIndex,
                    row.Title,
                    row.MinionCount,
                    row.MinusButtonRect.Value,
                    $"收回浪费在近战废物 \"{row.Title}\" (当前 {row.MinionCount}) 上的精魂，全部转给远程主力召唤物"));
            }
        }
        return plan;
    }

    public static IReadOnlyList<PlannedSpiritIncrease> PlanSpiritAllocation(
        BuildProfile profile,
        BuildStage stage,
        Poe2Live.SkillsPanelUiInfo? skillsPanel)
    {
        var plan = new List<PlannedSpiritIncrease>();
        if (skillsPanel is null || skillsPanel.Rows.Count == 0)
            return plan;

        var minionRows = skillsPanel.Rows
            .Where(r => r.IsMinionRow && r.PlusButtonRect is { IsValid: true })
            .ToList();
        if (minionRows.Count == 0) return plan;

        var warriorSpec = profile.FindGem("skeletal_warrior");
        var added = new HashSet<int>();
        int prio = 0;

        // Restore 0-Spirit weapon/sceptre-granted free Skeletal Warriors (typically 2) even when SpiritAvailable < 20,
        // so we never fight a Boss with 0 free Sceptre meatshields!
        foreach (var row in minionRows)
        {
            if (row.IsItemGranted
                && row.MinionCount < 2
                && SkillAliasCatalog.NameMatchesSpec(row.Title, warriorSpec, "skeletal_warrior"))
            {
                added.Add(row.RowIndex);
                plan.Add(new PlannedSpiritIncrease(
                    row.RowIndex, row.Title, row.MinionCount, row.PlusButtonRect!.Value, prio++,
                    $"恢复武器自带的 0 精魂免费召唤 \"{row.Title}\" ({row.MinionCount}->2)"));
            }
        }

        if (skillsPanel.SpiritAvailable < 20)
            return plan;

        var hasRangedOrCoreMinion = minionRows.Any(r =>
            !SkillAliasCatalog.NameMatchesSpec(r.Title, warriorSpec, "skeletal_warrior"));

        // First follow stage SpiritOrderDefault priority (strictly NEVER dump paid Spirit into melee Skeletal Warriors
        // once any ranged/core persistent minion like Skeletal Arsonist / Sniper / Spectre is equipped!)
        foreach (var spiritId in stage.SpiritOrderDefault)
        {
            if (hasRangedOrCoreMinion && string.Equals(spiritId, "skeletal_warrior", StringComparison.OrdinalIgnoreCase))
                continue;
            var spec = profile.FindGem(spiritId);
            foreach (var row in minionRows)
            {
                if (added.Contains(row.RowIndex)) continue;
                if (hasRangedOrCoreMinion && SkillAliasCatalog.NameMatchesSpec(row.Title, warriorSpec, "skeletal_warrior"))
                    continue;
                if (!SkillAliasCatalog.NameMatchesSpec(row.Title, spec, spiritId)) continue;
                added.Add(row.RowIndex);
                plan.Add(new PlannedSpiritIncrease(
                    row.RowIndex, row.Title, row.MinionCount, row.PlusButtonRect!.Value, prio++,
                    $"按构筑精魂优先级增加常驻召唤 \"{row.Title}\" (当前 {row.MinionCount}，剩余精魂 {skillsPanel.SpiritAvailable}/{skillsPanel.SpiritMax})"));
            }
        }

        // Then any remaining non-warrior persistent minion rows (never waste leftover Spirit on melee Skeletal Warriors!)
        foreach (var row in minionRows)
        {
            if (hasRangedOrCoreMinion && SkillAliasCatalog.NameMatchesSpec(row.Title, warriorSpec, "skeletal_warrior"))
                continue;
            if (!added.Add(row.RowIndex)) continue;
            plan.Add(new PlannedSpiritIncrease(
                row.RowIndex, row.Title, row.MinionCount, row.PlusButtonRect!.Value, prio++,
                $"分配未使用精魂增加召唤物 \"{row.Title}\" (当前 {row.MinionCount}，剩余精魂 {skillsPanel.SpiritAvailable}/{skillsPanel.SpiritMax})"));
        }

        return plan;
    }

    private static readonly (string GemId, string BuffHint, int MinSpirit)[] PersistentSpiritBuffSpecs =
    [
        ("raging_spirits", "raging_spirits", 30),
        ("grim_feast", "grim_feast", 30),
        ("withering_presence", "withering_presence", 30),
        ("arctic_armour", "arctic_armour", 30),
        ("herald_of_ash", "herald_of_ash", 30),
        ("herald_of_ice", "herald_of_ice", 30),
        ("herald_of_thunder", "herald_of_thunder", 30),
        ("wind_dancer", "wind_dancer", 30),
        ("ghost_dance", "ghost_dance", 30),
        ("blasphemy", "blasphemy", 60),
    ];

    public static IReadOnlyList<PlannedSpiritBuffToggle> PlanSpiritBuffActivations(
        BuildProfile profile,
        BuildStage stage,
        Poe2Live.SkillsPanelUiInfo? skillsPanel,
        IReadOnlyList<MemoryBuffSnapshot>? activeBuffs)
    {
        var plan = new List<PlannedSpiritBuffToggle>();
        if (skillsPanel is null || skillsPanel.Rows.Count == 0 || skillsPanel.SpiritAvailable < 30)
            return plan;

        var remainingSpirit = skillsPanel.SpiritAvailable;
        var addedRows = new HashSet<int>();

        foreach (var (gemId, buffHint, minSpirit) in PersistentSpiritBuffSpecs)
        {
            if (remainingSpirit < minSpirit)
                continue;
            var spec = profile.FindGem(gemId);
            var row = skillsPanel.Rows.FirstOrDefault(r =>
                !r.IsMinionRow
                && r.HeaderIconRect is { IsValid: true }
                && !addedRows.Contains(r.RowIndex)
                && SkillAliasCatalog.NameMatchesSpec(r.Title, spec, gemId));
            if (row is null)
                continue;

            var alreadyActive = activeBuffs is { Count: > 0 }
                && activeBuffs.Any(b => b.Name.Contains(buffHint, StringComparison.OrdinalIgnoreCase));
            if (alreadyActive)
                continue;

            addedRows.Add(row.RowIndex);
            remainingSpirit -= minSpirit;
            plan.Add(new PlannedSpiritBuffToggle(
                row.RowIndex,
                row.Title,
                gemId,
                buffHint,
                row.HeaderIconRect!.Value,
                $"右键开启常驻精魂增益 \"{row.Title}\" (剩余精魂 {skillsPanel.SpiritAvailable}/{skillsPanel.SpiritMax})"));
        }

        return plan;
    }
    public static IReadOnlyList<PlannedSkillBarBinding> PlanSkillBarBindings(
        BuildProfile profile,
        BuildStage stage,
        int charLevel,
        Poe2Live.SkillsPanelUiInfo? skillsPanel,
        Poe2Live.SkillBarUiInfo? skillBar)
    {
        var plan = new List<PlannedSkillBarBinding>();
        if (skillBar is null || skillBar.Slots.Count < 4) return plan;

        var slotByKey = new Dictionary<string, Poe2Live.SkillBarSlotInfo>(StringComparer.OrdinalIgnoreCase);
        var boundIconStems = new List<string>();
        var boundKeyboardSkills = 0;
        foreach (var s in skillBar.Slots)
        {
            slotByKey[s.KeyName] = s;
            if (!string.Equals(s.KeyName, "LMB", StringComparison.OrdinalIgnoreCase) && s.IsBound && !string.IsNullOrEmpty(s.IconPath))
            {
                boundIconStems.Add(SkillAliasCatalog.ExtractIconStem(s.IconPath));
                if (!string.Equals(s.KeyName, "RMB", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(s.KeyName, "MMB", StringComparison.OrdinalIgnoreCase))
                {
                    boundKeyboardSkills++;
                }
            }
        }

        bool IsAlreadyBoundOnBar(IReadOnlyList<string> stems)
        {
            for (int i = 0; i < stems.Count; i++)
            {
                for (int j = 0; j < boundIconStems.Count; j++)
                {
                    if (boundIconStems[j].Contains(stems[i], StringComparison.OrdinalIgnoreCase)
                        || stems[i].Contains(boundIconStems[j], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        static bool IsReplaceableUtilityOrUnarmedSlot(string? iconPath) =>
            !string.IsNullOrWhiteSpace(iconPath)
            && (iconPath.Contains("UnarmedDefaultSkill", StringComparison.OrdinalIgnoreCase)
                || iconPath.Contains("Unarmed", StringComparison.OrdinalIgnoreCase)
                || iconPath.Contains("ManaDrain", StringComparison.OrdinalIgnoreCase));

        // Free non-LMB slots in preferred binding order (also allow overwriting bare-hand UnarmedDefaultSkill or zero-DPS ManaDrain!)
        var availableKeys = new Queue<string>();
        foreach (var k in PreferredActiveKeys)
        {
            if (slotByKey.TryGetValue(k, out var slot) && slot.Rect.IsValid
                && (!slot.IsBound || IsReplaceableUtilityOrUnarmedSlot(slot.IconPath)))
            {
                availableKeys.Enqueue(k);
            }
        }
        if (availableKeys.Count == 0) return plan;

        var plannedSkillIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Build candidate list of active/command skills that the character ACTUALLY possesses in SkillsPanel
        var desiredSkills = new List<(string SkillId, string DisplayName, IReadOnlyList<string> Stems, string Reason)>();

        if (skillsPanel is { Rows.Count: > 0 })
        {
            // 1) Stage-prioritized active skills that are owned in SkillsPanel
            foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
            {
                var spec = profile.FindGem(setup.SkillId);
                if (spec is null || spec.Kind != GemKind.Active) continue;
                if (!IsSkillOwnedInPanel(skillsPanel, spec, spec.Id)) continue;
                var stems = SkillAliasCatalog.GetIconStems(spec, spec.Id);
                if (stems.Count > 0 && plannedSkillIds.Add(spec.Id))
                    desiredSkills.Add((spec.Id, string.IsNullOrWhiteSpace(spec.NameZh) ? spec.Name : spec.NameZh, stems, $"构筑核心技能 {spec.Name}"));
            }

            // 2) Command sub-skills on owned persistent minions (e.g. Skeletal Sniper -> Command: Gas Arrow)
            foreach (var row in skillsPanel.Rows)
            {
                if (!string.IsNullOrWhiteSpace(row.CommandSubSkillTitle))
                {
                    var entry = SkillAliasCatalog.FindByLocalizedName(row.CommandSubSkillTitle)
                        ?? SkillAliasCatalog.FindByLocalizedName(row.Title);
                    var id = entry?.SkillId ?? $"cmd_{row.RowIndex}";
                    var stems = entry is { IconStems.Length: > 0 } ? entry.IconStems : Array.Empty<string>();
                    if (plannedSkillIds.Add(id))
                        desiredSkills.Add((id, row.CommandSubSkillTitle, stems, $"召唤物号令技能 {row.CommandSubSkillTitle}"));
                }
            }

            // 3) Any other active (non-passive-minion) skill row in SkillsPanel (e.g. Unearth / weapon spell)
            foreach (var row in skillsPanel.Rows)
            {
                if (row.IsMinionRow) continue;
                var rowTitle = row.Title?.Trim() ?? "";
                if (rowTitle.Length == 0
                    || rowTitle.Equals("正拳", StringComparison.Ordinal)
                    || rowTitle.Equals("普通攻擊", StringComparison.Ordinal)
                    || rowTitle.Equals("普通攻击", StringComparison.Ordinal)
                    || rowTitle.Contains("Unarmed", StringComparison.OrdinalIgnoreCase)
                    || rowTitle.Contains("Default Attack", StringComparison.OrdinalIgnoreCase)
                    || rowTitle.Equals("魔力吸取", StringComparison.Ordinal)
                    || rowTitle.Equals("法力吸取", StringComparison.Ordinal)
                    || rowTitle.Contains("Mana Drain", StringComparison.OrdinalIgnoreCase))
                    continue;
                var entry = SkillAliasCatalog.FindByLocalizedName(rowTitle);
                var id = entry?.SkillId ?? $"row_{row.RowIndex}";
                if (plannedSkillIds.Contains(id)) continue;
                var stems = entry is { IconStems.Length: > 0 } ? entry.IconStems : Array.Empty<string>();
                if (stems.Length > 0 && IsAlreadyBoundOnBar(stems)) continue;
                if (plannedSkillIds.Add(id))
                    desiredSkills.Add((id, rowTitle, stems, $"已装备主动技能 {rowTitle}"));
            }

            // 4) Picker-backed stage fallback: when SkillsPanel scrolled past row 5 (so a newly socketed gem like
            //    Flame Wall sits below the visible 5 rows), still probe the HUD skill-bar picker for unbound stage skills
            //    whenever free active slots (e.g. R/T) remain open. MatchPickerTile safely skips unowned tiles.
            if (availableKeys.Count > desiredSkills.Count)
            {
                foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
                {
                    var spec = profile.FindGem(setup.SkillId);
                    if (spec is null || spec.Kind != GemKind.Active) continue;
                    if (spec.Id.Contains("spear", StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(profile.ClassName, "Witch", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(profile.ClassName, "Sorceress", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (plannedSkillIds.Contains(spec.Id)) continue;
                    var stageStems = SkillAliasCatalog.GetIconStems(spec, spec.Id);
                    if (stageStems.Count == 0 || IsAlreadyBoundOnBar(stageStems)) continue;
                    if (plannedSkillIds.Add(spec.Id))
                        desiredSkills.Add((spec.Id, string.IsNullOrWhiteSpace(spec.NameZh) ? spec.Name : spec.NameZh, stageStems, $"阶段主动技能(技能选择器探测) {spec.Name}"));
                }
            }
        }

        // Emit binding steps only for skills NOT already bound on RMB/Q/W/E/R/T
        foreach (var item in desiredSkills)
        {
            if (availableKeys.Count == 0) break;
            if (item.Stems.Count > 0 && IsAlreadyBoundOnBar(item.Stems)) continue;

            var targetKey = availableKeys.Dequeue();
            var slot = slotByKey[targetKey];
            plan.Add(new PlannedSkillBarBinding(
                TargetKey: targetKey,
                TargetSlotRect: slot.Rect,
                DesiredSkillId: item.SkillId,
                DesiredSkillName: item.DisplayName,
                IconStems: item.Stems,
                FallbackAnyUnboundGemSkill: item.Stems.Count == 0,
                ReasonZh: $"将 {item.DisplayName} 绑定至技能栏 {targetKey} 键 ({item.Reason})"));
        }

        // Fallback: if we had no SkillsPanel rows yet and NO keyboard skill (Q/W/E/R/T) is bound yet,
        // allow one discovery bind pass against skills_list "寶石技能" / "Gem Skills" tiles.
        if (plan.Count == 0 && boundKeyboardSkills == 0 && availableKeys.Count > 0 && (skillsPanel is null || skillsPanel.Rows.Count == 0))
        {
            var k = availableKeys.Dequeue();
            plan.Add(new PlannedSkillBarBinding(
                k, slotByKey[k].Rect, "unbound_gem_skill", "未绑定宝石技能",
                Array.Empty<string>(), FallbackAnyUnboundGemSkill: true,
                $"探测并绑定未上栏宝石技能至 {k}"));
        }

        return plan;
    }

    public static Poe2Live.GemCutCardInfo? MatchGemCutCard(
        IReadOnlyList<Poe2Live.GemCutCardInfo> cards,
        PlannedGemCut target)
    {
        if (cards.Count == 0) return null;
        var normAliases = target.MatchAliases
            .Select(SkillAliasCatalog.Normalize)
            .Where(s => s.Length >= 2)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        // Exact normalized match first
        for (int i = 0; i < cards.Count; i++)
        {
            var cn = SkillAliasCatalog.Normalize(cards[i].Name);
            if (normAliases.Any(a => cn.Equals(a, StringComparison.Ordinal)))
                return cards[i];
        }
        // Substring match second
        for (int i = 0; i < cards.Count; i++)
        {
            var cn = SkillAliasCatalog.Normalize(cards[i].Name);
            if (normAliases.Any(a => cn.Contains(a, StringComparison.Ordinal) || a.Contains(cn, StringComparison.Ordinal)))
                return cards[i];
        }
        return null;
    }

    public static Poe2Live.SkillPickerTileInfo? MatchPickerTile(
        IReadOnlyList<Poe2Live.SkillPickerTileInfo> tiles,
        PlannedSkillBarBinding binding)
    {
        if (tiles.Count == 0) return null;

        // 1) Exact / stem match against IconPath (ignore Actions section like Move / Interact!)
        if (binding.IconStems.Count > 0)
        {
            foreach (var tile in tiles)
            {
                if (IsActionSection(tile.SectionName)) continue;
                var stem = SkillAliasCatalog.ExtractIconStem(tile.IconPath);
                if (string.IsNullOrEmpty(stem)) continue;
                for (int s = 0; s < binding.IconStems.Count; s++)
                {
                    if (stem.Contains(binding.IconStems[s], StringComparison.OrdinalIgnoreCase)
                        || binding.IconStems[s].Contains(stem, StringComparison.OrdinalIgnoreCase))
                        return tile;
                }
            }
        }

        // 2) Fallback: first unbound tile in "寶石技能" / "Gem Skills" section (never binds Default Attack / Move!)
        if (binding.FallbackAnyUnboundGemSkill)
        {
            foreach (var tile in tiles)
            {
                if (tile.IsAlreadyBound) continue;
                if (!IsGemSkillSection(tile.SectionName)) continue;
                var stem = SkillAliasCatalog.ExtractIconStem(tile.IconPath);
                if (stem.Contains("Unarmed", StringComparison.OrdinalIgnoreCase)
                    || stem.Contains("Default", StringComparison.OrdinalIgnoreCase))
                    continue;
                return tile;
            }
        }

        return null;
    }

    public static string ComputeSkillBarSignature(
        Poe2Live.SkillBarUiInfo? skillBar,
        Poe2Live.SkillsPanelUiInfo? skillsPanel = null)
    {
        if (skillBar is null || skillBar.Slots.Count == 0) return "";
        var parts = new List<string>(8);
        string[] scanOrder = ["RMB", "Q", "W", "E", "R", "T"];
        for (int i = 0; i < scanOrder.Length; i++)
        {
            var key = scanOrder[i];
            var slot = skillBar.Slots.FirstOrDefault(s => string.Equals(s.KeyName, key, StringComparison.OrdinalIgnoreCase));
            if (slot is null || !slot.IsBound || string.IsNullOrEmpty(slot.IconPath)) continue;
            var stem = SkillAliasCatalog.ExtractIconStem(slot.IconPath);
            if (!string.IsNullOrEmpty(stem))
                parts.Add($"{key}:{stem}");
        }
        if (skillsPanel is { Rows.Count: > 0 })
        {
            for (int i = 0; i < skillsPanel.Rows.Count; i++)
            {
                var r = skillsPanel.Rows[i];
                if (r.IsMinionRow)
                    parts.Add($"m{r.RowIndex}:{r.MinionCount}");
            }
        }
        return string.Join("|", parts);
    }

    private static bool IsZeroCountMinionCommand(SkillAliasCatalog.SkillAliasEntry? alias, Poe2Live.SkillsPanelUiInfo? skillsPanel)
    {
        if (alias is null || !alias.IsCommandSkill || skillsPanel is not { Rows.Count: > 0 })
            return false;
        for (int i = 0; i < skillsPanel.Rows.Count; i++)
        {
            var row = skillsPanel.Rows[i];
            if (!row.IsMinionRow)
                continue;
            if (SkillAliasCatalog.NameMatchesSpec(row.Title, null, alias.SkillId)
                || (!string.IsNullOrEmpty(row.CommandSubSkillTitle)
                    && SkillAliasCatalog.NameMatchesSpec(row.CommandSubSkillTitle, null, alias.SkillId)))
            {
                return row.MinionCount <= 0;
            }
        }
        return false;
    }

    public static List<CombatSkillRule> BuildLiveSyncedCombatRotation(
        BuildProfile? profile,
        BuildStage? stage,
        int charLevel,
        Poe2Live.SkillBarUiInfo? skillBar,
        Poe2Live.SkillsPanelUiInfo? skillsPanel = null)
    {
        _ = stage;
        _ = charLevel;
        var rules = new List<CombatSkillRule>();
        if (skillBar is null || skillBar.Slots.Count == 0) return rules;

        var isRanged = profile is null || AutoProgressionPlanner.IsRangedProfile(profile);
        var defaultRange = isRanged ? 44f : 24f;
        var hasClear = false;

        // Evaluate non-LMB/MMB active slots in deterministic priority: RMB + Q/W/E/R/T
        // Never include UnarmedDefaultSkill / bare-hand melee strike in a ranged/spell/minion rotation when
        // real spells or minion commands are bound (otherwise melee fallback walks into Boss face!).
        var hasRealNonUnarmedSkill = skillBar.Slots.Any(s =>
            s.IsBound
            && !string.Equals(s.KeyName, "LMB", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(s.KeyName, "MMB", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(s.IconPath)
            && !s.IconPath.Contains("MoveOnly", StringComparison.OrdinalIgnoreCase)
            && !s.IconPath.Contains("Portal", StringComparison.OrdinalIgnoreCase)
            && !s.IconPath.Contains("Unarmed", StringComparison.OrdinalIgnoreCase)
            && !s.IconPath.Contains("DefaultSkill", StringComparison.OrdinalIgnoreCase)
            && !s.IconPath.Contains("ManaDrain", StringComparison.OrdinalIgnoreCase));

        string[] scanOrder = ["RMB", "Q", "W", "E", "R", "T"];
        var hasFlameWallOnBar = false;
        var hasSniperCommandOnBar = false;
        foreach (var k in scanOrder)
        {
            var sl = skillBar.Slots.FirstOrDefault(s => string.Equals(s.KeyName, k, StringComparison.OrdinalIgnoreCase));
            if (sl is null || !sl.IsBound || string.IsNullOrEmpty(sl.IconPath)) continue;
            var al = SkillAliasCatalog.FindByIconPath(sl.IconPath);
            if (string.Equals(al?.SkillId, "flame_wall", StringComparison.OrdinalIgnoreCase))
                hasFlameWallOnBar = true;
            else if (string.Equals(al?.SkillId, "skeletal_sniper", StringComparison.OrdinalIgnoreCase)
                && !IsZeroCountMinionCommand(al, skillsPanel))
                hasSniperCommandOnBar = true;
        }
        var hasFlameGasSynergy = hasFlameWallOnBar && hasSniperCommandOnBar;

        foreach (var key in scanOrder)
        {
            var slot = skillBar.Slots.FirstOrDefault(s => string.Equals(s.KeyName, key, StringComparison.OrdinalIgnoreCase));
            if (slot is null || !slot.IsBound || string.IsNullOrEmpty(slot.IconPath)) continue;

            var stem = SkillAliasCatalog.ExtractIconStem(slot.IconPath);
            if (string.IsNullOrEmpty(stem)
                || stem.Contains("MoveOnly", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Portal", StringComparison.OrdinalIgnoreCase))
                continue;
            if (hasRealNonUnarmedSkill && stem.Contains("ManaDrain", StringComparison.OrdinalIgnoreCase))
                continue;
            if (isRanged && hasRealNonUnarmedSkill
                && (stem.Contains("Unarmed", StringComparison.OrdinalIgnoreCase)
                    || stem.Contains("DefaultSkill", StringComparison.OrdinalIgnoreCase)))
                continue;

            var alias = SkillAliasCatalog.FindByIconPath(slot.IconPath);
            if (IsZeroCountMinionCommand(alias, skillsPanel))
                continue;
            var gemSpec = alias is not null ? profile?.FindGem(alias.SkillId) : null;
            var displayName = gemSpec?.Name ?? alias?.CanonicalName ?? stem;
            var role = alias?.Role ?? (key == "RMB" ? "clear" : "combo");
            if (role == "clear") hasClear = true;

            var isCommand = alias?.IsCommandSkill == true;
            var isSniperCommand = string.Equals(alias?.SkillId, "skeletal_sniper", StringComparison.OrdinalIgnoreCase);
            var isArsonistCommand = string.Equals(alias?.SkillId, "skeletal_arsonist", StringComparison.OrdinalIgnoreCase);
            // Live-verified on G2_4_3 Azarian (inc_20261229_064248): Command: Explosive Demise (W) detonates
            // our own skeletons and resets PoE2's global 7.5s minion revival timer across ALL reviving skeletons!
            // Skip auto-casting Arsonist self-detonation in rotation so Arsonists & Warriors stay alive continuously.
            if (isArsonistCommand)
                continue;
            var isUnearth = string.Equals(alias?.SkillId, "unearth", StringComparison.OrdinalIgnoreCase);
            var isFlameWall = string.Equals(alias?.SkillId, "flame_wall", StringComparison.OrdinalIgnoreCase);
            var isFrostBomb = string.Equals(alias?.SkillId, "frost_bomb", StringComparison.OrdinalIgnoreCase);
            var isEssenceDrain = string.Equals(alias?.SkillId, "essence_drain", StringComparison.OrdinalIgnoreCase);
            var isContagion = string.Equals(alias?.SkillId, "contagion", StringComparison.OrdinalIgnoreCase);
            var isCurse = gemSpec?.Tags.Any(t => t.Equals("Curse", StringComparison.OrdinalIgnoreCase)) == true;
            var isOffering = gemSpec?.Tags.Any(t => t.Equals("Offering", StringComparison.OrdinalIgnoreCase)) == true
                || string.Equals(alias?.SkillId, "soul_offering", StringComparison.OrdinalIgnoreCase)
                || string.Equals(alias?.SkillId, "pain_offering", StringComparison.OrdinalIgnoreCase);
            var isDefaultBasic = stem.Contains("Unarmed", StringComparison.OrdinalIgnoreCase)
                || stem.Contains("Default", StringComparison.OrdinalIgnoreCase);
            var wireFlameGasSetup = hasFlameGasSynergy && isFlameWall;
            var wireFlameGasTrigger = hasFlameGasSynergy && isSniperCommand;

            rules.Add(new CombatSkillRule
            {
                Name = displayName,
                Key = key,
                Role = isDefaultBasic ? "clear" : role,
                CooldownMs = isFlameWall ? 750
                    : isFrostBomb ? 3800
                    : isCommand ? 2200
                    : isOffering ? 5500
                    : isEssenceDrain ? 3000
                    : isContagion ? 4200
                    : isCurse ? 5000
                    : isUnearth ? 2200
                    : role switch
                    {
                        "buff" => 6000,
                        "burst" => 3600,
                        "combo" => 1800,
                        _ => 0,
                    },
                MinManaPct = role == "clear" ? 0f : (isUnearth ? 12f : 8f),
                MinTargets = 1,
                // Keep Flame Wall at 85f usable range so Raging Spirits spawn & fly across the arena even when Boss leaps!
                MaxRange = isFlameWall ? MathF.Max(defaultRange, 85f)
                    : isCommand ? MathF.Max(defaultRange, 54f)
                    : (isEssenceDrain || isContagion || isFrostBomb) ? MathF.Max(defaultRange, 56f)
                    : defaultRange,
                HoldMs = 80,
                Priority = isOffering ? 94
                    : isFlameWall ? 92
                    : isCommand ? 90
                    : isFrostBomb ? 89
                    : isEssenceDrain ? 88
                    : isContagion ? 86
                    : isCurse ? 84
                    : isUnearth ? 68
                    : role switch
                    {
                        "burst" => 80,
                        "combo" => 72,
                        "clear" => 55,
                        _ => 60,
                    },
                BossOrRareOnly = false,
                AimMode = isCommand || isCurse || isFlameWall || isContagion || isFrostBomb ? SkillAimMode.GroundAoE : SkillAimMode.BallisticLead,
                SynergyGroup = wireFlameGasSetup || wireFlameGasTrigger ? "witch_flame_gas" : "",
                SynergyRole = wireFlameGasSetup ? "Setup" : (wireFlameGasTrigger ? "Trigger" : "None"),
                SynergyMinSetups = wireFlameGasSetup || wireFlameGasTrigger ? 1 : 0,
                SynergyMaxSetups = wireFlameGasSetup || wireFlameGasTrigger ? 1 : 0,
                SynergyExpiryMs = wireFlameGasSetup || wireFlameGasTrigger ? 4500 : 6000,
                RequiresCorpse = isUnearth,
                RequiresMinionSacrifice = isOffering,
                MinAliveMinions = isOffering ? 1 : 0,
                SkillCategory = isOffering ? "Offering" : isCurse ? "Curse" : "",
            });
        }

        // Ensure at least one 0-cooldown clear fallback skill exists so combat never stalls
        if (rules.Count > 0 && !hasClear)
            rules[0].Role = "clear";

        return rules;
    }

    private static bool HasSupportAttributeCapacity(Poe2Live.SkillsPanelUiInfo? panel, int reqStr, int reqDex, int reqInt)
    {
        if (panel is null) return true;
        if (reqStr > 0 && panel.SupportCapStrMax > 0 && panel.SupportCapStrUsed >= panel.SupportCapStrMax) return false;
        if (reqDex > 0 && panel.SupportCapDexMax > 0 && panel.SupportCapDexUsed >= panel.SupportCapDexMax) return false;
        if (reqInt > 0 && panel.SupportCapIntMax > 0 && panel.SupportCapIntUsed >= panel.SupportCapIntMax) return false;
        return true;
    }

    private static (AttributeKind? Attr, bool HasCapacity) CheckAndIdentifySupportAttr(
        ParsedPoe2Item parsed,
        BuildProfile profile,
        int strRem,
        int dexRem,
        int intRem)
    {
        int rStr = parsed.GemRequiredStr, rDex = parsed.GemRequiredDex, rInt = parsed.GemRequiredInt;
        if (rStr == 0 && rDex == 0 && rInt == 0)
        {
            var entry = SkillAliasCatalog.FindByLocalizedName(parsed.Name);
            var spec = entry is not null ? profile.FindGem(entry.SkillId) : null;
            if (spec is not null)
            {
                rStr = spec.BaseRequirements.Strength;
                rDex = spec.BaseRequirements.Dexterity;
                rInt = spec.BaseRequirements.Intelligence;
            }
        }

        if (rStr >= rDex && rStr >= rInt && rStr > 0)
            return (AttributeKind.Strength, strRem > 0);
        if (rDex >= rStr && rDex >= rInt && rDex > 0)
            return (AttributeKind.Dexterity, dexRem > 0);
        if (rInt > 0)
            return (AttributeKind.Intelligence, intRem > 0);
        return (null, true);
    }

    private static bool IsMinionTaggedSupport(ParsedPoe2Item parsed)
    {
        var txt = $"{parsed.Name} {parsed.RawText}";
        return txt.Contains("Minion", StringComparison.OrdinalIgnoreCase)
            || txt.Contains("召喚物", StringComparison.Ordinal)
            || txt.Contains("召唤物", StringComparison.Ordinal)
            || txt.Contains("肉盾", StringComparison.Ordinal)
            || txt.Contains("狂噬", StringComparison.Ordinal);
    }

    private static bool IsActionSection(string sectionName) =>
        sectionName.Contains("行動", StringComparison.Ordinal)
        || sectionName.Contains("行动", StringComparison.Ordinal)
        || sectionName.Contains("Action", StringComparison.OrdinalIgnoreCase);

    private static bool IsGemSkillSection(string sectionName) =>
        sectionName.Contains("寶石", StringComparison.Ordinal)
        || sectionName.Contains("宝石", StringComparison.Ordinal)
        || sectionName.Contains("Gem", StringComparison.OrdinalIgnoreCase);
}
