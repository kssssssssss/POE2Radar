using System.Text;

namespace POE2Radar.Core.Agent;

public static class Act1MissionCatalog
{
    public const string FormalScriptVersion = "2.0.0";

    public static readonly IReadOnlyList<MissionStepSpec> DefaultSteps =
    [
        new("G1_1", "KillBoss", TargetPattern: "Miller|BloatedMiller|浮肿米勒|浮腫米勒", LandmarkPattern: "Miller|Boss|Arena", Milestone: "a1_miller", OneWay: true),
        new("G1_1", "EnterZone", TargetPattern: "Clearfell|Encampment|Town|G1_town|皆伐营地|皆伐營地"),
        new("G1_town", "TalkTo", TargetPattern: "Una|乌娜|烏娜", Milestone: "a1_talk_una", DialogOption: "Secrets in the Dark|黑暗中的秘密"),
        new("G1_town", "TalkTo", TargetPattern: "Renly|伦利|倫利", Milestone: "a1_talk_renly"),
        new("G1_town", "TalkTo", TargetPattern: "Renly|伦利|倫利", RequireCsv: "a1_rust_king", Milestone: "a1_renly_spikes"),
        new("G1_town", "TalkTo", TargetPattern: "HoodedMentorAfterIronCount|HoodedMentor|HoodedOne|The Hooded One|兜帽人|黑衣幽魂", RequireCsv: "a1_geonor", Milestone: "a1_travel_act2", DialogOption: "追尋巨獸的蹤跡|追寻巨兽的踪迹|前往東邊|前往东方|繼續|继续|Travel East|Follow the Trail of the Beast|Continue"),
        new("G1_town", "EnterZone", TargetPattern: "Clearfell|G1_2|皆伐荒野|皆伐", SkipIfCsv: "a1_geonor"),
        new("G1_2", "KillBoss", TargetPattern: "Beira|UrchinHagBoss|HagWitch|贝伊拉|貝伊拉|腐烂贝拉", LandmarkPattern: "Beira|HagWitch|Cold Res", Milestone: "a1_beira"),
        new("G1_2", "EnterZone", TargetPattern: "Grelwood|OldForest|G1_4|葛瑞尔林|葛瑞爾林"),
        new("G1_4", "TalkTo", TargetPattern: "HoodedMentorOldForestInTree|HoodedMentor|UnaTreeSummon|黑衣幽魂|烏娜", LandmarkPattern: "Corpse Tree", Milestone: "a1_corpse_tree"),
        new("G1_4", "EnterZone", TargetPattern: "RedVale|Red Vale|G1_5|赤谷", LandmarkPattern: "The Red Vale|Red Vale|赤谷", SkipIfCsv: "a1_rust_king"),
        new("G1_4", "SellInTown", RequireCsv: "a1_rust_king", SkipIfCsv: "a1_renly_spikes", ReturnToField: false),
        new("G1_4", "Interact", TargetPattern: "TreeOfSoulsNailStake|NailStake", LandmarkPattern: "Corpse Tree", RequireCsv: "a1_renly_spikes", Milestone: "a1_hooded_freed", InteractAll: true),
        new("G1_4", "TalkTo", TargetPattern: "HoodedMentorOldForestInTree|HoodedMentor|UnaTreeSummon|Una|黑衣幽魂|兜帽人|烏娜", LandmarkPattern: "Corpse Tree", RequireCsv: "a1_hooded_freed", Milestone: "a1_grelwood_hooded_talk"),
        new("G1_4", "EnterZone", TargetPattern: "GrimTangle|Grim Tangle|G1_6|纏縛陰林|纏繞幽暗|缠绕幽暗|陰鬱纏繞", LandmarkPattern: "The Grim Tangle|Grim Tangle|纏縛陰林|纏繞幽暗", RequireCsv: "a1_hooded_freed"),
        new("G1_5", "KillBoss", TargetPattern: "RustKing|Rust King|锈蚀之王|鏽蝕之王", LandmarkPattern: "Obelisk|Altar|Rust|Rustking", Milestone: "a1_rust_king"),
        new("G1_5", "SellInTown", RequireCsv: "a1_rust_king", SkipIfCsv: "a1_renly_spikes", ReturnToField: false),
        new("G1_5", "EnterZone", TargetPattern: "Grelwood|OldForest|G1_4|葛瑞尔林|葛瑞爾林", LandmarkPattern: "The Grelwood|Grelwood|葛瑞爾林"),
        new("G1_6", "EnterZone", TargetPattern: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园|不朽帝國之墓", LandmarkPattern: "Cemetery of the Eternals|Cemetery|永恆墓園|不朽帝國之墓"),
        new("G1_7", "EnterZone", TargetPattern: "Mausoleum|G1_8|執政官陵墓|执政官陵墓|政務官陵墓|陵墓", LandmarkPattern: "Mausoleum of the Praetor|Mausoleum", SkipIfCsv: "a1_draven"),
        new("G1_7", "EnterZone", TargetPattern: "Tomb|G1_9|妃子之墓|配偶的墓室", LandmarkPattern: "Tomb of the Consort|Tomb", SkipIfCsv: "a1_asinia"),
        new("G1_7", "Interact", TargetPattern: "Memorial|Gate|Lachlann|BitterGuy|紀念門|纪念门|大門|大门", LandmarkPattern: "Arena / Hunting Grounds|GraveyardArena|Arena", RequireCsv: "a1_draven,a1_asinia", Milestone: "a1_memorial_gate"),
        new("G1_7", "KillBoss", TargetPattern: "Lachlann|BitterGuy|拉克蘭|拉克兰", LandmarkPattern: "Arena / Hunting Grounds|GraveyardArena|Arena", RequireCsv: "a1_draven,a1_asinia", Milestone: "a1_lachlann"),
        new("G1_7", "EnterZone", TargetPattern: "HuntingGrounds|Hunting Grounds|G1_11|獵場|狩獵場|狩猎场", LandmarkPattern: "Arena / Hunting Grounds|Hunting Grounds", RequireCsv: "a1_lachlann"),
        new("G1_8", "KillBoss", TargetPattern: "Draven|Praetor|HusbandMonster|德雷文|執政官|执政官|政務官", LandmarkPattern: "MausoleumBoss|Arena|Draven", Milestone: "a1_draven"),
        new("G1_8", "Interact", TargetPattern: "Memorial|Key|Tomb|Quest|紀念|纪念|鑰匙|钥匙", Milestone: "a1_draven_key", Optional: true),
        new("G1_8", "EnterZone", TargetPattern: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园|不朽帝國之墓", LandmarkPattern: "Cemetery of the Eternals|Cemetery"),
        new("G1_9", "KillBoss", TargetPattern: "Asinia|Consort|WifeMonster|阿西尼亞|阿西尼亚", LandmarkPattern: "Asinia|TombBoss|Arena", Milestone: "a1_asinia"),
        new("G1_9", "Interact", TargetPattern: "Memorial|Key|Consort|Quest|紀念|纪念|鑰匙|钥匙", Milestone: "a1_asinia_key", Optional: true),
        new("G1_9", "EnterZone", TargetPattern: "Cemetery|Graveyard|G1_7|永恆墓園|永恒墓园|不朽帝國之墓", LandmarkPattern: "Cemetery of the Eternals|Cemetery|Entrance"),
        new("G1_10", "KillBoss", TargetPattern: "Lachlann|BitterGuy|拉克蘭|拉克兰", Milestone: "a1_lachlann"),
        new("G1_10", "EnterZone", TargetPattern: "HuntingGrounds|Hunting Grounds|G1_11|Cemetery|G1_7|獵場|狩獵場|狩猎场"),
        new("G1_11", "EnterZone", TargetPattern: "OghamFarmlands|Farmlands|Bramble|G1_13|奧格姆農田|奥格姆农田|奧格姆農地", LandmarkPattern: "Ogham Farmlands|Farmlands"),
        new("G1_12", "Interact", TargetPattern: "CanopyRitualAltar|CanopyBossRitualAltar", LandmarkPattern: "The King in the Mists|CanopyArena|Ritual", Milestone: "a1_freythorn_rituals", Optional: true, InteractAll: true),
        new("G1_12", "KillBoss", TargetPattern: "KingInTheMists|King in the Mists|VoodooKing|MistKing|迷霧之王|迷雾之王", LandmarkPattern: "The King in the Mists|CanopyArena", Milestone: "a1_king_in_mists", Optional: true),
        new("G1_12", "EnterZone", TargetPattern: "HuntingGrounds|Hunting Grounds|G1_11|獵場|狩獵場|狩猎场", LandmarkPattern: "Hunting Grounds"),
        new("G1_13_1|G1_13", "EnterZone", TargetPattern: "OghamVillage|Ogham Village|RoadVillage|G1_13_2|奧格姆村|奥格姆村", LandmarkPattern: "Ogham Village"),
        new("G1_13_2", "KillBoss", TargetPattern: "Executioner|劊子手|刽子手", LandmarkPattern: "Executioner's Block|VillageArena", Milestone: "a1_executioner"),
        new("G1_13_2", "Interact", TargetPattern: "TortureDevice|ExecutionerFemaleNPC|Leitis|Cage|蕾提絲|蕾提丝|囚犯", LandmarkPattern: "Executioner's Block", Milestone: "a1_leitis_freed", Optional: true),
        new("G1_13_2", "EnterZone", TargetPattern: "ManorRamparts|Ramparts|G1_14|宅第壁壘|莊園城牆|庄园城墙", LandmarkPattern: "The Manor Ramparts|Ramparts|Executioner's Block"),
        new("G1_14", "EnterZone", TargetPattern: "OghamManor|Oghams Manor|Manor|GrandEntrance|G1_15|奧格姆莊園|奥格姆庄园|奧格姆宅第", LandmarkPattern: "Oghams Manor|Ogham Manor"),
        new("G1_15", "KillBoss", TargetPattern: "Geonor|IronCount|PutridWolf|BaronBossHumanForm|BaronBossCorruptedWolfForm|WolfBoss|CountGeonor|ManorBoss|傑諾爾|杰诺尔|鐵伯爵|铁伯爵|吉奧諾|吉奥诺", LandmarkPattern: "Throne of the Wolf|ArenaTop", Milestone: "a1_geonor"),
        new("G1_15", "LootNearby", RequireCsv: "a1_geonor", SkipIfCsv: "a1_travel_act2", Milestone: "a1_geonor_loot", Optional: true, Radius: 95),
        new("G1_15", "EnterZone", TargetPattern: "MultiplexPortal|Portal|Clearfell|G1_town|皆伐營地|皆伐营地", RequireCsv: "a1_geonor", SkipIfCsv: "a1_travel_act2"),
        new("G1_15", "SellInTown", RequireCsv: "a1_geonor", SkipIfCsv: "a1_travel_act2", ReturnToField: false),
    ];

    public static string RenderDeclarativeScript()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine($"// 第一章正式版声明式主线脚本 v{FormalScriptVersion}（由 Act1MissionCatalog.DefaultSteps 单一源生成）");
        sb.AppendLine("const ACT1_MISSION = [");

        var emittedTownPassives = false;
        for (int i = 0; i < DefaultSteps.Count; i++)
        {
            var s = DefaultSteps[i];
            if (!emittedTownPassives && string.Equals(s.ZonePattern, "G1_town", StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine("  { zone: \"G1_town\", action: \"Passives\" },");
                emittedTownPassives = true;
            }
            sb.Append("  { zone: \"").Append(EscapeJs(s.ZonePattern)).Append("\", action: \"").Append(EscapeJs(s.Action)).Append('"');
            if (!string.IsNullOrEmpty(s.TargetPattern))
                sb.Append(", target: \"").Append(EscapeJs(s.TargetPattern)).Append('"');
            if (!string.IsNullOrEmpty(s.LandmarkPattern))
                sb.Append(", landmark: \"").Append(EscapeJs(s.LandmarkPattern)).Append('"');
            if (!string.IsNullOrEmpty(s.RequireCsv))
                sb.Append(", require: \"").Append(EscapeJs(s.RequireCsv)).Append('"');
            if (!string.IsNullOrEmpty(s.SkipIfCsv))
                sb.Append(", skipIf: \"").Append(EscapeJs(s.SkipIfCsv)).Append('"');
            if (!string.IsNullOrEmpty(s.Milestone))
                sb.Append(", milestone: \"").Append(EscapeJs(s.Milestone)).Append('"');
            if (!string.IsNullOrEmpty(s.DialogOption))
                sb.Append(", option: \"").Append(EscapeJs(s.DialogOption)).Append('"');
            if (s.Optional)
                sb.Append(", optional: true");
            if (s.InteractAll)
                sb.Append(", interactAll: true");
            if (s.OneWay)
                sb.Append(", oneWay: true");
            if (s.ReturnToField.HasValue)
                sb.Append(", returnToField: ").Append(s.ReturnToField.Value ? "true" : "false");
            if (s.Radius.HasValue)
                sb.Append(", radius: ").Append(s.Radius.Value);
            sb.AppendLine(" },");
        }

        sb.AppendLine("];");
        sb.AppendLine("EnsureLoggedIn(150000);");
        sb.AppendLine("RunMission(ACT1_MISSION, { autoPassivesInTown: true });");
        return sb.ToString();
    }

    private static string EscapeJs(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
