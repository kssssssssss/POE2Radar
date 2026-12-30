using System.Text.Json;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Modes;

internal static class SettingSchemaValidator
{
    public static List<FieldValidationError> ValidateDictionary(
        string fieldPrefix,
        IReadOnlyList<SettingSchema> schemas,
        IReadOnlyDictionary<string, JsonElement>? values)
    {
        var errors = new List<FieldValidationError>();
        if (values is null || values.Count == 0)
            return errors;

        var schemaByKey = schemas.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var kv in values)
        {
            var field = $"{fieldPrefix}.{kv.Key}";
            if (!schemaByKey.TryGetValue(kv.Key, out var schema))
            {
                errors.Add(new FieldValidationError(
                    field,
                    "unknown_setting",
                    $"Unknown setting '{kv.Key}'.",
                    $"未知配置项 '{kv.Key}'。"));
                continue;
            }

            ValidateValue(field, schema, kv.Value, errors);
        }

        return errors;
    }

    private static void ValidateValue(
        string field,
        SettingSchema schema,
        JsonElement value,
        List<FieldValidationError> errors)
    {
        switch (schema.Kind)
        {
            case SettingValueKind.Bool:
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "invalid_type",
                        $"Setting '{schema.Key}' must be a boolean.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）必须为布尔值。"));
                }
                break;

            case SettingValueKind.Int:
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var intVal))
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "invalid_type",
                        $"Setting '{schema.Key}' must be an integer.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）必须为整数。"));
                    return;
                }

                if (schema.Min.HasValue && intVal < schema.Min.Value)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "out_of_range",
                        $"Setting '{schema.Key}' must be >= {schema.Min.Value} (got {intVal}).",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）不能小于 {schema.Min.Value}（当前为 {intVal}）。"));
                }
                else if (schema.Max.HasValue && intVal > schema.Max.Value)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "out_of_range",
                        $"Setting '{schema.Key}' must be <= {schema.Max.Value} (got {intVal}).",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）不能大于 {schema.Max.Value}（当前为 {intVal}）。"));
                }
                break;

            case SettingValueKind.Double:
                if (value.ValueKind != JsonValueKind.Number
                    || !value.TryGetDouble(out var dblVal)
                    || double.IsNaN(dblVal)
                    || double.IsInfinity(dblVal))
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "invalid_type",
                        $"Setting '{schema.Key}' must be a finite number.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）必须为有效数值。"));
                    return;
                }

                if (schema.Min.HasValue && dblVal < schema.Min.Value)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "out_of_range",
                        $"Setting '{schema.Key}' must be >= {schema.Min.Value} (got {dblVal}).",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）不能小于 {schema.Min.Value}（当前为 {dblVal}）。"));
                }
                else if (schema.Max.HasValue && dblVal > schema.Max.Value)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "out_of_range",
                        $"Setting '{schema.Key}' must be <= {schema.Max.Value} (got {dblVal}).",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）不能大于 {schema.Max.Value}（当前为 {dblVal}）。"));
                }
                break;

            case SettingValueKind.Enum:
                if (value.ValueKind != JsonValueKind.String)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "invalid_type",
                        $"Setting '{schema.Key}' must be a string enum option.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）必须为枚举字符串。"));
                    return;
                }

                var enumText = value.GetString() ?? "";
                if (schema.Options is null || !schema.Options.Any(o => string.Equals(o.Value, enumText, StringComparison.OrdinalIgnoreCase)))
                {
                    var allowed = schema.Options is null
                        ? ""
                        : string.Join(", ", schema.Options.Select(o => o.Value));
                    errors.Add(new FieldValidationError(
                        field,
                        "invalid_enum",
                        $"Setting '{schema.Key}' value '{enumText}' is invalid. Allowed: [{allowed}].",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）的值 '{enumText}' 无效，允许值：[{allowed}]。"));
                }
                break;

            case SettingValueKind.String:
                if (value.ValueKind != JsonValueKind.String)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "invalid_type",
                        $"Setting '{schema.Key}' must be a string.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）必须为字符串。"));
                    return;
                }

                var strVal = value.GetString() ?? "";
                if (string.IsNullOrWhiteSpace(strVal))
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "required",
                        $"Setting '{schema.Key}' cannot be empty.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）不能为空。"));
                    return;
                }

                if (strVal.Length > 80)
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "max_length",
                        $"Setting '{schema.Key}' must be at most 80 characters.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）长度不能超过 80 个字符。"));
                }

                if (ModeJson.ContainsForbiddenExecutableCode(strVal))
                {
                    errors.Add(new FieldValidationError(
                        field,
                        "forbidden_code_pattern",
                        $"Setting '{schema.Key}' contains forbidden executable code patterns.",
                        $"配置项 '{schema.LabelZh}'（{schema.Key}）包含禁止的可执行代码片段。"));
                }
                break;
        }
    }
}

public static class ModeRegistry
{
    private static readonly IReadOnlyList<CampaignProfileCatalogEntry> _campaignProfiles =
    [
        new CampaignProfileCatalogEntry(
            Id: "act1_clearfell",
            NameEn: "Act 1 Clearfell Route",
            NameZh: "第一章清林路线",
            CoveredZones: ["G1_town", "G1_2"],
            NoteEn: "Offline campaign profile ONLY covers the explicitly listed zones (G1_town, G1_2). Any other zone is treated as uncovered; all 6 acts are NOT claimed as live-verified.",
            NoteZh: "离线剧情方案仅覆盖明确列出的区域（G1_town、G1_2）。其余未知区域将标记为未覆盖，不宣称全六章已实机验证。"),
        new CampaignProfileCatalogEntry(
            Id: "act1_act2_route",
            NameEn: "Act 1 - Act 2 Covered Route",
            NameZh: "第一章至第二章覆盖路线",
            CoveredZones: ["G1_town", "G1_2", "G1_3", "G1_4", "G1_15", "G2_town", "G2_1"],
            NoteEn: "Offline campaign profile ONLY covers the explicitly listed Act 1 - Act 2 zones (G1_town, G1_2, G1_3, G1_4, G1_15, G2_town, G2_1). Zones outside this list are marked as uncovered; all 6 acts are NOT claimed as live-verified.",
            NoteZh: "离线剧情方案仅覆盖明确列出的第一至二章区域（G1_town、G1_2、G1_3、G1_4、G1_15、G2_town、G2_1）。列表之外的未知区域将标记为未覆盖，不宣称全六章已实机验证。"),
        new CampaignProfileCatalogEntry(
            Id: "act2_formal_route",
            NameEn: "Act 2 Formal Route",
            NameZh: "第二章正式版路线",
            CoveredZones:
            [
                "G2_1", "G2_town", "G2_10_1", "G2_10_2", "G2_2", "G2_3",
                "G2_4_1", "G2_4_2", "G2_4_3", "G2_5_1", "G2_5_2", "G2_6", "G2_7",
                "G2_8", "G2_9_1", "G2_9_2", "G2_12", "G2_13", "G3_1"
            ],
            NoteEn: "Formal Act 2 campaign route covering all 19 live-verified Act 2 zones through the Act 3 Sandswept Marsh arrival. Zones outside this list are marked as uncovered.",
            NoteZh: "第二章正式版剧情路线，覆盖全部 19 个已实机验证的第二章区域直至抵达第三章风沙沼泽。列表之外的未知区域将标记为未覆盖。")
    ];

    private static readonly IReadOnlyDictionary<string, CampaignProfileCatalogEntry> _campaignProfileMap =
        _campaignProfiles.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyList<ModeDefinition> _modes =
    [
        new ModeDefinition(
            Id: "campaign",
            NameEn: "Campaign",
            NameZh: "剧情",
            DescriptionEn: "Progress through covered campaign route zones, complete zone objectives, and halt safely on uncovered zones when configured.",
            DescriptionZh: "沿已覆盖的剧情路线推进区域目标，并在配置开启时遇到未覆盖未知区域安全停止。",
            CompletionRuleEn: "Complete all covered route objectives without hitting an uncovered zone stop or exceeding maxZoneTicks.",
            CompletionRuleZh: "完成所选剧情路线内的区域目标，且不触发未知区域拦截或单区耗时超时。",
            Settings:
            [
                new SettingSchema(
                    Key: "campaignProfileId",
                    LabelEn: "Campaign Route Profile",
                    LabelZh: "剧情路线方案",
                    DescriptionEn: "Selects which offline covered zone route is active (only explicitly listed zones are covered).",
                    DescriptionZh: "选择离线剧情覆盖路线（仅明确列出的区域受覆盖，未知区域将标记为未覆盖）。",
                    Kind: SettingValueKind.Enum,
                    DefaultValue: ModeJson.String("act1_clearfell"),
                    Options:
                    [
                        new SettingOption("act1_clearfell", "Act 1 Clearfell Route", "第一章清林路线"),
                        new SettingOption("act1_act2_route", "Act 1 - Act 2 Covered Route", "第一章至第二章覆盖路线"),
                        new SettingOption("act2_formal_route", "Act 2 Formal Route", "第二章正式版路线")
                    ]),
                new SettingSchema(
                    Key: "allowOptionalMechanics",
                    LabelEn: "Allow Optional Mechanics",
                    LabelZh: "允许可选赛季玩法",
                    DescriptionEn: "Whether compatible enabled league mechanics may execute during campaign progression.",
                    DescriptionZh: "推进剧情期间是否允许执行已启用的兼容赛季玩法。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(false)),
                new SettingSchema(
                    Key: "stopOnUnknownZone",
                    LabelEn: "Stop on Unknown Zone",
                    LabelZh: "未知区域自动停止",
                    DescriptionEn: "Stop with BlockedUnknownZone status if entering a zone outside the selected campaign profile's covered list.",
                    DescriptionZh: "进入所选剧情路线覆盖列表之外的区域时立即以未知区域拦截状态停止。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "maxZoneTicks",
                    LabelEn: "Max Zone Ticks",
                    LabelZh: "单区域最大 Tick 数",
                    DescriptionEn: "Maximum virtual ticks allowed per zone before timing out.",
                    DescriptionZh: "单个区域允许消耗的最大虚拟 Tick 数，超时则终止。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(40),
                    Min: 5,
                    Max: 200)
            ]),
        new ModeDefinition(
            Id: "endgame",
            NameEn: "Endgame",
            NameZh: "终局",
            DescriptionEn: "Clear atlas maps to the target percentage, defeat the map boss when required, and orchestrate enabled league mechanics by priority.",
            DescriptionZh: "刷图达成目标清图率，按配置击杀地图首领，并按优先级调度已启用的赛季玩法。",
            CompletionRuleEn: "Reach minMapClearPct, defeat map boss if bossRequired=true, and satisfy enabled mechanics when requireAllEnabledMechanics=true.",
            CompletionRuleZh: "达到最低清图率，若开启首领要求则击杀地图首领，若开启全玩法要求则完成全部已启用玩法。",
            Settings:
            [
                new SettingSchema(
                    Key: "minMapClearPct",
                    LabelEn: "Minimum Map Clear %",
                    LabelZh: "最低清图率 (%)",
                    DescriptionEn: "Required map clear percentage to mark map clear objective completed.",
                    DescriptionZh: "判定地图清理目标完成的最低清图百分比。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(80),
                    Min: 20,
                    Max: 100),
                new SettingSchema(
                    Key: "bossRequired",
                    LabelEn: "Map Boss Required",
                    LabelZh: "必须击杀地图首领",
                    DescriptionEn: "Whether defeating the map boss is required for endgame completion.",
                    DescriptionZh: "终局刷图完成前是否必须击杀地图首领。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "requireAllEnabledMechanics",
                    LabelEn: "Require All Enabled Mechanics",
                    LabelZh: "要求完成全部已启用玩法",
                    DescriptionEn: "When enabled, every encountered and enabled mechanic must complete for the run to succeed.",
                    DescriptionZh: "开启后，地图内遇到的所有已启用玩法都必须完成才算终局成功。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(false)),
                new SettingSchema(
                    Key: "maxMapTicks",
                    LabelEn: "Max Map Ticks",
                    LabelZh: "单图最大 Tick 数",
                    DescriptionEn: "Maximum virtual ticks allowed for a single map run.",
                    DescriptionZh: "单次终局刷图允许的最大虚拟 Tick 数。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(60),
                    Min: 10,
                    Max: 300)
            ]),
        new ModeDefinition(
            Id: "ascendancy",
            NameEn: "Ascendancy",
            NameZh: "升华",
            DescriptionEn: "Execute Trial of the Sekhemas or Trial of Chaos rooms while protecting honour/survival thresholds and clearing the trial boss stage.",
            DescriptionZh: "推进塞赫玛试炼或混沌试炼房间，控制荣誉损耗上限并完成最终试炼首领阶段。",
            CompletionRuleEn: "Clear requiredRooms, keep honour loss <= maxHonourLossPct, and defeat trial boss when bossStageRequired=true.",
            CompletionRuleZh: "通关指定数量试炼房间，荣誉损耗不超过上限，且在开启首领阶段要求时击败试炼首领。",
            Settings:
            [
                new SettingSchema(
                    Key: "trialType",
                    LabelEn: "Trial Type",
                    LabelZh: "试炼类型",
                    DescriptionEn: "Selects Trial of the Sekhemas or Trial of Chaos rule profile.",
                    DescriptionZh: "选择塞赫玛试炼或混沌试炼规则。",
                    Kind: SettingValueKind.Enum,
                    DefaultValue: ModeJson.String("sekhemas"),
                    Options:
                    [
                        new SettingOption("sekhemas", "Trial of the Sekhemas", "塞赫玛试炼"),
                        new SettingOption("chaos", "Trial of Chaos", "混沌试炼")
                    ]),
                new SettingSchema(
                    Key: "requiredRooms",
                    LabelEn: "Required Rooms",
                    LabelZh: "目标试炼房间数",
                    DescriptionEn: "Number of trial rooms required before completing the trial.",
                    DescriptionZh: "完成本次升华试炼所需通关的房间数。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(3),
                    Min: 1,
                    Max: 10),
                new SettingSchema(
                    Key: "maxHonourLossPct",
                    LabelEn: "Max Honour Loss %",
                    LabelZh: "最大荣誉损耗 (%)",
                    DescriptionEn: "Abort/fail trial if cumulative honour loss exceeds this percentage.",
                    DescriptionZh: "累计荣誉损耗超过此百分比时判定试炼失败并终止。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(70),
                    Min: 10,
                    Max: 100),
                new SettingSchema(
                    Key: "bossStageRequired",
                    LabelEn: "Boss Stage Required",
                    LabelZh: "必须通过首领阶段",
                    DescriptionEn: "Whether defeating the final trial boss is required for ascendancy completion.",
                    DescriptionZh: "是否必须击败试炼最终首领才判定升华完成。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "autoPlaceRelics",
                    LabelEn: "Auto-Place Relics",
                    LabelZh: "自动摆放圣物",
                    DescriptionEn: "Automatically insert available Sanctum Relics into the Relic Altar before starting.",
                    DescriptionZh: "开启丝克玛试炼前自动将背包中的圣物放入圣物祭坛格子。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "preferHonourRestoreFountains",
                    LabelEn: "Prefer Honour Fountains",
                    LabelZh: "优先选择荣誉恢复喷泉",
                    DescriptionEn: "Prioritize Sacred Water and Honour restoration fountains in exit chambers.",
                    DescriptionZh: "在试炼出口室优先领取圣水与荣誉恢复喷泉，避开诅咒祭坛。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "retryOnHonourFailure",
                    LabelEn: "Retry on Honour Failure",
                    LabelZh: "荣誉归零自动重开",
                    DescriptionEn: "When Honour reaches 0 (UiRoot[92]), respawn at G2_13 lobby, reclaim Balbala's Barya, and retry.",
                    DescriptionZh: "荣誉归零弹出失败界面（UiRoot[92]）时自动回大厅向芭芭拉补领巨灵之币重开。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "targetAscendancy",
                    LabelEn: "Target Ascendancy",
                    LabelZh: "目标升华职业",
                    DescriptionEn: "Ascendancy class selected at the Altar of Ascendancy after defeating Rattlecage.",
                    DescriptionZh: "击败一阶段首领拉特尔凯奇后在升华祭坛选择的目标升华职业。",
                    Kind: SettingValueKind.String,
                    DefaultValue: ModeJson.String("Infernalist"))
            ]),
        new ModeDefinition(
            Id: "boss",
            NameEn: "Boss",
            NameZh: "首领",
            DescriptionEn: "Dedicated boss encounter execution tracking target boss ID, phase transitions, death budget, and enrage timeout.",
            DescriptionZh: "专注首领战执行，追踪目标首领、阶段转换、死亡次数上限与狂暴超时。",
            CompletionRuleEn: "Defeat targetBossId across required phases within maxDeaths and enrageTimeoutTicks.",
            CompletionRuleZh: "在死亡次数上限与狂暴超时前击败目标首领并完成所需阶段。",
            Settings:
            [
                new SettingSchema(
                    Key: "targetBossId",
                    LabelEn: "Target Boss ID",
                    LabelZh: "目标首领 ID",
                    DescriptionEn: "Identifier of the boss encounter to track and defeat.",
                    DescriptionZh: "需要追踪并击败的目标首领标识符。",
                    Kind: SettingValueKind.String,
                    DefaultValue: ModeJson.String("count_geonor")),
                new SettingSchema(
                    Key: "requireAllPhases",
                    LabelEn: "Require All Phases",
                    LabelZh: "要求完成全部阶段",
                    DescriptionEn: "Require every boss phase event to complete before counting victory.",
                    DescriptionZh: "要求依次完成首领全部阶段事件后才判定胜利。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "maxDeaths",
                    LabelEn: "Max Deaths",
                    LabelZh: "最大允许死亡次数",
                    DescriptionEn: "Fail the boss run if deaths exceed this budget.",
                    DescriptionZh: "死亡次数超过该上限时判定首领战失败。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(1),
                    Min: 0,
                    Max: 6),
                new SettingSchema(
                    Key: "enrageTimeoutTicks",
                    LabelEn: "Enrage Timeout Ticks",
                    LabelZh: "狂暴超时 Tick 数",
                    DescriptionEn: "Maximum ticks before enrage timeout ends the encounter.",
                    DescriptionZh: "触发狂暴超时并结束首领战前的最大 Tick 数。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(40),
                    Min: 5,
                    Max: 120)
            ])
    ];

    private static readonly IReadOnlyDictionary<string, ModeDefinition> _modeMap =
        _modes.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ModeDefinition> All => _modes;

    public static IReadOnlyList<CampaignProfileCatalogEntry> CampaignProfiles => _campaignProfiles;

    public static ModeDefinition? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _modeMap.TryGetValue(id.Trim(), out var def) ? def : null;
    }

    public static CampaignProfileCatalogEntry? GetCampaignProfile(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _campaignProfileMap.TryGetValue(id.Trim(), out var entry) ? entry : null;
    }

    public static Dictionary<string, JsonElement> GetDefaultSettings(string modeId)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var mode = Get(modeId);
        if (mode is null)
            return result;

        foreach (var schema in mode.Settings)
            result[schema.Key] = schema.DefaultValue.Clone();

        return result;
    }

    public static List<FieldValidationError> ValidateModeSettings(
        string? modeId,
        IReadOnlyDictionary<string, JsonElement>? settings)
    {
        var mode = Get(modeId);
        if (mode is null)
        {
            return
            [
                new FieldValidationError(
                    "modeId",
                    "unknown_mode",
                    $"Unknown mode '{modeId}'.",
                    $"未知模式 '{modeId}'。")
            ];
        }

        return SettingSchemaValidator.ValidateDictionary("modeSettings", mode.Settings, settings);
    }
}

public static class MechanicRegistry
{
    private static readonly IReadOnlyList<MechanicDefinition> _mechanics =
    [
        new MechanicDefinition(
            Id: "expedition",
            NameEn: "Expedition",
            NameZh: "先祖秘藏（炸坟）",
            Aliases: ["炸坟", "先祖秘藏", "expedition", "logbook"],
            DescriptionEn: "Place explosives across excavation remnants and runic markers while filtering hazardous remnant mods.",
            DescriptionZh: "在先祖秘藏遗址布设炸药，过滤高危遗物词缀并优先爆破日志目标。",
            MappedLeagueMechanic: Poe2Live.LeagueMechanic.Expedition,
            IsSimulatedLocalRule: false,
            SimulationRuleNoteEn: "Mapped to Poe2Live.LeagueMechanic.Expedition; executed offline via deterministic scenario events.",
            SimulationRuleNoteZh: "已映射到 Poe2Live.LeagueMechanic.Expedition；离线运行由确定性场景事件驱动。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 80,
            Settings:
            [
                new SettingSchema(
                    Key: "maxRemnantRisk",
                    LabelEn: "Max Remnant Risk",
                    LabelZh: "最大遗物风险等级",
                    DescriptionEn: "Skip blast sites whose remnant risk score exceeds this threshold.",
                    DescriptionZh: "当遗址遗物风险分超过该阈值时跳过爆破。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(6),
                    Min: 1,
                    Max: 10),
                new SettingSchema(
                    Key: "prioritizeLogbooks",
                    LabelEn: "Prioritize Logbooks",
                    LabelZh: "优先日志目标",
                    DescriptionEn: "Prioritize excavation blast targets that drop Expedition Logbooks.",
                    DescriptionZh: "优先选择可掉落先祖秘藏日志的爆破点。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "minExplosivesToCommit",
                    LabelEn: "Min Explosives to Commit",
                    LabelZh: "最低投入炸药数",
                    DescriptionEn: "Skip the site if fewer explosives than this threshold are available.",
                    DescriptionZh: "可用炸药数量低于该值时跳过本次炸坟。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(2),
                    Min: 1,
                    Max: 5)
            ]),
        new MechanicDefinition(
            Id: "breach",
            NameEn: "Breach",
            NameZh: "裂隙",
            Aliases: ["裂隙", "breach"],
            DescriptionEn: "Expand Breach encounters to farm splinters while watching remaining timer and stability.",
            DescriptionZh: "激活裂隙收集裂隙碎片，并监控剩余时间与裂隙稳定度。",
            MappedLeagueMechanic: Poe2Live.LeagueMechanic.Breach,
            IsSimulatedLocalRule: false,
            SimulationRuleNoteEn: "Mapped to Poe2Live.LeagueMechanic.Breach; executed offline via deterministic scenario events.",
            SimulationRuleNoteZh: "已映射到 Poe2Live.LeagueMechanic.Breach；离线运行由确定性场景事件驱动。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 70,
            Settings:
            [
                new SettingSchema(
                    Key: "minTimeRemainingSec",
                    LabelEn: "Min Time Remaining (sec)",
                    LabelZh: "最低剩余时间（秒）",
                    DescriptionEn: "Skip or abort Breach if remaining timer drops below this threshold.",
                    DescriptionZh: "裂隙剩余时间低于该阈值时跳过或提前中止。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(15),
                    Min: 5,
                    Max: 60),
                new SettingSchema(
                    Key: "targetSplinterThreshold",
                    LabelEn: "Target Splinter Threshold",
                    LabelZh: "目标碎片数量",
                    DescriptionEn: "Target splinter count to consider the Breach fully cleared.",
                    DescriptionZh: "判定裂隙达成完整收益目标所需的碎片数。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(10),
                    Min: 1,
                    Max: 50),
                new SettingSchema(
                    Key: "abortOnLowStability",
                    LabelEn: "Abort on Low Stability",
                    LabelZh: "低稳定度提前退出",
                    DescriptionEn: "Close early when Breach stability drops below 25%.",
                    DescriptionZh: "裂隙稳定度低于 25% 时提前结束以防超时失败。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true))
            ]),
        new MechanicDefinition(
            Id: "ritual",
            NameEn: "Ritual",
            NameZh: "祭祀",
            Aliases: ["祭祀", "ritual"],
            DescriptionEn: "Activate Ritual altars in sequence, accumulate tribute, and defer high-value rewards.",
            DescriptionZh: "依次激活祭祀祭坛、累计贡品并延后高价值奖励。",
            MappedLeagueMechanic: Poe2Live.LeagueMechanic.Ritual,
            IsSimulatedLocalRule: false,
            SimulationRuleNoteEn: "Mapped to Poe2Live.LeagueMechanic.Ritual; executed offline via deterministic scenario events.",
            SimulationRuleNoteZh: "已映射到 Poe2Live.LeagueMechanic.Ritual；离线运行由确定性场景事件驱动。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 65,
            Settings:
            [
                new SettingSchema(
                    Key: "maxAltarsToRun",
                    LabelEn: "Max Altars to Run",
                    LabelZh: "最多执行祭坛数",
                    DescriptionEn: "Stop running additional Ritual altars once this count is completed.",
                    DescriptionZh: "完成指定数量祭祀祭坛后停止后续祭坛。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(3),
                    Min: 1,
                    Max: 4),
                new SettingSchema(
                    Key: "minTributeForDefer",
                    LabelEn: "Min Tribute for Defer",
                    LabelZh: "延后奖励最低贡品",
                    DescriptionEn: "Defer reward items when accumulated tribute meets this threshold.",
                    DescriptionZh: "累计贡品达到该值时执行奖励延后操作。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(800),
                    Min: 100,
                    Max: 5000),
                new SettingSchema(
                    Key: "skipChaosHazard",
                    LabelEn: "Skip Chaos Hazard",
                    LabelZh: "跳过混沌危险祭坛",
                    DescriptionEn: "Skip altars flagged with lethal chaos ground hazards.",
                    DescriptionZh: "检测到混沌危险词缀或地面危害时跳过该祭坛。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true))
            ]),
        new MechanicDefinition(
            Id: "delirium",
            NameEn: "Delirium",
            NameZh: "惊悸迷雾",
            Aliases: ["迷雾", "惊悸迷雾", "delirium"],
            DescriptionEn: "Push through Delirium mirror fog to build reward stages while bounding fog depth risk.",
            DescriptionZh: "推进惊悸迷雾累积奖励层数，同时控制迷雾深度风险。",
            MappedLeagueMechanic: Poe2Live.LeagueMechanic.Delirium,
            IsSimulatedLocalRule: false,
            SimulationRuleNoteEn: "Mapped to Poe2Live.LeagueMechanic.Delirium; compatible with Endgame mode and executed via deterministic scenario events.",
            SimulationRuleNoteZh: "已映射到 Poe2Live.LeagueMechanic.Delirium；仅兼容终局模式，离线运行由确定性场景事件驱动。",
            CompatibleModeIds: ["endgame"],
            DefaultPriority: 60,
            Settings:
            [
                new SettingSchema(
                    Key: "targetRewardStage",
                    LabelEn: "Target Reward Stage",
                    LabelZh: "目标奖励层数",
                    DescriptionEn: "Target Delirium reward bar stage to reach.",
                    DescriptionZh: "惊悸迷雾期望达成的奖励条层数。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(4),
                    Min: 1,
                    Max: 10),
                new SettingSchema(
                    Key: "maxFogDepthRisk",
                    LabelEn: "Max Fog Depth Risk",
                    LabelZh: "最大迷雾深度风险",
                    DescriptionEn: "End Delirium fog early if depth risk exceeds this threshold.",
                    DescriptionZh: "迷雾深度风险超过该阈值时主动结束迷雾。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(7),
                    Min: 1,
                    Max: 10),
                new SettingSchema(
                    Key: "endEarlyAtTarget",
                    LabelEn: "End Early at Target",
                    LabelZh: "达标后立即结束",
                    DescriptionEn: "End the Delirium mirror immediately once targetRewardStage is reached.",
                    DescriptionZh: "达到目标奖励层数后立即结束迷雾锁定收益。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(false))
            ]),
        new MechanicDefinition(
            Id: "abyss",
            NameEn: "Abyss",
            NameZh: "深渊",
            Aliases: ["深渊", "abyss"],
            DescriptionEn: "Chase Abyss fissure branches within distance limits and optionally enter Abyssal Depths.",
            DescriptionZh: "在距离限制内追踪深渊裂缝分支，并按配置决定是否进入深渊深处。",
            MappedLeagueMechanic: Poe2Live.LeagueMechanic.Abyss,
            IsSimulatedLocalRule: false,
            SimulationRuleNoteEn: "Mapped to Poe2Live.LeagueMechanic.Abyss; executed offline via deterministic scenario events.",
            SimulationRuleNoteZh: "已映射到 Poe2Live.LeagueMechanic.Abyss；离线运行由确定性场景事件驱动。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 55,
            Settings:
            [
                new SettingSchema(
                    Key: "maxBranches",
                    LabelEn: "Max Branches",
                    LabelZh: "最大追踪分支数",
                    DescriptionEn: "Stop chasing Abyss fissures after this number of branches.",
                    DescriptionZh: "追踪达到指定裂缝分支数量后停止继续追击。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(3),
                    Min: 1,
                    Max: 4),
                new SettingSchema(
                    Key: "enterAbyssalDepths",
                    LabelEn: "Enter Abyssal Depths",
                    LabelZh: "进入深渊深处",
                    DescriptionEn: "Enter Abyssal Depths when the fissure spawns a depths portal.",
                    DescriptionZh: "深渊生成深处入口时是否进入挑战。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "maxChaseDistance",
                    LabelEn: "Max Chase Distance",
                    LabelZh: "最大追踪距离",
                    DescriptionEn: "Skip an Abyss branch if chase distance exceeds this limit.",
                    DescriptionZh: "裂缝追踪距离超过此上限时跳过该分支。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(120),
                    Min: 30,
                    Max: 250)
            ]),
        new MechanicDefinition(
            Id: "essence",
            NameEn: "Essence",
            NameZh: "精髓",
            Aliases: ["精髓", "essence"],
            DescriptionEn: "Evaluate trapped Essence monolith tiers, optional Vaal corruption, and high-tier danger cutoffs.",
            DescriptionZh: "评估精髓石碑阶数，按配置决定是否使用瓦尔腐化以及跳过高危高阶石碑。",
            MappedLeagueMechanic: null,
            IsSimulatedLocalRule: true,
            SimulationRuleNoteEn: "Poe2Live.LeagueMechanic has no dedicated Essence enum (only RadarSettings icon style); executed via local simulated event rules.",
            SimulationRuleNoteZh: "Poe2Live.LeagueMechanic 暂无独立 Essence 枚举（仅 RadarSettings 有图标样式），本项以本地模拟事件规则执行。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 50,
            Settings:
            [
                new SettingSchema(
                    Key: "minEssenceTier",
                    LabelEn: "Min Essence Tier",
                    LabelZh: "最低精髓阶数",
                    DescriptionEn: "Skip monoliths whose essence tier is below this threshold.",
                    DescriptionZh: "精髓阶数低于该阈值时跳过不释放。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(2),
                    Min: 1,
                    Max: 6),
                new SettingSchema(
                    Key: "useVaalCorruption",
                    LabelEn: "Use Vaal Corruption",
                    LabelZh: "使用瓦尔腐化",
                    DescriptionEn: "Corrupt eligible Essence monoliths before releasing them.",
                    DescriptionZh: "释放前对符合条件的精髓石碑使用瓦尔腐化。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(false)),
                new SettingSchema(
                    Key: "skipHighTierThreshold",
                    LabelEn: "Skip High-Tier Threshold",
                    LabelZh: "高危阶数跳过阈值",
                    DescriptionEn: "Skip overly dangerous Essence monoliths at or above this tier.",
                    DescriptionZh: "精髓阶数达到或超过此高危阈值时跳过。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(6),
                    Min: 2,
                    Max: 8)
            ]),
        new MechanicDefinition(
            Id: "strongbox",
            NameEn: "Strongbox",
            NameZh: "保险箱",
            Aliases: ["保险箱", "strongbox"],
            DescriptionEn: "Filter Strongboxes by rarity and corruption state, with optional currency rolling before opening.",
            DescriptionZh: "按稀有度与腐化状态筛选保险箱，并支持开启前洗词缀配置。",
            MappedLeagueMechanic: null,
            IsSimulatedLocalRule: true,
            SimulationRuleNoteEn: "Poe2Live.LeagueMechanic has no dedicated Strongbox enum (only RadarSettings icon style); executed via local simulated event rules.",
            SimulationRuleNoteZh: "Poe2Live.LeagueMechanic 暂无独立 Strongbox 枚举（仅 RadarSettings 有图标样式），本项以本地模拟事件规则执行。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 45,
            Settings:
            [
                new SettingSchema(
                    Key: "minRarity",
                    LabelEn: "Min Rarity",
                    LabelZh: "最低稀有度",
                    DescriptionEn: "Skip Strongboxes below this rarity tier.",
                    DescriptionZh: "跳过低于此稀有度等级的保险箱。",
                    Kind: SettingValueKind.Enum,
                    DefaultValue: ModeJson.String("Magic"),
                    Options:
                    [
                        new SettingOption("Normal", "Normal", "普通"),
                        new SettingOption("Magic", "Magic", "魔法"),
                        new SettingOption("Rare", "Rare", "稀有"),
                        new SettingOption("Unique", "Unique", "暗金")
                    ]),
                new SettingSchema(
                    Key: "rollCurrency",
                    LabelEn: "Roll Currency",
                    LabelZh: "开启前洗词缀",
                    DescriptionEn: "Upgrade normal/magic Strongboxes with currency before opening.",
                    DescriptionZh: "开启前使用通货升级普通/魔法保险箱。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(false)),
                new SettingSchema(
                    Key: "skipCorrupted",
                    LabelEn: "Skip Corrupted",
                    LabelZh: "跳过已腐化保险箱",
                    DescriptionEn: "Skip Strongboxes that are already corrupted.",
                    DescriptionZh: "遇到已腐化的保险箱时跳过不开启。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(false))
            ]),
        new MechanicDefinition(
            Id: "vaal",
            NameEn: "Vaal",
            NameZh: "瓦尔",
            Aliases: ["瓦尔", "vaal"],
            DescriptionEn: "Handle discovered Vaal side areas and vessels while aborting on lethal curse hazards when configured.",
            DescriptionZh: "处理发现的瓦尔侧区与瓦尔容器目标，并在配置开启时遇到致命诅咒风险及时撤退。",
            MappedLeagueMechanic: null,
            IsSimulatedLocalRule: true,
            SimulationRuleNoteEn: "Poe2Live.LeagueMechanic has no dedicated Vaal mechanic enum; executed via local simulated event rules.",
            SimulationRuleNoteZh: "Poe2Live.LeagueMechanic 暂无独立 Vaal 玩法枚举，本项以本地模拟事件规则执行。",
            CompatibleModeIds: ["endgame", "campaign"],
            DefaultPriority: 40,
            Settings:
            [
                new SettingSchema(
                    Key: "enterSideArea",
                    LabelEn: "Enter Side Area",
                    LabelZh: "进入瓦尔侧区",
                    DescriptionEn: "Enter discovered Vaal side areas or vessel rooms.",
                    DescriptionZh: "发现瓦尔侧区或容器房时是否进入清理。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true)),
                new SettingSchema(
                    Key: "targetVesselCount",
                    LabelEn: "Target Vessel Count",
                    LabelZh: "目标瓦尔容器数",
                    DescriptionEn: "Target number of Vaal vessels/objectives to clear.",
                    DescriptionZh: "需要清理的目标瓦尔容器或子目标数量。",
                    Kind: SettingValueKind.Int,
                    DefaultValue: ModeJson.Int(2),
                    Min: 1,
                    Max: 5),
                new SettingSchema(
                    Key: "abortOnCurseHazard",
                    LabelEn: "Abort on Curse Hazard",
                    LabelZh: "诅咒危险自动中止",
                    DescriptionEn: "Abort the Vaal side area when a lethal curse hazard triggers.",
                    DescriptionZh: "触发致命瓦尔诅咒危害时立即中止并撤出。",
                    Kind: SettingValueKind.Bool,
                    DefaultValue: ModeJson.Bool(true))
            ])
    ];

    private static readonly IReadOnlyDictionary<string, MechanicDefinition> _mechanicMap =
        _mechanics.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<MechanicDefinition> All => _mechanics;

    public static MechanicDefinition? Get(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _mechanicMap.TryGetValue(id.Trim(), out var def) ? def : null;
    }

    public static MechanicDefinition? FindByAlias(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias))
            return null;

        var trimmed = alias.Trim();
        if (_mechanicMap.TryGetValue(trimmed, out var exact))
            return exact;

        foreach (var mechanic in _mechanics)
        {
            if (string.Equals(mechanic.NameEn, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(mechanic.NameZh, trimmed, StringComparison.OrdinalIgnoreCase)
                || mechanic.Aliases.Any(a => string.Equals(a, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                return mechanic;
            }
        }

        return null;
    }

    public static Dictionary<string, JsonElement> GetDefaultSettings(string mechanicId)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var mechanic = Get(mechanicId);
        if (mechanic is null)
            return result;

        foreach (var schema in mechanic.Settings)
            result[schema.Key] = schema.DefaultValue.Clone();

        return result;
    }

    public static List<FieldValidationError> ValidateMechanicConfig(string? modeId, RunMechanicConfig? config)
    {
        var errors = new List<FieldValidationError>();
        if (config is null)
        {
            errors.Add(new FieldValidationError(
                "mechanics",
                "null_mechanic",
                "Mechanic configuration entry cannot be null.",
                "玩法配置项不能为空。"));
            return errors;
        }

        var id = config.Id?.Trim() ?? "";
        var def = Get(id);
        if (def is null)
        {
            errors.Add(new FieldValidationError(
                $"mechanics[{id}].id",
                "unknown_mechanic",
                $"Unknown mechanic '{id}'.",
                $"未知玩法 '{id}'。"));
            return errors;
        }

        if (config.Priority < 0 || config.Priority > 1000)
        {
            errors.Add(new FieldValidationError(
                $"mechanics[{def.Id}].priority",
                "out_of_range",
                $"Mechanic '{def.Id}' priority must be between 0 and 1000 (got {config.Priority}).",
                $"玩法 '{def.NameZh}'（{def.Id}）优先级必须在 0 到 1000 之间（当前为 {config.Priority}）。"));
        }

        if (config.Enabled && !string.IsNullOrWhiteSpace(modeId))
        {
            var normalizedMode = modeId.Trim();
            var modeDef = ModeRegistry.Get(normalizedMode);
            if (modeDef is not null && !def.CompatibleModeIds.Any(m => string.Equals(m, modeDef.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var allowedModes = string.Join(", ", def.CompatibleModeIds);
                errors.Add(new FieldValidationError(
                    $"mechanics[{def.Id}].enabled",
                    "incompatible_mode",
                    $"Mechanic '{def.NameEn}' ({def.Id}) cannot be enabled in mode '{modeDef.NameEn}' ({modeDef.Id}). Compatible modes: [{allowedModes}].",
                    $"玩法 '{def.NameZh}'（{def.Id}）不能在 '{modeDef.NameZh}'（{modeDef.Id}）模式下启用。兼容模式：[{allowedModes}]。"));
            }
        }

        errors.AddRange(SettingSchemaValidator.ValidateDictionary(
            $"mechanics[{def.Id}].settings",
            def.Settings,
            config.Settings));

        return errors;
    }
}
