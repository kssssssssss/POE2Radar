using System.Text;

namespace POE2Radar.Core.Agent;

public static class Act2MissionCatalog
{
    public const string FormalScriptVersion = "2.0.0";

    // 已实机验证区域:
    //   - G2_1 瓦斯提里郊區: 獲得通行許可 (擊敗撕裂者 / 和札卡交談 / 進入阿杜拉車隊);
    //     NPC: Metadata/NPC/Four_Act2/MarakethVastiriOutskirts (札卡); 首领: RathbreakerBoss (撕裂者, Raiders Cliffs);
    //     出口: AreaTransition_Animate@G2_town|阿杜拉車隊 (对话札卡后变为 targetable=true)。
    //   - G2_town 阿杜拉車隊: NPC HoodedMentorCaravan (黑衣幽魂)、MarakethMatriarchWalk/Council (絲克瑪．阿薩拉)、
    //     MarakethTrader (夏布林)、MarakethMystic (札卡)、MapTable (沙漠地圖 -> UiRoot[23] 快速移動)。
    //     注意: 商队出口实体 ExitTransition 静态 metadata 可能滞后，实际目的地以 UiRoot[8] 实时地面标签为准。
    //   - G2_10_1 莫頓挖石場: 地标 Mawdun Mine (MiningShaftCrane.tdt), The Ardura Caravan (Maraketh_Entrance_01.tdt);
    //     出口物件 QuarryCrane_ExitPortal (cat=Object, ui_label:莫頓礦坑)。
    //   - G2_10_2 莫頓礦坑: 入口 NPC VarekMawdunMines (瓦雷克), 返回出口 FoundryCrane_ExitPortal (cat=Object);
    //     首领 RudjaDreadEngineer@18 (恐懼工程師．魯賈, Munitions Bunker)。击杀后必须先点 RisuCage (targetable=true)
    //     再对话 Risu (法里登叛變者．芮蘇)，任务推进至「使用沙漠地圖以前往哈拉妮關口所在之處」。
    //   - G2_2 叛徒之路: 可选升华首领 Balbala@19 (叛徒芭芭拉, 12209 HP)，需先解封 3 个 BossChainAnchor (符文之印) 并排除 BalbalaFog；
    //     掉落「芭芭拉的巨靈之幣」(SanctumKeyQuest)，回 G2_town 对话 MarakethMystic (札卡) + MarakethMatriarchCouncil (阿薩拉) 后，
    //     于沙漠地图点击未解锁的 G2_13 金轮解锁永久传送点 G2_13 (絲克瑪試煉)。
    //   - G2_13 絲克瑪試煉: 顾问芭芭拉 (BalbalaReleased，可免费领取古甕聖物并在荣誉耗尽后通过「再次嘗試試煉」无限重领巨靈之幣)、
    //     聖物祭壇 (SanctumEntranceAltar -> UiRoot[54])、入口门 SanctumEntranceTransition -> Sanctum_1_Foyer_1。
    //   - G2_town 沙漠地圖 (MapTable -> UiRoot[23] 標題「快速移動」): G2_3a/G2_13 等金轮为 G2_town 节点，未访问金轮同样需纳入 DesertDockPins。
    //   - G2_4_1 凱斯城: 地标 KethEntrance_01 为无后缀 AreaTransition_Animate (地面标签「樓梯」)，点击后同图跨层跳至下层走廊
    //     通往失落之城 (G2_4_2)；可选首领 SerpentClanCasterBoss (蟒蛇女王·卡巴拉, 掉落「專精之書」+2 天赋点)。
    //   - G2_6 泰坦之谷: 遠古誓言祭坛 MedallionUI (獎章，镶嵌卡巴拉氏族与太阳氏族遗物完成 wm_quest_2) + 3 个遠古封印。
    //   - G2_9_2 戴斯哈尖塔: 卡洛翰的姐妹祭坛 KinarhaActivationPoint (永久 +10% 闪电抗性) + 首领 GiantSkeletonSnakeBoss (托古爾)。
    //   - G2_12 / G2_12_2 無畏號: 终战竞技场 DreadnoughtArena_03 (P1) & DreadnoughtArena (P2)，首领 PerennialKing@32 (憎惡·賈曼拉, 118842 HP)；
    //     P2 血量降至 1% (1170 HP) 时进入处决锁定态，需交互 MarakethMatriarchDreadnought_@31 (阿薩拉) 触发处决击杀并完成主线。
    //   - G2_town 终幕转场 (第三章): 击杀贾曼拉返回商队后，经北侧坡道 (386,369) 步行至西北沙漠祭坛 (379,801) 与 HoodedMentorReveal
    //     对话触发揭晓演出，任务更新为「与阿萨拉对话前往风沙沼泽」，再返回商队前段与 MarakethMatriarchCouncil (578,264) 选择
    //     "Travel to the Sandswept Marsh" -> "Continue" 过场后直接进入 G3_1 (风沙沼泽, HoodedMentorSandsweptMarsh / HealingWellG3_1)。
    public static readonly IReadOnlyList<MissionStepSpec> DefaultSteps =
    [
        new("G2_1", "TalkTo", TargetPattern: "MarakethVastiriOutskirts|Zarka|札卡|扎卡", Milestone: "a2_outskirts_zarka"),
        new("G2_1", "KillBoss", TargetPattern: "RathbreakerBoss|Rathbreaker|撕裂者|斷誓者|断誓者", LandmarkPattern: "Raiders Cliffs|Dune_Platform", RequireCsv: "a2_outskirts_zarka", Milestone: "a2_rathbreaker"),
        new("G2_1", "TalkTo", TargetPattern: "MarakethVastiriOutskirts|Zarka|札卡|扎卡", RequireCsv: "a2_rathbreaker", Milestone: "a2_outskirts_zarka_turnin"),
        new("G2_1", "EnterZone", TargetPattern: "阿杜拉車隊|阿杜拉商隊|阿杜拉商队|Ardura|Caravan|G2_town", RequireCsv: "a2_rathbreaker,a2_outskirts_zarka_turnin"),

        new("G2_town", "Passives"),
        new("G2_town", "TalkTo", TargetPattern: "HoodedMentorCaravan|HoodedMentor|HoodedOne|The Hooded One|黑衣幽魂|兜帽人", SkipIfCsv: "a2_rudja,a2_jamanra", Milestone: "a2_town_hooded_intro", Optional: true),
        new("G2_town", "TalkTo", TargetPattern: "MarakethMatriarchWalk|Sekhema Asala|絲克瑪．阿薩拉|阿薩拉|阿萨拉", SkipIfCsv: "a2_rudja,a2_jamanra", Milestone: "a2_town_asala_walk", Optional: true),
        new("G2_town", "TalkTo", TargetPattern: "MarakethMatriarchCouncil|Sekhema Asala|絲克瑪．阿薩拉|阿薩拉|阿萨拉", SkipIfCsv: "a2_rudja,a2_jamanra", Milestone: "a2_town_asala_intro", Optional: true),
        new("G2_town", "EnterZone", TargetPattern: "莫頓挖石場|莫頓採石場|莫顿采石场|MawdunQuarry|Mawdun Quarry|G2_10_1", SkipIfCsv: "a2_risu_freed"),
        new("G2_town", "TalkTo", TargetPattern: "RisuCouncil|Risu|芮蘇|莉蘇", RequireCsv: "a2_risu_freed", SkipIfCsv: "a2_halani_intro,a2_jamanra", Milestone: "a2_town_risu_intro", Optional: true),
        new("G2_town", "EnterZone", TargetPattern: "哈拉妮關口|哈拉尼之門|HalaniGates|Halani Gates|G2_3a|G2_3", RequireCsv: "a2_rudja,a2_risu_freed", SkipIfCsv: "a2_halani_intro,a2_g2_3a_done"),
        new("G2_town", "EnterZone", TargetPattern: "叛徒之路|叛徒通道|TraitorsPassage|Traitor's Passage|G2_2", RequireCsv: "a2_rudja,a2_risu_freed", SkipIfCsv: "a2_halani_intro"),
        new("G2_town", "EnterZone", TargetPattern: "凱斯城|凱斯|凯斯|Keth|G2_4_1", RequireCsv: "a2_halani_intro", SkipIfCsv: "a2_azarian"),
        new("G2_town", "EnterZone", TargetPattern: "乳齒象惡地|乳齒象荒原|乳齿象荒原|Mastodon|Badlands|G2_5_1", RequireCsv: "a2_halani_intro,a2_azarian", SkipIfCsv: "a2_bone_pits_boss"),
        new("G2_town", "EnterZone", TargetPattern: "泰坦之谷|Valley of the Titans|Titans|G2_6", RequireCsv: "a2_halani_intro,a2_azarian,a2_bone_pits_boss", SkipIfCsv: "a2_zalmarath"),
        new("G2_town", "EnterZone", TargetPattern: "哈拉妮關口|哈拉尼之門|哈拉尼之门|HalaniGates|Halani Gates|G2_3", RequireCsv: "a2_azarian,a2_bone_pits_boss,a2_zalmarath", SkipIfCsv: "a2_horn_blown"),
        new("G2_town", "EnterZone", TargetPattern: "戴斯哈|戴沙爾|戴沙尔|Deshar|G2_8", RequireCsv: "a2_horn_blown", SkipIfCsv: "a2_tor_gul"),
        new("G2_town", "EnterZone", TargetPattern: "無畏隊|無畏號|无畏号|Dreadnought|G2_12_1|G2_12", RequireCsv: "a2_tor_gul", SkipIfCsv: "a2_jamanra"),

        new("G2_10_1|G2_10", "EnterZone", TargetPattern: "莫頓礦坑|莫頓礦井|莫顿矿井|QuarryCrane_ExitPortal|MawdunMine|Mawdun Mine|G2_10_2", LandmarkPattern: "Mawdun Mine|MiningShaftCrane"),
        new("G2_10_2", "KillBoss", TargetPattern: "Rudja|DreadEngineer|魯賈|鲁贾", LandmarkPattern: "Munitions Bunker|Foundry_Bossroom", Milestone: "a2_rudja"),
        new("G2_10_2", "Interact", TargetPattern: "RisuCage|Cage|牢籠|牢笼", RequireCsv: "a2_rudja", SkipIfCsv: "a2_risu_freed", Milestone: "a2_risu_cage"),
        new("G2_10_2", "TalkTo", TargetPattern: "Risu|法里登叛變者|芮蘇|莉蘇|莉苏", RequireCsv: "a2_risu_cage", Milestone: "a2_risu_freed"),
        new("G2_10_2", "EnterZone", TargetPattern: "阿杜拉車隊|阿杜拉商隊|FoundryCrane_ExitPortal|MawdunQuarry|莫頓挖石場|G2_10_1|G2_town", RequireCsv: "a2_risu_freed"),

        // Balbala requires unsealing all 3 BossChainAnchor seals (符文之印) and clearing arena fog; keep it non-blocking
        // behind main progression so optional Ascendancy trial never stalls G2_2 -> G2_3.
        new("G2_2", "EnterZone", TargetPattern: "哈拉妮關口|哈拉尼之門|哈拉尼之门|HalaniGates|Halani Gates|G2_3", LandmarkPattern: "The Halani Gates|Halani Gates"),
        new("G2_2", "Interact", TargetPattern: "BossChainAnchor|符文之印", LandmarkPattern: "Prison of the Disgraced|Djinn Barya", Milestone: "a2_balbala_seals", InteractAll: true, Optional: true),
        new("G2_2", "KillBoss", TargetPattern: "Balbala|芭芭拉|巴爾巴拉|巴尔巴拉", LandmarkPattern: "Prison of the Disgraced|Djinn Barya", RequireCsv: "a2_balbala_seals", Milestone: "a2_balbala", Optional: true),

        new("G2_3|G2_3a|G2_3s", "KillBoss", TargetPattern: "PerennialKing|Jamanra|RisenKing|賈曼拉|贾曼拉|亞曼拉|亚曼拉", LandmarkPattern: "Infested Tower|boss_arena", SkipIfCsv: "a2_halani_intro", Milestone: "a2_halani_intro"),
        new("G2_3|G2_3a|G2_3s", "Interact", TargetPattern: "Horn|Asala|號角|号角|阿薩拉|阿萨拉", RequireCsv: "a2_azarian,a2_bone_pits_boss,a2_zalmarath", SkipIfCsv: "a2_horn_blown", Milestone: "a2_horn_blown"),
        new("G2_3|G2_3a|G2_3s", "EnterZone", TargetPattern: "阿杜拉車隊|阿杜拉商隊|Traitor's Passage|叛徒之路|G2_2|G2_town"),

        new("G2_4_1|G2_4", "EnterZone", TargetPattern: "失落之城|LostCity|Lost City|G2_4_2", LandmarkPattern: "KethEntrance_01|The Lost City|Lost City"),
        new("G2_4_1|G2_4", "KillBoss", TargetPattern: "SerpentClanCasterBoss|Kabala|Constrictor|卡巴拉", LandmarkPattern: "Kabala|QueenKabala", Milestone: "a2_kabala", Optional: true),
        new("G2_4_2", "EnterZone", TargetPattern: "掩埋神殿|埋葬神龕|埋葬神龛|BuriedShrines|Buried Shrines|G2_4_3", LandmarkPattern: "Buried Shrines|StairsDown"),
        new("G2_4_3", "KillBoss", TargetPattern: "Azarian|ForsakenSon|阿扎里安", LandmarkPattern: "The Heart of Keth|The Vestibule|The Water Goddess", Milestone: "a2_azarian"),
        new("G2_4_3", "Interact", TargetPattern: "Goddess|Water|Essence|Altar|女神|水之精華|水之精华", RequireCsv: "a2_azarian", Milestone: "a2_water_essence", Optional: true),
        new("G2_4_3", "EnterZone", TargetPattern: "失落之城|阿杜拉車隊|LostCity|G2_4_2|G2_town", RequireCsv: "a2_azarian"),

        new("G2_5_1|G2_5", "EnterZone", TargetPattern: "骨坑|骸骨之坑|BonePits|Bone Pits|G2_5_2", LandmarkPattern: "The Bone Pits|Bone Pits"),
        new("G2_5_2", "KillBoss", TargetPattern: "Ekbab|Iktab|Mastodon|BoneCultist_NecromancerBoss|NecromancerBoss|Deathlord|埃克巴布|伊克塔布|乳齒象|乳齿象", LandmarkPattern: "Blackrib Pit|MastodonArena", Milestone: "a2_bone_pits_boss"),
        new("G2_5_2", "Interact", TargetPattern: "Tusk|Horn|Relic|象牙|號角|号角", RequireCsv: "a2_bone_pits_boss", Milestone: "a2_mastodon_tusks", Optional: true),
        new("G2_5_2", "EnterZone", TargetPattern: "乳齒象惡地|阿杜拉車隊|Mastodon|G2_5_1|G2_town", RequireCsv: "a2_bone_pits_boss"),

        new("G2_6", "Interact", TargetPattern: "MedallionUI|獎章|AncientVows", LandmarkPattern: "Valley of the Titans", Milestone: "a2_ancient_vows", Optional: true),
        new("G2_6", "Interact", TargetPattern: "TitanValley_Switch|AncientSeal|Ancient Seal|TitanQuest|遠古封印|远古封印", LandmarkPattern: "Ancient Seal|TitanQuest", SkipIfCsv: "a2_zalmarath", Milestone: "a2_titan_seals", InteractAll: true),
        new("G2_6", "EnterZone", TargetPattern: "泰坦石窟|TitanGrotto|Titan Grotto|G2_7", LandmarkPattern: "The Titan Grotto|Titan Grotto"),
        new("G2_7", "KillBoss", TargetPattern: "TitanBoss|Zalmarath|Colossus|扎爾馬拉特|扎尔马拉特", LandmarkPattern: "Dais of Reckoning|Titan_Arena", Milestone: "a2_zalmarath"),
        new("G2_7", "Interact", TargetPattern: "FlameRuby|Flame Ruby|Ruby|烈焰紅寶石|烈焰红宝石", RequireCsv: "a2_zalmarath", Milestone: "a2_flame_ruby", Optional: true),
        new("G2_7", "EnterZone", TargetPattern: "泰坦之谷|阿杜拉車隊|Valley of the Titans|G2_6|G2_town", RequireCsv: "a2_zalmarath"),

        new("G2_8", "Interact", TargetPattern: "Corpse|Dekhara|Letter|遺書|遗书", LandmarkPattern: "Forgotten Corpses", Milestone: "a2_final_letter", Optional: true),
        new("G2_8", "EnterZone", TargetPattern: "悼念之路|哀悼之路|PathOfMourning|Path of Mourning|G2_9_1", LandmarkPattern: "Path of Mourning"),
        new("G2_9_1|G2_9", "EnterZone", TargetPattern: "戴斯哈尖塔|戴沙爾尖塔|戴沙尔尖塔|SpiresOfDeshar|Spires of Deshar|G2_9_2", LandmarkPattern: "The Spires of Deshar|Spires of Deshar"),
        new("G2_9_2", "Interact", TargetPattern: "KinarhaActivationPoint|卡洛翰的姐妹|Garukhan|Shrine|加魯汗|加鲁汗", LandmarkPattern: "Sisters of Garukhan", Milestone: "a2_garukhan_shrine", Optional: true),
        new("G2_9_2", "KillBoss", TargetPattern: "GiantSkeletonSnakeBoss|GiantSnakeSkeletonBoss|TorGul|Tor Gul|Defiler|托古爾|托古尔", LandmarkPattern: "Arena|PillarArena", Milestone: "a2_tor_gul"),
        new("G2_9_2", "EnterZone", TargetPattern: "悼念之路|阿杜拉車隊|PathOfMourning|G2_9_1|G2_town", RequireCsv: "a2_tor_gul"),

        new("G2_12_1", "EnterZone", TargetPattern: "無畏號先鋒|无畏号先锋|DreadnoughtVanguard|Dreadnought Vanguard|G2_12_2|G2_12", LandmarkPattern: "Dreadnought Vanguard|cart_walkway"),
        new("G2_12|G2_12_2", "KillBoss", TargetPattern: "PerennialKing|Jamanra|Abomination|Faridun|賈曼拉|贾曼拉|亞曼拉|亚曼拉|憎惡|憎恶", LandmarkPattern: "DreadnoughtArena_03|The Faridun Throne|DreadnoughtArena", Milestone: "a2_jamanra"),
        new("G2_12|G2_12_2", "LootNearby", RequireCsv: "a2_jamanra", SkipIfCsv: "a2_travel_act3", Milestone: "a2_jamanra_loot", Optional: true, Radius: 95),
        new("G2_12|G2_12_2", "SellInTown", RequireCsv: "a2_jamanra", SkipIfCsv: "a2_travel_act3", ReturnToField: false),
        new("G2_12|G2_12_2", "EnterZone", TargetPattern: "MultiplexPortal|Portal|阿杜拉車隊|G2_town", RequireCsv: "a2_jamanra", SkipIfCsv: "a2_travel_act3"),

        // G2_town Act 2 Epilogue -> Act 3 (Sandswept Marsh / G3_1)
        new("G2_town", "TalkTo", TargetPattern: "HoodedMentorReveal|The Hooded One|黑衣幽魂|兜帽人", RequireCsv: "a2_jamanra", SkipIfCsv: "a2_hooded_reveal", Milestone: "a2_hooded_reveal"),
        new("G2_town", "TalkTo", TargetPattern: "MarakethMatriarchCouncil|Sekhema Asala|絲克瑪．阿薩拉|阿薩拉|阿萨拉", RequireCsv: "a2_jamanra,a2_hooded_reveal", SkipIfCsv: "a2_travel_act3", DialogOption: "Travel to the Sandswept Marsh|前往風沙沼澤|前往风沙沼泽|Continue|繼續", Milestone: "a2_travel_act3"),
        new("G2_town", "EnterZone", TargetPattern: "風沙沼澤|沙風沼澤|Sandswept|G3_1", RequireCsv: "a2_jamanra,a2_travel_act3", Optional: true),
    ];

    public static string RenderDeclarativeScript()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine($"// 第二章正式版声明式主线脚本 v{FormalScriptVersion}（由 Act2MissionCatalog.DefaultSteps 单一源生成）");
        sb.AppendLine("const ACT2_MISSION = [");

        for (int i = 0; i < DefaultSteps.Count; i++)
        {
            var s = DefaultSteps[i];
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

        sb.Append("]; EnsureLoggedIn(150000); RunMission(ACT2_MISSION, { autoPassivesInTown: true });");
        return sb.ToString();
    }

    private static string EscapeJs(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
