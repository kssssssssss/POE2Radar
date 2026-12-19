# POE2Radar 构筑引擎文档（BuildEngine）

本文档介绍 `POE2Radar.Core.BuildEngine` 模块的设计理念、架构拆分、JSON 流派配置格式（Build Profile Schema）、零代码新增职业/流派指南、旧版 `配点助手.html`（`deadeye-plan.json`）导入导出格式，以及本地 HTTP API、MCP 工具、Web 控制台与离线自测说明。

---

## 1. 设计理念（Design Philosophy）

`BuildEngine` 是一套面向 *Path of Exile 2* 的**纯本地、离线、数据驱动构筑规划与决策引擎**：

1. **严格本地离线（Strictly Local & Offline）**
   - 绝不读取或修改 PoE2 游戏进程内存，不挂钩任何函数，不向操作系统发送键盘/鼠标输入。
   - 无需启动 PoE2 客户端即可完成角色评估、天赋路径规划、洗点推演与装备替换对比。
2. **数据驱动、零职业硬编码（Data-Driven, Zero Class Hardcoding）**
   - 所有职业属性、技能宝石、阶段目标、天赋树拓扑、升华节点与伤害缩放规则全部声明在 JSON 流派配置（`BuildProfile`）中。
   - 核心引擎（`StageResolver`、`StatCalculator`、`RequirementChecker`、`PassiveTreeEngine`、`EquipmentEvaluator`、`BuildAdvisor`）不包含任何特定职业或技能名称的硬编码分支——仓库内置的 `deadeye_leveling`（游侠·锐眼 弓箭闪电攻击流）与 `witch_infernalist_sample`（女巫·狱术师 法术火焰召唤流）共用完全同一套 C# 计算逻辑。
3. **硬约束优先与诚实的不确定性（Hard Requirements & Honest Verification）**
   - 任何技能、辅助、装备或洗点方案都先校验等级、力/敏/智属性、主手武器类型、插槽数、标签兼容性、精魂上限（Spirit）与天赋树连通性。
   - 当天赋树尚未完全核验（`TreeVerified: false`）或角色尚未导入装备数据时，引擎不会伪造连线或结论，而是通过 `pendingVerification` 明确标注待核对项。
4. **原生中英双语（Bilingual-First）**
   - 所有流派名、阶段、宝石、天赋节点、警告、原因与建议均使用 `BilingualText(En, Zh)` 或成对的 `Name` / `NameZh`、`Notes` / `NotesZh` 字段输出。

---

## 2. 架构与模块职责（Architecture & Module Responsibilities）

全部核心代码位于 `src/POE2Radar.Core/BuildEngine/`，不依赖 Direct2D、WinForms、HTTP 监听或输入模块；由 `POE2Radar.Overlay` 的 `ApiServer`、Web Dashboard 与 `mcp-server` 对外暴露。

```mermaid
flowchart LR
    Profiles["Profiles (内嵌 JSON + config/builds/*.json)"]
    Registry["BuildProfileRegistry (加载 / 校验 / 热注册)"]
    Ser["BuildSerialization (CharacterState & deadeye-plan.json)"]
    Factory["SimulatedCharacterFactory (离线演示角色工厂)"]
    Stage["StageResolver (等级 / 章节 / 区域阶段匹配)"]
    Stats["StatCalculator (属性 / DPS / EHP / 精魂计算)"]
    Reqs["RequirementChecker (装备与宝石硬需求校验)"]
    Tree["PassiveTreeEngine (BFS 寻路 / 连通性 / 洗点推演)"]
    Equip["EquipmentEvaluator (目标加权换装对比)"]
    Advisor["BuildAdvisor (生成 BuildAdjustmentPlan + Diff)"]
    Api["ApiServer (/api/build/*)"]
    Ui["Web UI (构筑引擎 Tab)"]
    Mcp["mcp-server (6 个 build_* 工具)"]

    Profiles --> Registry
    Registry --> Advisor
    Registry --> Tree
    Registry --> Equip
    Registry --> Factory
    Ser --> Advisor
    Factory --> Advisor
    Advisor --> Stage
    Advisor --> Stats
    Advisor --> Reqs
    Advisor --> Tree
    Equip --> Stage
    Equip --> Stats
    Equip --> Reqs
    Tree --> Stats
    Tree --> Reqs
    Registry --> Api
    Advisor --> Api
    Tree --> Api
    Equip --> Api
    Ser --> Api
    Factory --> Api
    Api --> Ui
    Api --> Mcp
```

### 模块职责一览

| 模块 / 文件 | 核心类型 | 职责说明 |
|---|---|---|
| `BuildModels.cs` | `BuildProfile`, `StatScalingRules`, `GemSpec`, `BuildStage`, `PassiveTreeGraph`, `CharacterState`, `EquipmentItem`, `BuildAdjustmentPlan` 等 | 定义全部不可变值对象、字符串序列化枚举（`BuildGoal`, `GemKind`, `GemRole`, `AttributeKind`, `PassiveNodeKind`, `EquipmentSlot`, `SwapVerdict`, `RequirementStatus`）、属性集运算（`AttributeSet`, `StatBlock`）及评估/推演结果模型 |
| `BuildProfileRegistry.cs` | `BuildProfileRegistry` | 线程安全注册表（`lock (_sync)`）。启动时先加载程序集内嵌流派（`*.BuildEngine.Profiles.*.json`），再加载外部目录 `config/builds/*.json`（同 `Id` 自动覆盖）；提供 `ValidateProfile` 完整性校验及运行时 `RegisterOrSaveProfile` / `RegisterFromJson` |
| `StageResolver.cs` | `StageResolver` | 根据 `CharacterState` 的 `Level`、`Act`、`AreaCode` 匹配 `(Active, Next)` 阶段。精确等级区间内按 `Acts` 命中（+40）与最长 `AreaPrefixes` 命中（+25~40）打分，同分选等级跨度更窄的阶段；无精确匹配时按等级距离回退至最近前置阶段 |
| `StatCalculator.cs` | `StatCalculator` | 汇总 `BaseAttributes`、已穿戴装备、已点亮普通/升华天赋与 `AttributeChoices`，输出 `ComputedCharacterStats`（`MaxLife`, `MaxMana`, `MaxEnergyShield`, `Evasion`, `Armour`, 四抗, 移速, 精魂占用/剩余, `EstimatedDps`, `EstimatedEhp`）；完全按 `StatScalingRules` 驱动攻击/法术/召唤公式 |
| `RequirementChecker.cs` | `RequirementChecker` | 执行三类硬校验：`CheckEquippedItems`（装备等级、属性、主武器类型）、`CheckOwnedGems`（宝石解锁等级、按宝石等级递增的属性需求、武器类型、插槽上限、辅助标签兼容、建议停升上限与精魂超限）、`EvaluateStageGems`（按 `BuildGoal` 切换精魂顺位，将阶段宝石归类为 `AvailableNow` / `NextToAcquire` / `Deferred`） |
| `PassiveTreeEngine.cs` | `PassiveTreeEngine` | 图算法与洗点仿真：`ValidateAllocation`（起点 BFS 连通性、`ExclusiveGroup` 互斥、`Prerequisites` 前置、普通/升华分离）、`FindShortestPathToTarget`（从当前已点节点集出发的最短路径 BFS）、`FindSafeRespecLeafCandidates`（洗掉后不产生断链且不破坏前置的安全叶节点）、`EstimateRespecGoldCost`、`Simulate`（综合点差、金币、孤立节点与新增装备/宝石需求冲突的事务推演） |
| `EquipmentEvaluator.cs` | `EquipmentEvaluator` | 换装模拟器（`CompareSwap`）：克隆角色替换指定部位后重算属性与需求，按当前 `BuildGoal`（`Clear` / `Boss` / `Survival`）权重计算 DPS、EHP、移速及跌破阶段抗性目标的惩罚，附带符文条件一致性提醒，返回 `Upgrade` / `Sidegrade` / `Downgrade` / `BlockedByRequirements` |
| `BuildDiffPlanner.cs` | `BuildAdvisor` | 顶层编排器（`Evaluate`）：串联阶段、属性、宝石、天赋路径、抗性/生命缺口、`GearCheckpoints`、药瓶等级检查（落后角色超过 8 级提醒）与差异分析（`BuildDiff`）；传入 `previousPlan` 时自动递增 `planVersion` 并生成 `changesSincePreviousPlan` 增量变化 |
| `BuildSerialization.cs` | `BuildSerialization` | 角色与方案 JSON 序列化工具（`ImportCharacterJson`, `ExportCharacterJson`, `ExportPlanJson`, `ImportPlanJson`）；自动识别并转换旧版 `配点助手.html` 导出的 `deadeye-plan.json` |
| `SimulatedCharacterFactory.cs` | `SimulatedCharacterFactory` | 离线测试与演示角色生成器：通用 `CreateForProfile(profile, level, goal)` 可为任意 JSON 流派生成对应等级的起步武器、靴子、已解锁技能与精魂配置；另内置锐眼里程碑预设 `CreateDeadeyeScenario`（`act1_starter`, `act2_midgame`, `act5_endgame_prep`） |

---

## 3. 结构化 JSON 流派配置格式（Build Profile Schema）

每个流派是一个独立的 JSON 文件，反序列化选项支持**属性名不区分大小写**、**JSON 注释**与**尾随逗号**（`BuildProfileRegistry.JsonOptions`），枚举全部使用字符串名称。

### 3.1 顶层结构（`BuildProfile`）

```jsonc
{
  "Id": "deadeye_leveling",               // 唯一标识（同时决定 persist 落盘文件名）
  "Name": "Deadeye Lightning Arrow Leveling",
  "NameZh": "锐眼闪电箭开荒",
  "GameVersion": "POE2 1.0",
  "ClassName": "Ranger",                  // 必填
  "ClassNameZh": "游侠",
  "Ascendancy": "Deadeye",
  "AscendancyZh": "锐眼",
  "ArchetypeTags": ["Bow", "Lightning", "Projectile"],
  "PrimaryWeaponTypes": ["Bow"],          // 主手武器类型白名单（空数组表示不限）
  "BaseAttributes": { "Strength": 7, "Dexterity": 15, "Intelligence": 7 },
  "Scaling": { ... },                     // StatScalingRules
  "Gems": [ ... ],                        // GemSpec[]
  "Stages": [ ... ],                      // BuildStage[]
  "PassiveTree": { ... },                 // PassiveTreeGraph
  "Sources": ["..."]
}
```

### 3.2 缩放规则：`Scaling` 与 `ConditionalScalingBonuses`

`StatScalingRules` 控制 `StatCalculator` 如何把通用 `StatBlock` 汇总为 DPS、EHP 与洗点成本：

| 字段 | 说明与典型值 |
|---|---|
| `PrimaryOffenseMode` | `"Attack"`（读取主手 `Weapon` 均伤与攻速 + `FlatAddedAttackDamage`）、`"Spell"`（基于 `BaseOffensePower` 与角色等级 + `FlatAddedSpellDamage` + `CastSpeedPct`）或 `"Minion"`（加成 `MinionDamagePct` 与 `MinionSkillLevels`） |
| `PrimaryElement` | `"Physical"` / `"Lightning"` / `"Fire"` / `"Cold"` / `"Chaos"` / `"Elemental"`，决定哪些元素增伤计入主攻增伤池 |
| `UseProjectileScaling` | `true` 时将 `ProjectileDamagePct` 与 `ProjectileSkillLevels` 计入输出缩放 |
| `ProjectileSpeedToDamageFactor` | 常驻投射物速度转伤害系数（默认 `0.0`） |
| `ConditionalScalingBonuses` | `Dictionary<string, double>`，键为 `PassiveTree.Nodes` 中的节点 `Id`，值为转换系数。仅当角色点亮该节点时，自动把 `ProjectileSpeedPct * factor` 加入增伤池。例如锐眼的 `"feathered_fletching": 1.0`；`ValidateProfile` 会校验其中每个节点 ID 必须存在于天赋树中 |
| `BaseOffensePower` / `SkillLevelDpsMultiplierPct` / `ExtraProjectileDpsMultiplierPct` | 基础输出基数、每级主技能/额外等级的 DPS 倍率（默认 `12%`）、每颗额外投射物倍率（默认 `18%`） |
| `LifePerStrength` / `ManaPerIntelligence` / `BaseLifePerLevel` / `BaseManaPerLevel` | 基础生命/魔力成长系数（默认 `2 / 2 / 12 / 4`） |
| `TargetFireRes` / `TargetColdRes` / `TargetLightningRes` / `TargetChaosRes` | 默认满抗基准（元素默认 `75`，混沌默认 `0`） |
| `RespecGoldBasePerPoint` / `RespecGoldPerLevel` | 单点洗点金币估算公式：`RespecGoldBasePerPoint + Level * RespecGoldPerLevel`（默认 `150 + Level * 60`） |

### 3.3 宝石定义：`Gems`（`GemSpec`）

- `Kind`：`"Active"`（主动技能）、`"Support"`（辅助宝石）、`"Spirit"`（精魂保留技能）。
- `Role`：`"Clear"` / `"Boss"` / `"Utility"` / `"Defense"` / `"Offense"`。
- `UnlockLevel` 与 `SpiritCost`：解锁等级与精魂占用。
- `BaseRequirements` 与 `PerFiveLevelsRequirements`：`GemSpec.GetRequirementsForGemLevel(gemLevel)` 按 `(gemLevel - 1) / 5.0` 四舍五入递增力/敏/智需求。
- `RequiredWeaponTypes`：需要主手武器满足的类型列表（如 `["Bow"]`）。
- `Tags` 与 `SupportedTags`：辅助宝石的 `SupportedTags` 与主动技能的 `Tags` 必须存在至少一个交集（任一为空时视为通用兼容），否则 `RequirementChecker` 会拦截并提示标签不兼容。
- `UpgradePriority`（数值越小优先级越高，决定 `StatCalculator` 取哪颗启用主动技能作为主输出等级）、`MaxRecommendedLevel` 与 `StopLevelingNote`/`Zh`（如冰霜炸弹 `MaxRecommendedLevel: 3`，防止高智力需求卡死游侠）。

### 3.4 阶段配置：`Stages`（`BuildStage`）与 `GearCheckpoints`

每个阶段定义一个开荒/成长窗口：

- **匹配条件**：`MinLevel`、`MaxLevel`、`Acts`（章节号列表）、`AreaPrefixes`（如 `["G1_"]`、`["G5_", "G6_", "Map"]`）。
- **技能编排（`SkillSetups`）**：定义 `SkillId`、`Purpose`、`Priority`、`Required`、`BossOnly`、`SupportOrder`（按优先顺序排列的辅助 ID）、`MinSockets`、`JewellerPriority`（工匠石开孔顺位）、`SkipWhen`/`Zh`。
- **精魂与天赋目标分支**：
  - `SpiritOrderDefault` vs `SpiritOrderSurvival`：当角色目标 `Goal == Survival` 时优先采用 `SpiritOrderSurvival`（例如锐眼第三章在精魂不足以双开时优先保 `wind_dancer`）。
  - `PassiveTargets` vs `SurvivalPriorityPassives`：`Goal == Survival` 时优先将 `SurvivalPriorityPassives` 排在目标队列最前（例如优先规划通往 `blur` 的最短路径）。
  - `AscendancyTargets`：本阶段目标升华大点 ID 列表。
- **阶段防御指标**：`TargetFireRes`、`TargetColdRes`、`TargetLightningRes`、`TargetLife`。既用于 `BuildAdvisor` 生成 `statGaps` 与补抗建议，也用于 `EquipmentEvaluator` 判断换装是否跌破阶段抗性线。
- **装备检查点（`GearCheckpoints`）**：包含 `Id`、`MinLevel`、`ItemLevelTarget`、`Slot`（`MainHand` / `OffHand` / `Boots` / `BodyArmour` / `Ring1` / `LifeFlask` 等）、`PriorityStats` 与双语 `Notes`。角色达到 `MinLevel` 后，若对应部位缺失、物品等级低于 `ItemLevelTarget`、鞋子移速为 `0%` 或药瓶落后超过 8 级，`BuildAdvisor` 会自动输出针对性换装建议。

### 3.5 天赋树图：`PassiveTree` 与 `TreeVerified`

- `ClassStartNodeId`（必填，必须 `IsAscendancy: false`）与 `AscendancyStartNodeId`（可选，必须 `IsAscendancy: true`）。
- `Nodes`：
  - `Kind`：`Start`、`Small`、`AttributeChoice`、`Notable`、`Keystone`、`AscendancyStart`、`AscendancySmall`、`AscendancyNotable`。
  - `AttributeChoice` 节点通过 `DefaultAttributeChoice` 与 `AttributeChoiceAmount`（默认 `+5`）提供属性，角色可在 `CharacterState.AttributeChoices` 中按节点 ID 覆盖具体力/敏/智选择。
  - `ExclusiveGroup`：同组节点不可同时点亮（如锐眼升华的 `point_blank` 与 `far_shot` 共用 `"proj_proximity"`）。
  - `Prerequisites`：显式前置节点 ID 列表。
- `Edges`：无向边 `[fromId, toId]` 数组；禁止自环，禁止普通天赋节点与升华节点跨树连边。
- **`TreeVerified` 标志**：
  - `true`：`BuildProfileRegistry.ValidateProfile` 会执行 BFS 校验，确保全部普通节点从 `ClassStartNodeId` 可达、全部升华节点从 `AscendancyStartNodeId` 可达；`PassiveTreeEngine` 放行路径规划与安全叶节点洗点分析。
  - `false`：跳过连通性拒绝，允许先以草稿形态接入流派；但 `PassiveTreeEngine.FindShortestPathToTarget` 会返回 `Verified: false, Reachable: false`，`BuildAdvisor` 会在 `pendingVerification` 中提示用户先在游戏内核对连线。

### 3.6 内置双流派示例对比

| 特性 | `deadeye_leveling.json` | `witch_infernalist_sample.json` |
|---|---|---|
| 职业 / 升华 | Ranger / Deadeye（游侠 · 锐眼） | Witch / Infernalist（女巫 · 狱术师） |
| 进攻模式 / 主元素 | `Attack` + `Lightning` + `UseProjectileScaling: true` | `Spell` + `Fire`（兼顾 `Minion` 标签） |
| 主手武器白名单 | `["Bow"]` | `["Staff", "Wand", "Sceptre"]` |
| 条件缩放 | `feathered_fletching: 1.0`（投射物速度转伤害） | `{}`（无条件转换，使用高 `SkillLevelDpsMultiplierPct: 14%`） |
| 阶段覆盖 | 6 阶段（`act1_beach` Lv1 → `act5_6_endgame_prep` Lv55–100） | 2 阶段（`witch_act1_starter` Lv1–20 → `witch_act2_infernalist` Lv21–65） |
| 天赋与升华特性 | `TreeVerified: true`，含 6 个属性通路节点、`early_proj_leaf` 安全可洗叶节点、`proj_proximity` 互斥升华分支 | `TreeVerified: true`，验证零游侠硬编码的法术+召唤双缩放与狱术师 `loyal_hellhound` 升华 |

---

## 4. 零代码新增职业 / 流派指南（How to Add a New Class / Archetype purely via JSON）

新增任意职业或升华流派**无需修改任何 C# 代码、无需重新编译**，只需准备一份合法 JSON：

### 第 1 步：编写流派 JSON 文件

下面是一份可直接通过 `ValidateProfile` 校验的最小可用模板（以武僧·祈求者 `monk_invoker_starter` 为例）：

```json
{
  "Id": "monk_invoker_starter",
  "Name": "Invoker Ice Strike Leveling",
  "NameZh": "祈求者寒冰打击开荒",
  "GameVersion": "POE2 1.0",
  "ClassName": "Monk",
  "ClassNameZh": "武僧",
  "Ascendancy": "Invoker",
  "AscendancyZh": "祈求者",
  "ArchetypeTags": ["Quarterstaff", "Cold", "Melee"],
  "PrimaryWeaponTypes": ["Quarterstaff"],
  "BaseAttributes": { "Strength": 7, "Dexterity": 11, "Intelligence": 11 },
  "Scaling": {
    "PrimaryOffenseMode": "Attack",
    "PrimaryElement": "Cold",
    "UseProjectileScaling": false,
    "ConditionalScalingBonuses": {},
    "BaseOffensePower": 22.0,
    "SkillLevelDpsMultiplierPct": 12.0,
    "TargetFireRes": 75,
    "TargetColdRes": 75,
    "TargetLightningRes": 75
  },
  "Gems": [
    {
      "Id": "ice_strike",
      "Name": "Ice Strike",
      "NameZh": "寒冰打击",
      "Kind": "Active",
      "Role": "Clear",
      "UnlockLevel": 1,
      "BaseRequirements": { "Strength": 0, "Dexterity": 11, "Intelligence": 11 },
      "PerFiveLevelsRequirements": { "Strength": 0, "Dexterity": 6, "Intelligence": 6 },
      "RequiredWeaponTypes": ["Quarterstaff"],
      "Tags": ["Attack", "Melee", "Cold"],
      "UpgradePriority": 1
    },
    {
      "Id": "martial_tempo",
      "Name": "Martial Tempo",
      "NameZh": "武艺节奏",
      "Kind": "Support",
      "Role": "Offense",
      "UnlockLevel": 2,
      "BaseRequirements": { "Strength": 0, "Dexterity": 13, "Intelligence": 0 },
      "Tags": ["Support", "Attack"],
      "SupportedTags": ["Attack"],
      "UpgradePriority": 10
    },
    {
      "Id": "herald_of_ice",
      "Name": "Herald of Ice",
      "NameZh": "寒冰之捷",
      "Kind": "Spirit",
      "Role": "Offense",
      "UnlockLevel": 10,
      "SpiritCost": 30,
      "BaseRequirements": { "Strength": 0, "Dexterity": 18, "Intelligence": 18 },
      "Tags": ["Buff", "Cold", "Spirit"],
      "UpgradePriority": 2
    }
  ],
  "Stages": [
    {
      "Id": "monk_act1",
      "Name": "Act 1 Ice Strike Core",
      "NameZh": "第一章 · 寒冰打击起步",
      "MinLevel": 1,
      "MaxLevel": 25,
      "Acts": [1, 2],
      "AreaPrefixes": ["G1_", "G2_"],
      "SkillSetups": [
        {
          "SkillId": "ice_strike",
          "Purpose": "Clear",
          "Priority": 1,
          "Required": true,
          "SupportOrder": ["martial_tempo"],
          "MinSockets": 2
        }
      ],
      "SpiritOrderDefault": ["herald_of_ice"],
      "SpiritOrderSurvival": ["herald_of_ice"],
      "PassiveTargets": ["cold_focus"],
      "SurvivalPriorityPassives": ["cold_focus"],
      "AscendancyTargets": ["i_am_the_blizzard"],
      "TargetFireRes": 25,
      "TargetColdRes": 45,
      "TargetLightningRes": 25,
      "TargetLife": 280,
      "GearCheckpoints": [
        {
          "Id": "monk_act1_staff",
          "MinLevel": 8,
          "ItemLevelTarget": 10,
          "Slot": "MainHand",
          "PriorityStats": ["PhysicalDamage", "AttackSpeedPct", "ColdDamagePct"],
          "Notes": "Upgrade Quarterstaff around Lv 10 for flat damage and attack speed.",
          "NotesZh": "10 级附近优先更换高物理与攻速的长杖。"
        }
      ],
      "PlaystyleTips": [
        {
          "En": "Freeze packs with Ice Strike to trigger Herald of Ice shatters.",
          "Zh": "用寒冰打击冻结怪群触发寒冰之捷碎冰连锁。"
        }
      ]
    }
  ],
  "PassiveTree": {
    "TreeVersion": "POE2 1.0 (Monk Sample)",
    "TreeVerified": true,
    "ClassStartNodeId": "monk_start",
    "AscendancyStartNodeId": "invoker_start",
    "Nodes": [
      { "Id": "monk_start", "Name": "Monk Start", "NameZh": "武僧起点", "Kind": "Start", "IsAscendancy": false, "PointCost": 0 },
      { "Id": "monk_attr_1", "Name": "Agility Path", "NameZh": "灵巧通路", "Kind": "AttributeChoice", "IsAscendancy": false, "PointCost": 1, "DefaultAttributeChoice": "Dexterity", "AttributeChoiceAmount": 5 },
      { "Id": "cold_focus", "Name": "Cold Focus", "NameZh": "寒霜专注", "Kind": "Notable", "IsAscendancy": false, "PointCost": 1, "Stats": { "ColdDamagePct": 28, "AttackSpeedPct": 8 } },
      { "Id": "invoker_start", "Name": "Invoker Start", "NameZh": "祈求者起点", "Kind": "AscendancyStart", "IsAscendancy": true, "PointCost": 0 },
      { "Id": "inv_small_1", "Name": "Elemental Affinity", "NameZh": "元素亲和", "Kind": "AscendancySmall", "IsAscendancy": true, "PointCost": 1, "Stats": { "ElementalDamagePct": 12 } },
      { "Id": "i_am_the_blizzard", "Name": "I am the Blizzard...", "NameZh": "我即暴风雪", "Kind": "AscendancyNotable", "IsAscendancy": true, "PointCost": 1, "Stats": { "ColdDamagePct": 25, "MoreDamagePct": 15 } }
    ],
    "Edges": [
      ["monk_start", "monk_attr_1"],
      ["monk_attr_1", "cold_focus"],
      ["invoker_start", "inv_small_1"],
      ["inv_small_1", "i_am_the_blizzard"]
    ]
  },
  "Sources": ["Custom JSON profile example"]
}
```

### 第 2 步：加载到引擎（二选一）

- **方式 A（文件落盘）**：将文件保存为 `config/builds/<id>.json`（相对于可执行文件工作目录）。下次启动 `POE2Radar.Overlay` 时，`BuildProfileRegistry` 会自动扫描并加载；若 `Id` 与内置流派相同，外部文件会覆盖内置版本。
- **方式 B（HTTP 热注册）**：无需重启，直接提交 JSON：
  ```powershell
  # persist=true 会同时写入 config/builds/<id>.json；persist=false 仅内存注册
  Invoke-RestMethod -Method Post `
    -Uri "http://localhost:7777/api/build/profile?persist=true" `
    -ContentType "application/json" `
    -InFile ".\monk_invoker_starter.json"
  ```

### 第 3 步：校验清单与立即验证

`BuildProfileRegistry.ValidateProfile` 会自动检查以下规则，任一违反均返回清晰的错误列表（HTTP `400`）：

1. `Id`、`Name`、`ClassName` 非空；`Gems`、`PassiveTree.Nodes`、`Stages` 内部 `Id` 不可重复。
2. `ClassStartNodeId` 必须存在且 `IsAscendancy == false`；若填了 `AscendancyStartNodeId`，必须存在且 `IsAscendancy == true`。
3. `Edges` 每项必须为长度 2 的已知节点 ID 对，不可自环，不可连接普通节点与升华节点。
4. 若 `TreeVerified == true`，所有普通节点必须从 `ClassStartNodeId` 可达，所有升华节点必须从 `AscendancyStartNodeId` 可达。
5. `ConditionalScalingBonuses` 与 `Prerequisites` 引用的节点 ID、`Stages` 引用的技能/辅助（`Kind=Support`）/精魂（`Kind=Spirit`）/普通与升华目标节点必须全部存在且类型匹配，`MinLevel <= MaxLevel`。

注册成功后，立即可用演示接口验证整个构筑管线：

```powershell
# 1. 自动生成 12 级演示角色
$demo = Invoke-RestMethod "http://localhost:7777/api/build/demo-character?profileId=monk_invoker_starter&level=12&goal=Clear"

# 2. 执行完整构筑评估
$body = @{ profileId = "monk_invoker_starter"; character = $demo } | ConvertTo-Json -Depth 12
Invoke-RestMethod -Method Post -Uri "http://localhost:7777/api/build/evaluate" -ContentType "application/json" -Body $body
```

---

## 5. 旧版 `配点助手.html`（`deadeye-plan.json`）导入与方案导出格式

### 5.1 旧版 `deadeye-plan.json` 自动识别与迁移

`BuildSerialization.ImportCharacterJson(json, fallbackProfile)` 与 `POST /api/build/import` 同时兼容新版 `CharacterState` JSON 和早期 `配点助手.html` 导出的 `deadeye-plan.json`。当根对象包含 `state` 对象且其中存在 `level` 以及 `points` / `spirit` / `skills` / `tree` / `asc` 任一字段时，自动触发旧版导入：

```json
{
  "build": "锐眼闪电箭开荒",
  "state": {
    "level": 34,
    "points": 3,
    "spirit": 2,
    "goal": "生存",
    "skills": ["闪电箭矢", "引雷针", "闪电之捷", "风舞者"],
    "tree": ["Primal Sundering", "Harness the Elements", "Catalysis"],
    "asc": ["Point Blank"]
  }
}
```

字段映射规则：

| 旧版字段 | 转换后的 `CharacterState` 行为 |
|---|---|
| `build` | 映射为 `name`（为空时回退至 `fallbackProfile.Name`） |
| `state.level` | 裁剪到 `1..100`，并据此估算 `act`（`<=15: 1`, `<=30: 2`, `<=40: 3`, `<=52: 4`, `>52: 5`）与默认药瓶等级 |
| `state.points` | 映射为 `availablePassivePoints` |
| `state.spirit` | 数值 `<= 5` 时视为精魂技能槽位数（按流派精魂宝石消耗求和或 `槽位 × 30`）；数值 `> 5` 时直接作为 `spiritMax` |
| `state.goal` | `"首领"`/`"Boss"` → `Boss`，`"生存"`/`"Survival"` → `Survival`，其余 → `Clear` |
| `state.skills` | 按流派 `Gems` 的 `Id` / `Name` / `NameZh` 不区分大小写匹配，生成启用状态的 `OwnedGemState`（默认 `level=1, sockets=2`） |
| `state.tree` / `state.asc` | 分别匹配普通/升华节点的 `Id` / `Name` / `NameZh`；非空时自动补入 `ClassStartNodeId` / `AscendancyStartNodeId` 以保持起点连通 |

### 5.2 构筑调整方案导出格式（`BuildAdjustmentPlan`）

`BuildAdvisor.Evaluate` 返回的 `BuildAdjustmentPlan` 可直接通过 `BuildSerialization.ExportPlanJson` 导出，并在下次评估时通过 `previousPlan` 传回以自动生成增量 `diff.changesSincePreviousPlan`：

```json
{
  "planVersion": 2,
  "generatedAtUtc": "2026-12-19T02:40:00Z",
  "profileId": "deadeye_leveling",
  "profileName": "Deadeye Lightning Arrow Leveling",
  "profileNameZh": "锐眼闪电箭开荒",
  "characterName": "Deadeye Act 2 Midgame",
  "level": 24,
  "act": 2,
  "goal": "Boss",
  "activeStageId": "act2_mark",
  "activeStageName": "Act 2 Voltaic Mark",
  "activeStageNameZh": "第二章 · 加入流电印记",
  "nextStageName": "Act 3 Wind Dancer & 1st Jeweller's Orb",
  "nextStageNameZh": "第三章 · 风舞者与首颗工匠石",
  "stats": { "...": "ComputedCharacterStats" },
  "availableNow": [ "...GemRequirementReport[]" ],
  "nextToAcquire": [ "...GemRequirementReport[]" ],
  "deferred": [ "...GemRequirementReport[]" ],
  "activeClearSkills": ["lightning_arrow"],
  "activeBossSkills": ["lightning_arrow", "lightning_rod", "barrage"],
  "activeSpiritSkills": ["herald_of_thunder"],
  "nextPassivePlans": [ "...PassivePathPlan[]" ],
  "nextAscendancyPlans": [ "...PassivePathPlan[]" ],
  "safeRespecCandidates": [],
  "gearRecommendations": [ "...BilingualText[]" ],
  "playstyleTips": [ "...BilingualText[]" ],
  "pendingVerification": [ "...BilingualText[]" ],
  "diff": {
    "missingSkills": [],
    "extraSkills": [],
    "missingSupportsBySkill": {},
    "passiveNodesToAdd": ["attr_choice_3", "accel_small_1", "acceleration"],
    "passiveNodesToRemove": [],
    "ascendancyNodesToAdd": [],
    "statGaps": [],
    "changesSincePreviousPlan": []
  },
  "warnings": [ "...BilingualText[]" ]
}
```

---

## 6. HTTP API、MCP 工具、Web UI 与离线自测

### 6.1 本地 HTTP REST API（`/api/build/*`）

所有 `/api/build/*` 接口由 `ApiServer`（默认 `http://localhost:7777`）提供，采用 **UTF-8 `camelCase` JSON** 与**字符串枚举**，严格运行在本地离线模式，**绝不访问 PoE2 进程内存或发送键鼠输入**。

| 方法 | 路径 | 说明 |
|---|---|---|
| `GET` | `/api/build/profiles` | 列出所有已注册流派的摘要列表（含 `id`, `name`, `nameZh`, `className`, `ascendancy`, `archetypeTags`, `treeVerified`, 阶段/宝石/节点计数） |
| `GET` | `/api/build/profile?id=<id>` | 获取指定流派的完整 `BuildProfile` JSON（含缩放规则、宝石、阶段与天赋树图） |
| `POST` | `/api/build/profile?persist=true\|false` | 校验并热注册自定义 `BuildProfile` JSON；`persist=true` 时同步落盘至 `config/builds/<id>.json` |
| `GET` | `/api/build/demo-character?profileId=<id>&scenario=<name>&level=<n>&goal=<Clear\|Boss\|Survival>` | 生成离线演示 `CharacterState`：`scenario` 支持锐眼预设（`act1_starter`, `act2_midgame`, `act5_endgame_prep`），未传 `scenario` 时按 `profileId` + `level` + `goal` 通用生成 |
| `POST` | `/api/build/import` | 导入角色 JSON（自动兼容标准 `CharacterState` 与旧版 `配点助手.html` 的 `deadeye-plan.json`），返回规范化 `CharacterState`（可选携带 `profileId` 作为映射回退） |
| `POST` | `/api/build/evaluate` | 对角色状态执行完整构筑评估（Body 含 `profileId?`, `character`, `previousPlan?`），返回 `BuildAdjustmentPlan` |
| `POST` | `/api/build/passive/simulate` | 执行天赋加点/洗点/属性改选推演（Body 含 `profileId?`, `character`, `request: { addNodeIds, removeNodeIds, attributeChoiceOverrides, ignoreGoldCost }`），返回 `PassiveSimulationResult` |
| `POST` | `/api/build/equipment/compare` | 对比候选装备与当前对应槽位装备（Body 含 `profileId?`, `character`, `candidate`），返回 `EquipmentSwapComparison`（含 `verdict`、DPS/EHP/抗性/移速差值与需求冲突明细） |

详细请求/响应示例见 [DEVELOPER_GUIDE.md](DEVELOPER_GUIDE.md)。

### 6.2 MCP 工具（`mcp-server/index.js`）

`poe2radar-mcp` 暴露 6 个专用构筑工具，方便 AI 助手直接检索流派、评估角色、推演天赋与对比装备：

| MCP 工具名 | 对应 HTTP 接口 | 功能说明 |
|---|---|---|
| `build_list_profiles` | `GET /api/build/profiles` | 列出所有已加载流派（内嵌 + `config/builds/*.json`） |
| `build_get_profile` | `GET /api/build/profile?id=<id>` | 读取指定流派完整配置 |
| `build_evaluate` | `POST /api/build/evaluate` | 对角色状态（或指定演示参数）执行全量构筑评估并返回 `BuildAdjustmentPlan` |
| `build_simulate_passive` | `POST /api/build/passive/simulate` | 离线推演天赋加点/洗点与属性节点改选，检查断链、点数、金币与装备/宝石需求 |
| `build_compare_equipment` | `POST /api/build/equipment/compare` | 按当前目标（`Clear` / `Boss` / `Survival`）对比候选装备并给出 `Upgrade` / `Sidegrade` / `Downgrade` / `BlockedByRequirements` 结论 |
| `build_import_character` | `POST /api/build/import` | 导入标准 `CharacterState` 或旧版 `deadeye-plan.json` 并转换为规范角色对象 |

### 6.3 Web UI（“构筑引擎 / Build Engine” 标签页）

打开 `http://localhost:7777`（或游戏内按 `F11`）切换到 **构筑引擎 / Build Engine** 标签页即可使用可视化工作台：

- **流派与演示角色加载**：一键切换 `deadeye_leveling`、`witch_infernalist_sample` 或自定义 JSON 流派；快速载入 `act1_starter` / `act2_midgame` / `act5_endgame_prep` 演示快照或按等级/目标生成任意流派演示角色。
- **导入 / 导出**：粘贴或拖入 `CharacterState` 或旧版 `deadeye-plan.json` 完成导入，一键导出当前角色与 `BuildAdjustmentPlan` JSON。
- **综合评估面板**：实时展示当前/下一阶段、DPS/EHP/三围/四抗/精魂占用、三档宝石清单（`AvailableNow` / `NextToAcquire` / `Deferred`）、天赋与升华最短路径、安全可洗叶节点、装备检查点建议、待核对项（`PendingVerification`）与增量 Diff。
- **交互式天赋洗点模拟 & 装备替换对比**：在提交改动前预览点数差、洗点金币、孤立断链告警、新触发的装备/宝石需求冲突以及 DPS/EHP/抗性变化。

### 6.4 离线自动化自测（`--selftest`）

无需运行 PoE2、不触发真实键鼠输入即可运行包含 `BuildEngine` 在内的全套离线自测：

```powershell
dotnet build POE2Radar.slnx
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest
```

`BuildEngine` 自测覆盖：
- 内嵌双流派（`deadeye_leveling`、`witch_infernalist_sample`）与外部自定义 JSON 加载及 `ValidateProfile` 异常拦截；
- `StageResolver` 阶段匹配、`StatCalculator` 攻击/法术/条件缩放（含 `Feathered Fletching`）与 EHP 核算；
- `RequirementChecker` 宝石分级、精魂预算与生存顺位切换、武器/属性/标签兼容校验；
- `PassiveTreeEngine` 最短路径 BFS、互斥分支（`Point Blank` vs `Far Shot`）、安全叶节点识别、洗点断链/金币/属性破损拦截；
- `EquipmentEvaluator` 目标加权判定（`Upgrade` / `Sidegrade` / `Downgrade` / `BlockedByRequirements`）与符文条件提醒；
- `BuildSerialization` 旧版 `deadeye-plan.json` 导入与 `BuildAdvisor` 增量 Diff；
- `ApiServer` `/api/build/*` 全部 8 个 HTTP 端点端到端验证。
