using POE2Radar.Core.Game;

namespace POE2Radar.Core.Agent;

public sealed record WaypointTeleportPlan(
    bool ShouldTeleport,
    string TargetObjectiveZone,
    string TargetMilestone,
    string DestinationAreaCode,
    string DestinationAreaName,
    int CurrentHops,
    int DestinationHops)
{
    public static readonly WaypointTeleportPlan None = new(false, "", "", "", "", -1, -1);
}

public static class CampaignProgressReconciler
{
    private static readonly string[] A2OutskirtsDone =
        ["a2_outskirts_zarka", "a2_rathbreaker", "a2_outskirts_zarka_turnin"];
    private static readonly string[] A2TownIntroDone =
        [.. A2OutskirtsDone, "a2_town_hooded_intro", "a2_town_asala_walk", "a2_town_asala_intro"];
    private static readonly string[] A2MawdunDone =
        [.. A2TownIntroDone, "a2_rudja", "a2_risu_cage", "a2_risu_freed"];
    private static readonly string[] A2G23aDone =
        [.. A2MawdunDone, "a2_town_risu_intro", "a2_g2_3a_done"];
    private static readonly string[] A2HalaniIntroDone =
        [.. A2G23aDone, "a2_halani_intro"];
    private static readonly string[] A2AllRelicsDone =
        [.. A2HalaniIntroDone, "a2_azarian", "a2_bone_pits_boss", "a2_titan_seals", "a2_zalmarath"];
    private static readonly string[] A2HornBlownDone =
        [.. A2AllRelicsDone, "a2_horn_blown"];
    private static readonly string[] A2TorGulDone =
        [.. A2HornBlownDone, "a2_tor_gul"];
    private static readonly string[] A2JamanraDone =
        [.. A2TorGulDone, "a2_jamanra"];
    private static readonly string[] A2HoodedRevealDone =
        [.. A2JamanraDone, "a2_hooded_reveal"];
    private static readonly string[] A2Act3ArrivedDone =
        [.. A2HoodedRevealDone, "a2_travel_act3"];

    private static readonly (string TitlePattern, string[] Milestones)[] CompletedQuestMilestones =
    [
        ("抵達皆伐|抵达皆伐|Reaching Clearfell",
            ["a1_miller", "a1_talk_una", "a1_talk_renly"]),
        ("黑暗中的秘密|Secrets in the Dark",
            ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk"]),
        ("神祕的影魅|神秘的影魅|The Mysterious Shade",
            ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk"]),
        ("石頭上的悲傷|石头上的悲伤|Sorrow Among Stones",
            ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("不祥祭壇|不祥祭坛|Ominous Altars",
            ["a1_freythorn_rituals", "a1_king_in_mists"]),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption",
            ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann", "a1_executioner", "a1_geonor", "a1_geonor_turnin"]),
        ("瘋狂之狼|疯狂之狼|奧格姆的狂狼|奥格姆的狂狼|The Mad Wolf of Ogham",
            ["a1_executioner", "a1_geonor", "a1_geonor_turnin"]),
        ("獲得通行許可|获得通行许可|Earning Passage",
            A2OutskirtsDone),
        ("七大水域之都|七水之城|City of Seven Waters",
            [.. A2HalaniIntroDone, "a2_azarian"]),
        ("象牙盜匪|象牙盗匪|The Theft of Ivory",
            [.. A2HalaniIntroDone, "a2_bone_pits_boss"]),
        ("石皇冠|A Crown of Stone",
            [.. A2HalaniIntroDone, "a2_titan_seals", "a2_zalmarath"]),
        ("瓦斯提里戰角|瓦斯提里战角|The Horn of the Vastiri|吹響瓦斯提里戰角|吹响瓦斯提里战角|吹響戰角|吹响战角|Sound the Horn|戴斯哈|戴沙爾|戴沙尔|Deshar unlocked",
            A2HornBlownDone),
        ("戴斯哈尖塔|戴沙爾尖塔|戴沙尔尖塔|Spires of Deshar|褻瀆者托古爾|亵渎者托古尔|托古爾|托古尔|Tor Gul",
            A2TorGulDone),
        ("擊敗憎惡·賈曼拉|擊敗憎惡．賈曼拉|击败憎恶·贾曼拉|憎惡·賈曼拉|憎惡．賈曼拉|憎惡賈曼拉|憎恶·贾曼拉|憎恶贾曼拉|Abomination Jamanra defeated|Abomination Jamanra|Jamanra, the Abomination",
            A2JamanraDone),
        ("與阿薩拉.*風沙沼澤|与阿萨拉.*风沙沼泽|前往風沙沼澤|前往风沙沼泽|Speak with Asala.*Sandswept Marsh|Travel to the Sandswept Marsh",
            A2HoodedRevealDone),
    ];

    private static readonly (string UiQuestPattern, string[] Milestones)[] ActiveUiQuestMilestones =
    [
        ("返回皆伐營地並和黑衣幽魂交談|返回皆伐营地并与黑衣幽魂交谈|Return to Clearfell Encampment.*Hooded|Speak with The Hooded One",
            ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann", "a1_executioner", "a1_geonor"]),
        ("找出鬣狗劫匪並消滅他們|找出鬣狗劫匪并消灭他们|擊敗撕裂者|击败撕裂者|Defeat Rathbreaker",
            ["a2_outskirts_zarka"]),
        ("和札卡交談|和札卡交谈|Speak with Zarka|Talk to Zarka|進入阿杜拉車隊|進入阿杜拉商隊|Enter the Ardura Caravan",
            ["a2_outskirts_zarka", "a2_rathbreaker"]),
        ("和阿杜拉的絲克瑪交談|向阿薩拉詢問關於巨獸的消息|和阿杜拉車隊一同前往報告中的腐化之地",
            A2OutskirtsDone),
        ("前往 莫頓挖石場|前往 莫顿挖石场|Go to Mawdun Quarry|探索莫頓挖石場|探索莫顿采石场",
            A2TownIntroDone),
        ("使用沙漠地圖以前往哈拉妮關口所在之處|返回車隊的領路車處|和阿薩拉談談關於芮蘇的情報|返回車隊，和芮蘇討論封閉的古老關口",
            A2MawdunDone),
        ("想辦法和阿薩拉一起開啟古老關口|一路殺向第二道關口並開啟它|幫助阿薩拉擊殺法里登的腐化首領|沿著叛徒之路向上，抵達古老關口頂端",
            A2G23aDone),
        ("返回阿杜拉車隊，並和札卡交談|返回車隊，和札卡交談|追尋傳奇人物奧爾巴拉的腳步，重鑄瓦斯提里的戰角|使用沙漠地圖以前往凱斯城所在之處|前往乳齒象惡地|使用沙漠地圖以前往泰坦之谷所在之處|尋找前往失落的凱斯城的路|在沙堆中尋找失落的凱斯城的入口|前往 凱斯城|尋找掩埋神殿|找出埋在黃沙之下的凱斯城入口|尋找凱斯聖域|在凱斯城中心尋找聖域|擊敗遺忘之子．阿薩里恩|前往 掩埋神殿|在乳齒象惡地尋找骨坑入口|尋找骨坑的入口|在骨坑尋找乳齒象象牙|擊敗遠古之蹄．埃克巴勃和死亡領主．伊克塔|前往泰坦之谷|在泰坦之谷底下找出進入泰坦石窟的通道|置入聖物|尋找並啟動更多遠古封印",
            A2HalaniIntroDone),
        ("進入坍塌入口處的泰坦石窟|尋找烈焰儀式的祭壇|在泰坦石窟尋找烈焰儀式的祭壇|擊敗巨像．札爾瑪拉斯",
            [.. A2HalaniIntroDone, "a2_titan_seals"]),
        ("吹響瓦斯提里戰角|吹响瓦斯提里战角|吹響戰角|吹响战角|Sound the Horn",
            A2AllRelicsDone),
        ("Deshar unlocked|已吹響.*戰角|已吹响.*战角|Horn Sounded|前往.*戴斯哈|前往.*戴沙爾|前往.*戴沙尔|Travel to Deshar|Go to Deshar|Explore Deshar|戴斯哈|戴沙爾|戴沙尔|Deshar|悼念之路|哀悼之路|Path of Mourning|戴斯哈尖塔|戴沙爾尖塔|戴沙尔尖塔|Spires of Deshar|褻瀆者托古爾|亵渎者托古尔|托古爾|托古尔|Tor Gul",
            A2HornBlownDone),
        ("無畏隊|無畏號|无畏号|The Dreadnought|Dreadnought|擊敗憎惡·賈曼拉|擊敗憎惡．賈曼拉|击败憎恶·贾曼拉|擊敗憎惡賈曼拉|Defeat Jamanra|Jamanra, the Abomination",
            A2TorGulDone),
        ("Abomination Jamanra defeated|已擊敗憎惡.*賈曼拉|已击败憎恶.*贾曼拉|Hooded One in the Shrine|神龕.*黑衣幽魂|神龛.*黑衣幽魂|回到阿杜拉車隊.*黑衣幽魂|回到阿杜拉车队.*黑衣幽魂|返回阿杜拉車隊.*黑衣幽魂|返回阿杜拉车队.*黑衣幽魂|Return to the Ardura Caravan.*Hooded One",
            A2JamanraDone),
        ("Speak with Asala.*Sandswept Marsh|Talk to Asala.*Sandswept Marsh|Travel to the Sandswept Marsh|與阿薩拉.*風沙沼澤|与阿萨拉.*风沙沼泽|和阿薩拉.*風沙沼澤|和阿萨拉.*风沙沼泽|前往風沙沼澤|前往风沙沼泽|前往 沙風沼澤|前往沙風沼澤",
            A2HoodedRevealDone),
    ];

    private static readonly (string TitlePattern, string StatusPattern, string[] Milestones)[] ActiveQuestStatusMilestones =
    [
        ("不祥祭壇|不祥祭坛|Ominous Altars", "費恩|费恩|Finn|獎勵|奖励|Reward",
            ["a1_freythorn_rituals", "a1_king_in_mists"]),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption", "村莊|村庄|奧格姆|奥格姆|Ogham|Village|Manor|莊園|庄园",
            ["a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption", "釋放囚犯|释放囚犯|Free the Prisoner|宅第壁壘|莊園城牆|庄园城墙|Manor Ramparts|奧格姆宅第|奧格姆莊園|奥格姆庄园|Ogham Manor|傑諾爾|杰诺尔|吉恩諾|Geonor",
            ["a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann", "a1_executioner"]),
        ("尋找熔爐|寻找熔炉|Finding the Forge", "奧格姆村|奥格姆村|Ogham Village",
            ["a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("獲得通行許可|获得通行许可|Earning Passage", "擊敗撕裂者|击败撕裂者|Rathbreaker",
            ["a2_outskirts_zarka"]),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption|巨獸的蹤跡|巨兽的踪迹|追尋巨獸的蹤跡|追寻巨兽的踪迹|瓦斯提里戰角|瓦斯提里战角|The Horn of the Vastiri",
            "吹響瓦斯提里戰角|吹响瓦斯提里战角|吹響戰角|吹响战角|Sound the Horn",
            A2AllRelicsDone),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption|巨獸的蹤跡|巨兽的踪迹|追尋巨獸的蹤跡|追寻巨兽的踪迹|瓦斯提里戰角|瓦斯提里战角|The Horn of the Vastiri",
            "Deshar unlocked|已吹響.*戰角|已吹响.*战角|戴斯哈|戴沙爾|戴沙尔|Deshar|悼念之路|Path of Mourning|戴斯哈尖塔|Spires of Deshar|托古爾|托古尔|Tor Gul",
            A2HornBlownDone),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption|巨獸的蹤跡|巨兽的踪迹|追尋巨獸的蹤跡|追寻巨兽的踪迹|戴斯哈尖塔|Spires of Deshar",
            "無畏隊|無畏號|无畏号|The Dreadnought|Dreadnought|擊敗憎惡.*賈曼拉|击败憎恶.*贾曼拉|Defeat Jamanra|Jamanra, the Abomination",
            A2TorGulDone),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption|巨獸的蹤跡|巨兽的踪迹|追尋巨獸的蹤跡|追寻巨兽的踪迹|無畏號|无畏号|The Dreadnought",
            "Abomination Jamanra defeated|已擊敗憎惡.*賈曼拉|已击败憎恶.*贾曼拉|Hooded One in the Shrine|神龕.*黑衣幽魂|神龛.*黑衣幽魂|回到阿杜拉車隊.*黑衣幽魂|回到阿杜拉车队.*黑衣幽魂|返回阿杜拉車隊.*黑衣幽魂|Return to the Ardura Caravan.*Hooded",
            A2JamanraDone),
        ("腐化痕跡|腐化痕迹|The Trail of Corruption|巨獸的蹤跡|巨兽的踪迹|追尋巨獸的蹤跡|追寻巨兽的踪迹|無畏號|无畏号|The Dreadnought",
            "Speak with Asala.*Sandswept Marsh|Talk to Asala.*Sandswept Marsh|Travel to the Sandswept Marsh|與阿薩拉.*風沙沼澤|与阿萨拉.*风沙沼泽|和阿薩拉.*風沙沼澤|和阿萨拉.*风沙沼泽|前往風沙沼澤|前往风沙沼泽",
            A2HoodedRevealDone),
    ];

    private static readonly (string AreaCode, string[] ImpliedMilestones)[] AreaProgressMilestones =
    [
        ("G1_town", ["a1_miller"]),
        ("G1_6", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk"]),
        ("G1_7", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk"]),
        ("G1_8", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk"]),
        ("G1_9", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk"]),
        ("G1_11", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("G1_12", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("G1_13_1", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("G1_13_2", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann"]),
        ("G1_14", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann", "a1_executioner"]),
        ("G1_15", ["a1_miller", "a1_talk_una", "a1_talk_renly", "a1_corpse_tree", "a1_rust_king", "a1_renly_spikes", "a1_hooded_freed", "a1_grelwood_hooded_talk", "a1_draven", "a1_draven_key", "a1_asinia", "a1_asinia_key", "a1_memorial_gate", "a1_lachlann", "a1_executioner"]),
        ("G2_town", A2OutskirtsDone),
        ("G2_10_1", A2TownIntroDone),
        ("G2_10_2", A2TownIntroDone),
        ("G2_2", A2G23aDone),
        ("G2_3", A2G23aDone),
        ("G2_4_1", A2HalaniIntroDone),
        ("G2_4_2", A2HalaniIntroDone),
        ("G2_4_3", A2HalaniIntroDone),
        ("G2_5_1", A2HalaniIntroDone),
        ("G2_5_2", A2HalaniIntroDone),
        ("G2_6", A2HalaniIntroDone),
        ("G2_7", [.. A2HalaniIntroDone, "a2_titan_seals"]),
        ("G2_8", A2HornBlownDone),
        ("G2_9_1", A2HornBlownDone),
        ("G2_9_2", A2HornBlownDone),
        ("G2_12_1", A2TorGulDone),
        ("G2_12_2", A2TorGulDone),
    ];

    private static readonly Dictionary<string, string[]> CampaignZoneAdjacency = new(StringComparer.OrdinalIgnoreCase)
    {
        ["G1_1"]    = ["G1_town"],
        ["G1_town"] = ["G1_2", "G2_1"],
        ["G1_2"]    = ["G1_town", "G1_3", "G1_4"],
        ["G1_3"]    = ["G1_2"],
        ["G1_4"]    = ["G1_2", "G1_5", "G1_6"],
        ["G1_5"]    = ["G1_4"],
        ["G1_6"]    = ["G1_4", "G1_7"],
        ["G1_7"]    = ["G1_6", "G1_8", "G1_9", "G1_10", "G1_11"],
        ["G1_8"]    = ["G1_7"],
        ["G1_9"]    = ["G1_7"],
        ["G1_10"]   = ["G1_7", "G1_11"],
        ["G1_11"]   = ["G1_7", "G1_12", "G1_13_1"],
        ["G1_12"]   = ["G1_11"],
        ["G1_13_1"] = ["G1_11", "G1_13_2"],
        ["G1_13_2"] = ["G1_13_1", "G1_14"],
        ["G1_14"]   = ["G1_13_2", "G1_15"],
        ["G1_15"]   = ["G1_14"],

        // Act 2（含阿杜拉車隊移动商队辐射邻接）
        ["G2_1"]    = ["G1_town", "G2_town"],
        ["G2_town"] = ["G2_1", "G2_10_1", "G2_2", "G2_3", "G2_4_1", "G2_5_1", "G2_6", "G2_8", "G2_12_1"],
        ["G2_10_1"] = ["G2_town", "G2_10_2"],
        ["G2_10_2"] = ["G2_10_1"],
        ["G2_2"]    = ["G2_town", "G2_3"],
        ["G2_3"]    = ["G2_town", "G2_2"],
        ["G2_4_1"]  = ["G2_town", "G2_4_2"],
        ["G2_4_2"]  = ["G2_4_1", "G2_4_3"],
        ["G2_4_3"]  = ["G2_4_2"],
        ["G2_5_1"]  = ["G2_town", "G2_5_2"],
        ["G2_5_2"]  = ["G2_5_1"],
        ["G2_6"]    = ["G2_town", "G2_7"],
        ["G2_7"]    = ["G2_6"],
        ["G2_8"]    = ["G2_town", "G2_9_1"],
        ["G2_9_1"]  = ["G2_8", "G2_9_2"],
        ["G2_9_2"]  = ["G2_9_1"],
        ["G2_11"]   = ["G2_town", "G2_8", "G2_12_1"],
        ["G2_12_1"] = ["G2_town", "G2_12_2"],
        ["G2_12_2"] = ["G2_12_1"],
        ["G2_13"]   = ["G2_town"],
    };

    public static IReadOnlyList<string> ReconcileCompletedMilestones(
        WorldMapSnapshot? worldMap,
        string? currentAreaCode,
        ISet<string> completedMilestones,
        IReadOnlyList<Poe2Live.QuestEntry>? uiQuests = null)
    {
        var added = new List<string>();
        void Mark(string[] ms)
        {
            for (int i = 0; i < ms.Length; i++)
            {
                if (completedMilestones.Add(ms[i]))
                    added.Add(ms[i]);
            }
        }

        if (worldMap is { HasData: true })
        {
            for (int q = 0; q < worldMap.Quests.Count; q++)
            {
                var quest = worldMap.Quests[q];
                if (quest.IsCompleted)
                {
                    for (int r = 0; r < CompletedQuestMilestones.Length; r++)
                    {
                        if (MatchesQuestPattern(quest.Title, CompletedQuestMilestones[r].TitlePattern))
                            Mark(CompletedQuestMilestones[r].Milestones);
                    }
                }
                else if (!string.IsNullOrWhiteSpace(quest.Status))
                {
                    for (int r = 0; r < ActiveQuestStatusMilestones.Length; r++)
                    {
                        if (MatchesQuestPattern(quest.Title, ActiveQuestStatusMilestones[r].TitlePattern)
                            && MatchesQuestPattern(quest.Status, ActiveQuestStatusMilestones[r].StatusPattern))
                        {
                            Mark(ActiveQuestStatusMilestones[r].Milestones);
                        }
                    }
                }
            }

            for (int p = 0; p < worldMap.Pins.Count; p++)
            {
                var pin = worldMap.Pins[p];
                if (!pin.IsWaypointUnlocked)
                    continue;
                MarkImpliedByArea(pin.AreaCode, Mark);
            }
        }

        if (uiQuests is { Count: > 0 })
        {
            for (int q = 0; q < uiQuests.Count; q++)
            {
                var entry = uiQuests[q];
                var combined = string.IsNullOrWhiteSpace(entry.Detail)
                    ? entry.Title
                    : $"{entry.Title} {entry.Detail}";
                for (int r = 0; r < ActiveUiQuestMilestones.Length; r++)
                {
                    if (MatchesQuestPattern(combined, ActiveUiQuestMilestones[r].UiQuestPattern))
                        Mark(ActiveUiQuestMilestones[r].Milestones);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(currentAreaCode))
        {
            MarkImpliedByArea(currentAreaCode, Mark);
            var normArea = NormalizeAreaCode(currentAreaCode);
            if (normArea.StartsWith("G2_", StringComparison.OrdinalIgnoreCase))
                Mark(["a1_executioner", "a1_geonor", "a1_geonor_turnin", "a1_travel_act2"]);
            if (normArea.StartsWith("G3_", StringComparison.OrdinalIgnoreCase))
                Mark(A2Act3ArrivedDone);
        }

        return added;
    }

    public static int ShortestHopDistance(string? fromAreaCode, string? toAreaCode)
    {
        var from = NormalizeAreaCode(fromAreaCode);
        var to = NormalizeAreaCode(toAreaCode);
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to))
            return -1;
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            return 0;
        if (!CampaignZoneAdjacency.ContainsKey(from) || !CampaignZoneAdjacency.ContainsKey(to))
            return -1;

        var queue = new Queue<(string Code, int Dist)>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { from };
        queue.Enqueue((from, 0));
        while (queue.Count > 0)
        {
            var (cur, dist) = queue.Dequeue();
            if (!CampaignZoneAdjacency.TryGetValue(cur, out var neighbors))
                continue;
            for (int i = 0; i < neighbors.Length; i++)
            {
                var next = neighbors[i];
                if (string.Equals(next, to, StringComparison.OrdinalIgnoreCase))
                    return dist + 1;
                if (visited.Add(next))
                    queue.Enqueue((next, dist + 1));
            }
        }
        return -1;
    }

    public static WaypointTeleportPlan PlanWaypointTeleport(
        string? currentAreaCode,
        IReadOnlySet<string> completedMilestones,
        IReadOnlyList<MissionStepSpec> missionSteps,
        WorldMapSnapshot? worldMap)
    {
        if (string.IsNullOrWhiteSpace(currentAreaCode)
            || worldMap is not { HasData: true, Pins.Count: > 0 }
            || missionSteps.Count == 0)
        {
            return WaypointTeleportPlan.None;
        }

        var currentNorm = NormalizeAreaCode(currentAreaCode);
        string targetZone = "";
        string targetMilestone = "";

        for (int i = 0; i < missionSteps.Count; i++)
        {
            var step = missionSteps[i];
            if (step.Optional)
                continue;
            if (string.IsNullOrWhiteSpace(step.ZonePattern) || string.IsNullOrWhiteSpace(step.Milestone))
                continue;
            if (completedMilestones.Contains(step.Milestone))
                continue;
            if (!string.IsNullOrWhiteSpace(step.SkipIfCsv) && AnyDone(completedMilestones, step.SkipIfCsv))
                continue;
            if (!string.IsNullOrWhiteSpace(step.RequireCsv) && !AllDone(completedMilestones, step.RequireCsv))
                continue;
            if (HtnMissionPlanner.ZoneMatches("G1_1", step.ZonePattern)
                && !string.Equals(currentNorm, "G1_1", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (step.Action.Equals("EnterZone", StringComparison.OrdinalIgnoreCase)
                || step.Action.Equals("Passives", StringComparison.OrdinalIgnoreCase)
                || step.Action.Equals("SellInTown", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            targetZone = ExtractPrimaryAreaCode(step.ZonePattern);
            targetMilestone = step.Milestone;
            break;
        }

        if (string.IsNullOrEmpty(targetZone))
            return WaypointTeleportPlan.None;

        if (string.Equals(currentNorm, targetZone, StringComparison.OrdinalIgnoreCase))
            return WaypointTeleportPlan.None;

        int currentHops = ShortestHopDistance(currentNorm, targetZone);
        if (currentHops <= 0)
            return WaypointTeleportPlan.None;

        bool currentIsTown = currentNorm.Contains("town", StringComparison.OrdinalIgnoreCase);
        WorldMapPinSnapshot? bestPin = null;
        int bestHops = currentHops;
        for (int i = 0; i < worldMap.Pins.Count; i++)
        {
            var pin = worldMap.Pins[i];
            if (!pin.IsWaypointUnlocked)
                continue;
            if (string.Equals(pin.AreaCode, currentNorm, StringComparison.OrdinalIgnoreCase))
                continue;
            int hops = ShortestHopDistance(pin.AreaCode, targetZone);
            if (hops < 0)
                continue;
            bool strictlyCloser = hops < bestHops;
            bool preferFieldOverCurrentTown = currentIsTown && bestPin is null && !pin.IsTown && hops == currentHops;
            bool preferFieldTieBreak = hops == bestHops && bestPin is { IsTown: true } && !pin.IsTown;
            if (strictlyCloser || preferFieldOverCurrentTown || preferFieldTieBreak)
            {
                bestHops = hops;
                bestPin = pin;
            }
        }

        if (bestPin is null)
            return WaypointTeleportPlan.None;

        return new WaypointTeleportPlan(
            ShouldTeleport: true,
            TargetObjectiveZone: targetZone,
            TargetMilestone: targetMilestone,
            DestinationAreaCode: bestPin.AreaCode,
            DestinationAreaName: bestPin.AreaName,
            CurrentHops: currentHops,
            DestinationHops: bestHops);
    }

    private static void MarkImpliedByArea(string areaCode, Action<string[]> mark)
    {
        var norm = NormalizeAreaCode(areaCode);
        for (int i = 0; i < AreaProgressMilestones.Length; i++)
        {
            if (string.Equals(norm, AreaProgressMilestones[i].AreaCode, StringComparison.OrdinalIgnoreCase))
            {
                mark(AreaProgressMilestones[i].ImpliedMilestones);
                return;
            }
        }
    }

    private static string ExtractPrimaryAreaCode(string zonePattern)
    {
        var first = zonePattern.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return NormalizeAreaCode(first);
    }

    private static string NormalizeAreaCode(string? areaCode)
    {
        if (string.IsNullOrWhiteSpace(areaCode))
            return "";
        var trimmed = areaCode.Trim();
        if (trimmed.StartsWith("C_", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[2..];
        if (string.Equals(trimmed, "G1_13", StringComparison.OrdinalIgnoreCase))
            return "G1_13_1";
        if (string.Equals(trimmed, "G2_3a", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "G2_3s", StringComparison.OrdinalIgnoreCase))
            return "G2_3";
        if (string.Equals(trimmed, "G2_4", StringComparison.OrdinalIgnoreCase))
            return "G2_4_1";
        if (string.Equals(trimmed, "G2_5", StringComparison.OrdinalIgnoreCase))
            return "G2_5_1";
        if (string.Equals(trimmed, "G2_9", StringComparison.OrdinalIgnoreCase))
            return "G2_9_1";
        if (string.Equals(trimmed, "G2_10", StringComparison.OrdinalIgnoreCase))
            return "G2_10_1";
        if (string.Equals(trimmed, "G2_12", StringComparison.OrdinalIgnoreCase))
            return "G2_12_1";
        return trimmed;
    }

    private static bool AnyDone(IReadOnlySet<string> done, string csv)
    {
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (done.Contains(parts[i]))
                return true;
        }
        return false;
    }

    private static bool MatchesQuestPattern(string text, string pipePattern)
    {
        if (string.IsNullOrWhiteSpace(pipePattern))
            return true;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var branches = pipePattern.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < branches.Length; i++)
        {
            var branch = branches[i];
            if (!branch.Contains(".*", StringComparison.Ordinal))
            {
                if (text.Contains(branch, StringComparison.OrdinalIgnoreCase))
                    return true;
                continue;
            }

            var segments = branch.Split(".*", StringSplitOptions.RemoveEmptyEntries);
            int searchFrom = 0;
            bool allMatched = true;
            for (int s = 0; s < segments.Length; s++)
            {
                int idx = text.IndexOf(segments[s], searchFrom, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                {
                    allMatched = false;
                    break;
                }
                searchFrom = idx + segments[s].Length;
            }
            if (allMatched && segments.Length > 0)
                return true;
        }
        return false;
    }

    private static bool AllDone(IReadOnlySet<string> done, string csv)
    {
        var parts = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!done.Contains(parts[i]))
                return false;
        }
        return true;
    }
}
