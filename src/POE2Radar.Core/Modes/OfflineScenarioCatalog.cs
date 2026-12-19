using System.Text.Json;

namespace POE2Radar.Core.Modes;

public static class OfflineScenarioCatalog
{
    private static readonly IReadOnlyList<Func<OfflineScenario>> _factories =
    [
        CreateEndgameExpeditionBreachHybrid,
        CreateEndgameMapNoOptionalEvents,
        CreateCampaignClearfellCovered,
        CreateCampaignUnknownZoneBlocked,
        CreateAscendancySekhemasPass,
        CreateAscendancySekhemasHonourFail,
        CreateBossGeonorPass,
        CreateBossGeonorFailDeaths,
        CreateEndgameAllSixRemainingMechanicsPass,
        CreateEndgameMechanicsHazardAndExpire
    ];

    private static readonly IReadOnlyDictionary<string, Func<OfflineScenario>> _factoryMap =
        _factories.ToDictionary(f => f().Id, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<OfflineScenario> All => _factories.Select(f => f()).ToList();

    public static OfflineScenario? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _factoryMap.TryGetValue(id.Trim(), out var factory) ? factory() : null;
    }

    private static Dictionary<string, JsonElement> Data(params (string Key, JsonElement Value)[] pairs)
    {
        var dict = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in pairs)
            dict[key] = value.Clone();
        return dict;
    }

    private static OfflineScenario CreateEndgameExpeditionBreachHybrid() => new()
    {
        Id = "endgame_expedition_breach_hybrid",
        NameEn = "Endgame Hybrid: Expedition + Breach Priority Duel",
        NameZh = "终局混刷：先祖秘藏与裂隙优先级对决",
        DescriptionEn = "Flagship scenario in Map_Canyon_T5 discovering Expedition (logbook, risk 4, 3 explosives) and Breach (25s timer, 80% stability) on the same tick alongside map clear and boss. Swapping priorities flips execution order, timing, Breach remaining time, and splinters.",
        DescriptionZh = "旗舰验证场景（Map_Canyon_T5）：第 1 Tick 同时发现先祖秘藏（含日志、风险 4、3 枚炸药）与裂隙（25 秒倒计时、80% 稳定度），并包含清图与首领目标。交换二者优先级将直观改变执行顺序、耗时、裂隙剩余时间与碎片产出。",
        RecommendedModeId = "endgame",
        InitialZoneCode = "Map_Canyon_T5",
        DefaultSeed = 202601,
        MaxTicks = 30,
        TickStepMs = 3000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_hybrid_exp_discover",
                Tick = 1,
                ZoneCode = "Map_Canyon_T5",
                Kind = "mechanic_discover",
                MechanicId = "expedition",
                LabelEn = "Expedition excavation site with Logbook marker discovered",
                LabelZh = "发现含日志标记的先祖秘藏遗址",
                Data = Data(
                    ("hasLogbook", ModeJson.Bool(true)),
                    ("remnantRisk", ModeJson.Int(4)),
                    ("explosivesAvailable", ModeJson.Int(3)),
                    ("blastStages", ModeJson.Int(3)))
            },
            new ScenarioEvent
            {
                EventId = "ev_hybrid_breach_discover",
                Tick = 1,
                ZoneCode = "Map_Canyon_T5",
                Kind = "mechanic_discover",
                MechanicId = "breach",
                LabelEn = "Unstable Breach hand discovered in canyon basin",
                LabelZh = "在峡谷盆地发现裂隙之手",
                Data = Data(
                    ("timeRemainingSec", ModeJson.Double(25)),
                    ("stabilityPct", ModeJson.Double(80)),
                    ("splintersPerWave", ModeJson.Int(4)),
                    ("stabilityDecayPerWave", ModeJson.Double(6)))
            },
            new ScenarioEvent
            {
                EventId = "ev_hybrid_clear_1",
                Tick = 2,
                ZoneCode = "Map_Canyon_T5",
                Kind = "mode_objective",
                TargetId = "canyon_packs_1",
                LabelEn = "Cleared northern canyon monster packs",
                LabelZh = "清理峡谷北部怪物群",
                Data = Data(("clearPct", ModeJson.Int(50)))
            },
            new ScenarioEvent
            {
                EventId = "ev_hybrid_clear_2",
                Tick = 4,
                ZoneCode = "Map_Canyon_T5",
                Kind = "mode_objective",
                TargetId = "canyon_packs_2",
                LabelEn = "Cleared southern canyon monster packs",
                LabelZh = "清理峡谷南部怪物群",
                Data = Data(("clearPct", ModeJson.Int(90)))
            },
            new ScenarioEvent
            {
                EventId = "ev_hybrid_boss",
                Tick = 5,
                ZoneCode = "Map_Canyon_T5",
                Kind = "mode_boss",
                TargetId = "canyon_map_boss",
                LabelEn = "Defeated Canyon Map Boss",
                LabelZh = "击败峡谷地图首领"
            }
        ]
    };

    private static OfflineScenario CreateEndgameMapNoOptionalEvents() => new()
    {
        Id = "endgame_map_no_optional_events",
        NameEn = "Endgame Clean Map (Zero Optional Mechanics)",
        NameZh = "终局纯刷图（无可选赛季玩法事件）",
        DescriptionEn = "Atlas map with zero league mechanic spawns. Verifies Endgame main objective still completes cleanly when optional mechanics are enabled with requireAllEnabledMechanics=false.",
        DescriptionZh = "不含任何赛季玩法事件的异界地图，验证在开启可选玩法且 requireAllEnabledMechanics=false 时主线刷图仍能顺利完成。",
        RecommendedModeId = "endgame",
        InitialZoneCode = "Map_Strand_T4",
        DefaultSeed = 202602,
        MaxTicks = 20,
        TickStepMs = 1500,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_strand_clear_1",
                Tick = 1,
                ZoneCode = "Map_Strand_T4",
                Kind = "mode_objective",
                TargetId = "strand_packs_1",
                LabelEn = "Cleared coastline packs",
                LabelZh = "清理海岸线怪物群",
                Data = Data(("clearPct", ModeJson.Int(45)))
            },
            new ScenarioEvent
            {
                EventId = "ev_strand_clear_2",
                Tick = 2,
                ZoneCode = "Map_Strand_T4",
                Kind = "mode_objective",
                TargetId = "strand_packs_2",
                LabelEn = "Cleared inland ruins packs",
                LabelZh = "清理内陆遗迹怪物群",
                Data = Data(("clearPct", ModeJson.Int(88)))
            },
            new ScenarioEvent
            {
                EventId = "ev_strand_boss",
                Tick = 3,
                ZoneCode = "Map_Strand_T4",
                Kind = "mode_boss",
                TargetId = "strand_map_boss",
                LabelEn = "Defeated Strand Map Boss",
                LabelZh = "击败海滩地图首领"
            }
        ]
    };

    private static OfflineScenario CreateCampaignClearfellCovered() => new()
    {
        Id = "campaign_clearfell_covered",
        NameEn = "Campaign Covered Route: Clearfell Encampment -> Clearfell",
        NameZh = "剧情覆盖路线：清林营地 -> 清林",
        DescriptionEn = "Covered Act 1 campaign progression from G1_town to G1_2 with Una dialogue, duplicate event deduplication, Clearfell boss, and Mud Burrow completion while preserving campaign goals across zone transitions.",
        DescriptionZh = "第一章已覆盖剧情路线（G1_town -> G1_2），包含与尤娜对话、重复事件去重、清林首领与泥泞地穴目标，并验证跨区域切换后剧情目标不丢失。",
        RecommendedModeId = "campaign",
        InitialZoneCode = "G1_town",
        DefaultSeed = 202603,
        MaxTicks = 25,
        TickStepMs = 1000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_camp_una_talk",
                Tick = 1,
                ZoneCode = "G1_town",
                Kind = "mode_objective",
                TargetId = "una_dialogue",
                LabelEn = "Talk to Una in Clearfell Encampment",
                LabelZh = "在清林营地与尤娜对话"
            },
            new ScenarioEvent
            {
                EventId = "ev_camp_una_talk",
                Tick = 1,
                ZoneCode = "G1_town",
                Kind = "mode_objective",
                TargetId = "una_dialogue",
                LabelEn = "Talk to Una in Clearfell Encampment (duplicate event)",
                LabelZh = "在清林营地与尤娜对话（重复事件）"
            },
            new ScenarioEvent
            {
                EventId = "ev_camp_enter_g1_2",
                Tick = 2,
                ZoneCode = "G1_2",
                Kind = "zone_enter",
                LabelEn = "Entered covered zone G1_2 (Clearfell)",
                LabelZh = "进入已覆盖区域 G1_2（清林）"
            },
            new ScenarioEvent
            {
                EventId = "ev_camp_clearfell_boss",
                Tick = 3,
                ZoneCode = "G1_2",
                Kind = "mode_objective",
                TargetId = "beira_clearfell_boss",
                LabelEn = "Defeat Beira of the Rotten Pack in Clearfell",
                LabelZh = "在清林击败腐化狼群的贝拉"
            },
            new ScenarioEvent
            {
                EventId = "ev_camp_mud_burrow",
                Tick = 4,
                ZoneCode = "G1_2",
                Kind = "mode_objective",
                TargetId = "mud_burrow_clear",
                LabelEn = "Clear the Mud Burrow objective",
                LabelZh = "完成泥泞地穴清理目标"
            }
        ]
    };

    private static OfflineScenario CreateCampaignUnknownZoneBlocked() => new()
    {
        Id = "campaign_unknown_zone_blocked",
        NameEn = "Campaign Unknown Zone Guard (BlockedUnknownZone)",
        NameZh = "剧情未知区域保护（未覆盖拦截）",
        DescriptionEn = "Transitions from G1_town into uncovered zone G9_unknown_sanctuary to verify honest BlockedUnknownZone termination instead of claiming unverified 6-act completion.",
        DescriptionZh = "从 G1_town 进入未覆盖区域 G9_unknown_sanctuary，验证系统诚实触发 BlockedUnknownZone 停机，而非伪造全六章剧情通关。",
        RecommendedModeId = "campaign",
        InitialZoneCode = "G1_town",
        DefaultSeed = 202604,
        MaxTicks = 15,
        TickStepMs = 1000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_unk_prep",
                Tick = 1,
                ZoneCode = "G1_town",
                Kind = "mode_objective",
                TargetId = "town_check",
                LabelEn = "Verify starting town supplies",
                LabelZh = "检查初始营地补给"
            },
            new ScenarioEvent
            {
                EventId = "ev_unk_enter_g9",
                Tick = 2,
                ZoneCode = "G9_unknown_sanctuary",
                Kind = "zone_enter",
                LabelEn = "Entered uncovered zone G9_unknown_sanctuary",
                LabelZh = "进入未覆盖未知区域 G9_unknown_sanctuary"
            },
            new ScenarioEvent
            {
                EventId = "ev_unk_unreachable",
                Tick = 3,
                ZoneCode = "G9_unknown_sanctuary",
                Kind = "mode_objective",
                TargetId = "should_not_execute",
                LabelEn = "Unreachable objective inside unknown zone",
                LabelZh = "未知区域内不应执行的后续目标"
            }
        ]
    };

    private static OfflineScenario CreateAscendancySekhemasPass() => new()
    {
        Id = "ascendancy_sekhemas_pass",
        NameEn = "Ascendancy: Trial of the Sekhemas (Pass)",
        NameZh = "升华：塞赫玛试炼（通关）",
        DescriptionEn = "Completes 3 Sekhemas trial rooms and the trial boss with 55% total honour loss (within default 70% budget).",
        DescriptionZh = "通关 3 间塞赫玛试炼房间并击败试炼首领，总荣誉损耗 55%（低于默认 70% 上限）。",
        RecommendedModeId = "ascendancy",
        InitialZoneCode = "Trial_Sekhemas_Floor1",
        DefaultSeed = 202605,
        MaxTicks = 20,
        TickStepMs = 2000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_sek_room_1",
                Tick = 1,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_trial_room",
                TargetId = "room_chalice",
                LabelEn = "Cleared Room 1: Chalice Trial",
                LabelZh = "通关第 1 房：圣杯试炼",
                Data = Data(("honourLossDelta", ModeJson.Double(12)))
            },
            new ScenarioEvent
            {
                EventId = "ev_sek_room_2",
                Tick = 2,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_trial_room",
                TargetId = "room_hourglass",
                LabelEn = "Cleared Room 2: Hourglass Trial",
                LabelZh = "通关第 2 房：沙漏试炼",
                Data = Data(("honourLossDelta", ModeJson.Double(15)))
            },
            new ScenarioEvent
            {
                EventId = "ev_sek_room_3",
                Tick = 3,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_trial_room",
                TargetId = "room_ritual",
                LabelEn = "Cleared Room 3: Ritual Trial",
                LabelZh = "通关第 3 房：仪式试炼",
                Data = Data(("honourLossDelta", ModeJson.Double(10)))
            },
            new ScenarioEvent
            {
                EventId = "ev_sek_boss",
                Tick = 4,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_boss",
                TargetId = "rattlecage_trial_boss",
                LabelEn = "Defeated Trial Boss Rattlecage",
                LabelZh = "击败试炼首领骸骨牢笼",
                Data = Data(("honourLossDelta", ModeJson.Double(18)))
            }
        ]
    };

    private static OfflineScenario CreateAscendancySekhemasHonourFail() => new()
    {
        Id = "ascendancy_sekhemas_honour_fail",
        NameEn = "Ascendancy: Trial of the Sekhemas (Honour Exhausted Fail)",
        NameZh = "升华：塞赫玛试炼（荣誉超限失败）",
        DescriptionEn = "Honour loss spikes to 85% across traps in Room 2, exceeding the 70% maxHonourLossPct budget and failing immediately.",
        DescriptionZh = "第 2 间陷阱房荣誉损耗飙升至 85%，超过 70% 荣誉损耗上限并立即判定试炼失败。",
        RecommendedModeId = "ascendancy",
        InitialZoneCode = "Trial_Sekhemas_Floor1",
        DefaultSeed = 202606,
        MaxTicks = 20,
        TickStepMs = 2000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_sekf_room_1",
                Tick = 1,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_trial_room",
                TargetId = "room_gauntlet_1",
                LabelEn = "Cleared Room 1 with heavy trap damage",
                LabelZh = "通过第 1 房但承受大量陷阱伤害",
                Data = Data(("honourLossDelta", ModeJson.Double(35)))
            },
            new ScenarioEvent
            {
                EventId = "ev_sekf_room_2",
                Tick = 2,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_trial_room",
                TargetId = "room_gauntlet_2",
                LabelEn = "Trap gauntlet spiked honour loss to 85%",
                LabelZh = "陷阱走廊导致累计荣誉损耗达到 85%",
                Data = Data(("honourLossDelta", ModeJson.Double(50)))
            },
            new ScenarioEvent
            {
                EventId = "ev_sekf_room_3",
                Tick = 3,
                ZoneCode = "Trial_Sekhemas_Floor1",
                Kind = "mode_trial_room",
                TargetId = "room_unreachable",
                LabelEn = "Room 3 should not run after honour budget failure",
                LabelZh = "荣誉超限失败后不应继续执行第 3 房",
                Data = Data(("honourLossDelta", ModeJson.Double(5)))
            }
        ]
    };

    private static OfflineScenario CreateBossGeonorPass() => new()
    {
        Id = "boss_geonor_pass",
        NameEn = "Boss Mode: Count Geonor (2-Phase Pass)",
        NameZh = "首领模式：吉奥诺伯爵（双阶段通关）",
        DescriptionEn = "Executes both phases of Count Geonor cleanly with 0 deaths and defeats the target boss well before enrage timeout.",
        DescriptionZh = "零死亡完成吉奥诺伯爵全部两个战斗阶段并在狂暴超时前击败目标首领。",
        RecommendedModeId = "boss",
        InitialZoneCode = "G1_15_Manor_Boss",
        DefaultSeed = 202607,
        MaxTicks = 25,
        TickStepMs = 2000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_geo_phase_1",
                Tick = 1,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_boss_phase",
                TargetId = "count_geonor",
                LabelEn = "Cleared Count Geonor Phase 1 (Human Form)",
                LabelZh = "通过吉奥诺伯爵第一阶段（人形阶段）"
            },
            new ScenarioEvent
            {
                EventId = "ev_geo_phase_2",
                Tick = 2,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_boss_phase",
                TargetId = "count_geonor",
                LabelEn = "Cleared Count Geonor Phase 2 (The Putrid Wolf)",
                LabelZh = "通过吉奥诺伯爵第二阶段（腐化巨狼）"
            },
            new ScenarioEvent
            {
                EventId = "ev_geo_defeat",
                Tick = 3,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_boss",
                TargetId = "count_geonor",
                LabelEn = "Defeated Count Geonor with 0 deaths",
                LabelZh = "零死亡击败吉奥诺伯爵"
            }
        ]
    };

    private static OfflineScenario CreateBossGeonorFailDeaths() => new()
    {
        Id = "boss_geonor_fail_deaths",
        NameEn = "Boss Mode: Count Geonor (Death Limit Fail)",
        NameZh = "首领模式：吉奥诺伯爵（死亡超限失败）",
        DescriptionEn = "Records 2 deaths against Count Geonor, exceeding maxDeaths=1 and aborting with Failed status.",
        DescriptionZh = "吉奥诺伯爵战中累计死亡 2 次，超过 maxDeaths=1 上限并判定失败。",
        RecommendedModeId = "boss",
        InitialZoneCode = "G1_15_Manor_Boss",
        DefaultSeed = 202608,
        MaxTicks = 25,
        TickStepMs = 2000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_geof_phase_1",
                Tick = 1,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_boss_phase",
                TargetId = "count_geonor",
                LabelEn = "Entered Count Geonor Phase 1",
                LabelZh = "推进吉奥诺伯爵第一阶段"
            },
            new ScenarioEvent
            {
                EventId = "ev_geof_death_1",
                Tick = 2,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_death",
                TargetId = "count_geonor",
                LabelEn = "Death #1: caught by frost slam",
                LabelZh = "第 1 次死亡：命中冰霜猛击",
                Data = Data(("count", ModeJson.Int(1)))
            },
            new ScenarioEvent
            {
                EventId = "ev_geof_death_2",
                Tick = 3,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_death",
                TargetId = "count_geonor",
                LabelEn = "Death #2: caught by mist wolf lunge (exceeds maxDeaths=1)",
                LabelZh = "第 2 次死亡：命中迷雾狼扑（超过最大死亡上限 1）",
                Data = Data(("count", ModeJson.Int(1)))
            },
            new ScenarioEvent
            {
                EventId = "ev_geof_unreachable_boss",
                Tick = 4,
                ZoneCode = "G1_15_Manor_Boss",
                Kind = "mode_boss",
                TargetId = "count_geonor",
                LabelEn = "Unreachable boss kill after death limit exceeded",
                LabelZh = "死亡超限后不应执行的击杀事件"
            }
        ]
    };

    private static OfflineScenario CreateEndgameAllSixRemainingMechanicsPass() => new()
    {
        Id = "endgame_all_six_remaining_mechanics_pass",
        NameEn = "Endgame Full Sweep: Ritual + Delirium + Abyss + Essence + Strongbox + Vaal",
        NameZh = "终局六玩法全通关：祭祀/迷雾/深渊/精髓/保险箱/瓦尔",
        DescriptionEn = "Discovers and completes all six remaining league mechanics (Ritual, Delirium, Abyss, Essence, Strongbox, Vaal), followed by a boss-arena zone transition that clears zone-local state cleanly.",
        DescriptionZh = "依次触发并完成祭祀、惊悸迷雾、深渊、精髓、保险箱与瓦尔 6 种赛季玩法，随后切换至首领竞技场区域并清理区域内临时状态。",
        RecommendedModeId = "endgame",
        InitialZoneCode = "Map_Crypt_T6",
        DefaultSeed = 202609,
        MaxTicks = 45,
        TickStepMs = 1500,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_six_ritual",
                Tick = 1,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mechanic_discover",
                MechanicId = "ritual",
                LabelEn = "Discovered 3 safe Ritual altars",
                LabelZh = "发现 3 座安全祭祀祭坛",
                Data = Data(
                    ("totalAltars", ModeJson.Int(3)),
                    ("tributePerAltar", ModeJson.Int(350)),
                    ("hasChaosHazard", ModeJson.Bool(false)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_delirium",
                Tick = 1,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mechanic_discover",
                MechanicId = "delirium",
                LabelEn = "Discovered Delirium mirror with low initial risk",
                LabelZh = "发现低初始风险的惊悸迷雾之镜",
                Data = Data(
                    ("fogDepthRisk", ModeJson.Int(2)),
                    ("riskPerStep", ModeJson.Int(1)),
                    ("stagePerStep", ModeJson.Int(1)),
                    ("maxStages", ModeJson.Int(5)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_abyss",
                Tick = 2,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mechanic_discover",
                MechanicId = "abyss",
                LabelEn = "Discovered Abyss fissure leading to Abyssal Depths",
                LabelZh = "发现通往深渊深处的深渊裂缝",
                Data = Data(
                    ("totalBranches", ModeJson.Int(2)),
                    ("chaseDistance", ModeJson.Int(80)),
                    ("isDepths", ModeJson.Bool(true)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_essence",
                Tick = 2,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mechanic_discover",
                MechanicId = "essence",
                LabelEn = "Discovered Tier 3 Essence monolith",
                LabelZh = "发现 3 阶精髓石碑",
                Data = Data(
                    ("essenceTier", ModeJson.Int(3)),
                    ("corrupted", ModeJson.Bool(false)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_strongbox",
                Tick = 3,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mechanic_discover",
                MechanicId = "strongbox",
                LabelEn = "Discovered Rare uncorrupted Strongbox",
                LabelZh = "发现未腐化稀有保险箱",
                Data = Data(
                    ("rarity", ModeJson.String("Rare")),
                    ("isCorrupted", ModeJson.Bool(false)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_vaal",
                Tick = 3,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mechanic_discover",
                MechanicId = "vaal",
                LabelEn = "Discovered safe Vaal side area with 2 vessels",
                LabelZh = "发现含 2 个容器的安全瓦尔侧区",
                Data = Data(("hasCurseHazard", ModeJson.Bool(false)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_clear",
                Tick = 17,
                ZoneCode = "Map_Crypt_T6",
                Kind = "mode_objective",
                TargetId = "crypt_packs",
                LabelEn = "Cleared Crypt map corridors to 90%",
                LabelZh = "清理地穴走廊至 90% 清图率",
                Data = Data(("clearPct", ModeJson.Int(90)))
            },
            new ScenarioEvent
            {
                EventId = "ev_six_zone_boss_arena",
                Tick = 19,
                ZoneCode = "Map_Crypt_BossArena",
                Kind = "zone_enter",
                LabelEn = "Entered Crypt Boss Arena (zone-local mechanic state cleared)",
                LabelZh = "进入地穴首领竞技场（清理区域内玩法临时状态）"
            },
            new ScenarioEvent
            {
                EventId = "ev_six_boss",
                Tick = 20,
                ZoneCode = "Map_Crypt_BossArena",
                Kind = "mode_boss",
                TargetId = "crypt_map_boss",
                LabelEn = "Defeated Crypt Map Boss",
                LabelZh = "击败地穴地图首领"
            }
        ]
    };

    private static OfflineScenario CreateEndgameMechanicsHazardAndExpire() => new()
    {
        Id = "endgame_mechanics_hazard_and_expire",
        NameEn = "Endgame Hazard & Expiry Gauntlet (All 8 Mechanics Filtered/Expired)",
        NameZh = "终局高危过滤与超时演练（全 8 种玩法非通关分支）",
        DescriptionEn = "Triggers setting-filtered skips, hazards, and expirations across all 8 mechanics: high-risk Expedition (risk 9), low-timer Breach (8s), Chaos Ritual, deep Delirium (risk 9), distant Abyss (180), Tier-1 Essence, corrupted Normal Strongbox, and cursed Vaal.",
        DescriptionZh = "对全部 8 种赛季玩法触发配置过滤、危险拦截或超时分支：高危炸坟（风险 9）、低剩余时间裂隙（8 秒）、混沌危险祭祀、高危迷雾（风险 9）、超距深渊（180）、1 阶精髓、腐化普通保险箱与诅咒瓦尔。",
        RecommendedModeId = "endgame",
        InitialZoneCode = "Map_VaalRuins_T8",
        DefaultSeed = 202610,
        MaxTicks = 30,
        TickStepMs = 3000,
        Events =
        [
            new ScenarioEvent
            {
                EventId = "ev_haz_expedition",
                Tick = 1,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "expedition",
                LabelEn = "Hazardous Expedition remnant site (risk=9)",
                LabelZh = "高危先祖秘藏遗址（风险=9）",
                Data = Data(
                    ("remnantRisk", ModeJson.Int(9)),
                    ("explosivesAvailable", ModeJson.Int(3)),
                    ("hasLogbook", ModeJson.Bool(true)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_breach",
                Tick = 1,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "breach",
                LabelEn = "Expiring Breach with only 8s remaining",
                LabelZh = "仅剩 8 秒倒计时的裂隙",
                Data = Data(
                    ("timeRemainingSec", ModeJson.Double(8)),
                    ("stabilityPct", ModeJson.Double(60)),
                    ("splintersPerWave", ModeJson.Int(2)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_ritual",
                Tick = 2,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "ritual",
                LabelEn = "Ritual altar with lethal chaos ground hazard",
                LabelZh = "带致命混沌地面危害的祭祀祭坛",
                Data = Data(
                    ("totalAltars", ModeJson.Int(3)),
                    ("hasChaosHazard", ModeJson.Bool(true)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_delirium",
                Tick = 2,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "delirium",
                LabelEn = "Delirium fog spiked to depth risk 9",
                LabelZh = "惊悸迷雾深度风险飙升至 9",
                Data = Data(("fogDepthRisk", ModeJson.Int(9)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_abyss",
                Tick = 3,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "abyss",
                LabelEn = "Abyss fissure spawned 180 units away",
                LabelZh = "深渊裂缝追踪距离达 180（超过阈值）",
                Data = Data(
                    ("totalBranches", ModeJson.Int(2)),
                    ("chaseDistance", ModeJson.Int(180)),
                    ("isDepths", ModeJson.Bool(false)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_essence",
                Tick = 3,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "essence",
                LabelEn = "Low-tier Essence monolith (tier=1)",
                LabelZh = "低阶精髓石碑（阶数=1）",
                Data = Data(("essenceTier", ModeJson.Int(1)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_strongbox",
                Tick = 4,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "strongbox",
                LabelEn = "Corrupted Normal Strongbox",
                LabelZh = "已腐化的普通品质保险箱",
                Data = Data(
                    ("rarity", ModeJson.String("Normal")),
                    ("isCorrupted", ModeJson.Bool(true)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_vaal",
                Tick = 4,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_discover",
                MechanicId = "vaal",
                LabelEn = "Vaal side area with lethal curse hazard",
                LabelZh = "包含致命诅咒危害的瓦尔侧区",
                Data = Data(("hasCurseHazard", ModeJson.Bool(true)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_breach_expire",
                Tick = 5,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mechanic_expire",
                MechanicId = "breach",
                LabelEn = "Low-timer Breach collapsed",
                LabelZh = "低倒计时裂隙已超时关闭"
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_clear",
                Tick = 5,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mode_objective",
                TargetId = "vaal_ruins_packs",
                LabelEn = "Cleared Vaal Ruins map packs to 86%",
                LabelZh = "清理瓦尔废墟地图至 86% 清图率",
                Data = Data(("clearPct", ModeJson.Int(86)))
            },
            new ScenarioEvent
            {
                EventId = "ev_haz_boss",
                Tick = 6,
                ZoneCode = "Map_VaalRuins_T8",
                Kind = "mode_boss",
                TargetId = "vaal_ruins_boss",
                LabelEn = "Defeated Vaal Ruins Map Boss",
                LabelZh = "击败瓦尔废墟地图首领"
            }
        ]
    };
}
