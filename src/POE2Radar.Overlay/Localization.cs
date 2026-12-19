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
        if (!zh) return note;
        return note switch
        {
            "armed"    => "就绪",
            "paused"   => "暂停",
            "OFF (F8)" => "关闭(F8)",
            _          => note,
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
