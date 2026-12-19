# POE2Radar 离线模式、赛季玩法与运行方案文档（Modes, Mechanics & Run Profiles）

本文档详细介绍 POE2Radar 的离线 **Modes（运行模式）、Mechanics（赛季玩法）与 Run Profiles（运行方案）** 子系统（`POE2Radar.Core.Modes`、`/modes`、`/api/modes/*`、`--modes-server` 与 `--selftest-offline`），涵盖架构与离线安全边界、启动命令与访问地址、磁盘存储与安全规则、完整 `RunProfile` JSON Schema、4 种模式 × 8 种赛季玩法覆盖矩阵、确定性仲裁规则、新增玩法 3 步扩展指南、13 个 `/api/modes/*` HTTP API 参考及已知限制。

---

## 1. 架构与严格离线边界声明（Architecture & Boundary Disclaimer）

> **严格离线边界声明（Strict Offline Boundary）**
>
> 本子系统（`src/POE2Radar.Core/Modes/*`、`/modes` Web UI、`/api/modes/*` 端点、`--modes-server` 独立服务与 `--selftest-offline` 测试套件）为**纯本地离线规划、模拟与确定性回放系统**：
> - **零游戏进程枚举与附加**：绝不调用 `ProcessHandle.AttachToPoE()`、不枚举/打开任何 PoE2 进程、不读取游戏内存（`MemoryReader` / `Poe2Live` 内存链路完全不可达）。
> - **零 Win32 键鼠输入**：绝不调用 `SendInput` / `SendInputNative` 或任何操作系统输入注入接口，无需管理员权限，亦无需运行 PoE2 客户端。
> - **运行时隔离守卫**：`OfflineModeRunner.Run` 通过 `IOfflineBackendGuard` / `StrictOfflineGuard` 在启动前、每个仿真 Tick 以及运行结束时强制断言 `RealBackendAccessCount == 0`；一旦检测到任何非法访问真实后端的尝试，立即递增计数并抛出 `InvalidOperationException`。
> - **模拟结果非实机声明**：离线场景中的所有事件、倒计时、风险值、清图率与胜负结果均来自本地声明式 `OfflineScenario` 输入，**不代表已经过实机 PoE2 客户端验证的真实游戏行为**。

### 1.1 模块架构与数据流

```mermaid
flowchart LR
    ModesReg["ModeRegistry & MechanicRegistry\n(4 Modes / 8 Mechanics / SettingSchema)"]
    BuildReg["BuildProfileRegistry\n(deadeye_leveling 等流派校验)"]
    Store["RunProfileStore\n(config/run-profiles/*.json 原子落盘)"]
    Catalog["OfflineScenarioCatalog\n(10 个确定性离线场景)"]
    Handlers["MechanicHandlerRegistry\n(8 个 IOfflineMechanicHandler)"]
    Guard["StrictOfflineGuard\n(RealBackendAccessCount == 0)"]
    Runner["OfflineModeRunner & ModeSessionManager\n(VirtualClock + 单候选仲裁 + Digest/Compare)"]
    Api["ApiServer\n(--modes-server :7781 / 主服务 :7777)"]
    Ui["ModesHtml (/modes)\n(中英双语管理 / 模拟 / 对比工作台)"]

    ModesReg --> Store
    BuildReg --> Store
    ModesReg --> Runner
    Store --> Runner
    Catalog --> Runner
    Handlers --> Runner
    Guard --> Runner
    Store --> Api
    Catalog --> Api
    Runner --> Api
    Api --> Ui
```

### 1.2 核心源码清单

| 组件 | 路径 | 职责 |
|---|---|---|
| 领域模型与隔离守卫 | `src/POE2Radar.Core/Modes/ModeModels.cs` | `RunProfile`、`RunMechanicConfig`、`ModeDefinition`、`MechanicDefinition`、`SettingSchema`、`OfflineScenario`、`ScenarioEvent`、`ModeRunResult`、`ModeDecisionRecord`、`ModeRunComparison`、`RunSessionInfo`、`IOfflineBackendGuard` / `StrictOfflineGuard`、`ModeJson` |
| 模式与玩法注册表 | `src/POE2Radar.Core/Modes/ModeAndMechanicRegistries.cs` | `ModeRegistry`（4 种模式 + 2 条显式覆盖剧情路线）、`MechanicRegistry`（8 种赛季玩法 + 别名检索）、`SettingSchemaValidator`（类型/范围/枚举/可执行代码校验） |
| 持久化方案仓库 | `src/POE2Radar.Core/Modes/RunProfileStore.cs` | 线程安全 CRUD、4 个内置锐眼预设播种、`active_selection.json` / `deleted_presets.json` 管理、原子临时文件写入、损坏文件原样保留、导入/导出与 ID 冲突拷贝 |
| 赛季玩法处理器 | `src/POE2Radar.Core/Modes/MechanicHandlers.cs` | `IOfflineMechanicHandler`、`OfflineMechanicHandlerBase`、`MechanicRuntimeState`、8 个具体玩法状态机与 `MechanicHandlerRegistry` |
| 离线执行与会话管理 | `src/POE2Radar.Core/Modes/OfflineModeRunner.cs` | `OfflineModeRunner.Run`（`VirtualClock` 驱动、事件去重、单候选确定性仲裁、切图状态清理、SHA-256 `NormalizedDigest`）、`CompareRuns` 与 `ModeSessionManager`（取消/并发保护与最近 20 次历史） |
| 离线场景目录 | `src/POE2Radar.Core/Modes/OfflineScenarioCatalog.cs` | 10 个内置确定性离线验证场景（覆盖 4 种模式与 8 种玩法的通关/过滤/失败分支） |
| 独立 Web 界面与 HTTP 接口 | `src/POE2Radar.Overlay/Web/ModesHtml.cs`, `ApiServer.cs` | `/modes` 中英双语单页应用及 13 个 `/api/modes/*` 纯离线 REST 端点 |

---

## 2. 启动命令与访问地址（Exact Startup Commands & Access URLs）

构建解决方案（Windows x64 / .NET 10 SDK）：

```powershell
dotnet build POE2Radar.slnx
```

### 2.1 纯离线自测套件（`--selftest-offline`）

无需 PoE2 客户端、无需管理员权限，执行离线 Modes / Mechanics / RunProfile / HTTP 接口回归验证：

```powershell
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest-offline
```

### 2.2 独立离线 Modes 服务器（`--modes-server`）

仅监听本机回环（`localhost`），不触碰游戏进程，并完整保留既有 `--tree-server` 启动模式不受影响：

```powershell
# 使用默认目录（<AppBase>/config/run-profiles）在 7781 端口启动
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --modes-server 7781

# 指定隔离数据目录（推荐用于自动化验证或独立方案库）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --modes-server 7781 --data-dir <isolated-dir>
```

### 2.3 访问地址

| 入口 | URL | 说明 |
|---|---|---|
| 独立离线 Modes 工作台 | `http://localhost:7781/modes` | 通过 `--modes-server 7781` 启动后访问，提供方案编辑、校验、导入/导出、离线场景运行与两次运行对比 |
| 主控制台入口链接 | `http://localhost:7777/` | 常规运行 `Overlay` 时，Web Dashboard 顶部/导航栏提供指向 `/modes`（`http://localhost:7777/modes`）的直达链接 |

---

## 3. 存储布局与安全规则（Storage Layout & Safety Rules）

默认存储目录为 `config/run-profiles/`（可通过 `--data-dir <dir>` 或 `RunProfileStore(storageDir, buildRegistry)` 指定隔离目录）。

### 3.1 目录文件结构

```text
config/run-profiles/
├── preset_deadeye_campaign.json            # 内置预设 1：锐眼剧情开荒
├── preset_deadeye_endgame_expedition.json  # 内置预设 2：锐眼终局先祖秘藏
├── preset_deadeye_endgame_breach.json      # 内置预设 3：锐眼终局裂隙迷雾
├── preset_deadeye_endgame_hybrid.json      # 内置预设 4：锐眼终局全玩法混刷
├── <safeId>.json                           # 用户自定义或导入的运行方案
├── active_selection.json                   # 当前激活方案 ID：{ "activeProfileId": "..." }
└── deleted_presets.json                    # 用户显式删除的内置预设 ID 列表（防止重载复活）
```

### 3.2 存储与校验安全规则

1. **严格安全 ID 正则（无显示名路径）**：
   - 文件名严格由 `RunProfile.Id` 派生为 `<safeId>.json`，**绝不使用用户可自由输入的显示名称 `Name` 构造路径**。
   - `RunProfileStore.IsValidProfileId` 强制校验正则 `^[a-z0-9][a-z0-9_-]{1,63}$`（2~64 个字符，仅限小写字母、数字、`-` 与 `_`，禁止空格、大写、路径分隔符与 `..`）。
   - `GetSafeProfilePath` 进一步以 `Path.GetFullPath` 校验解析结果必须以存储根目录前缀开头，杜绝路径穿越。
2. **原子临时文件写入（`WriteFileAtomic`）**：
   - 写入任何方案文件、`active_selection.json` 或 `deleted_presets.json` 时，先以 `FileMode.CreateNew` 创建同目录临时文件 `<path>.<guid>.tmp`，以 UTF-8 无 BOM 写入并调用 `fs.Flush(flushToDisk: true)`，随后执行 `File.Move(tmpPath, path, overwrite: true)` 原子替换；异常时尽力清理 `.tmp` 文件，避免断电或崩溃产生半写文件。
3. **损坏文件原样保留（Corrupt-File Preservation）**：
   - 启动或 `Reload()` 扫描 `*.json` 时，遇到 JSON 语法错误、根节点非对象、缺失/非法 `id` 或不支持的高版本 `schemaVersion` 文件时，**绝不覆盖、删除或静默改写原文件**，而是记录为 `CorruptedProfileFileInfo(FileName, FullPath, ErrorEn, ErrorZh)`，通过 `GetCorruptedFiles()` 与 `GET /api/modes/profiles` 的 `corruptedFiles` 字段向用户显式告警，便于人工恢复。
4. **可执行代码片段拒绝与长度上限**：
   - `ModeJson.ContainsForbiddenExecutableCode` 拒绝 `name`、`notes`、`campaignProfileId` 及任意 `SettingValueKind.String` 配置项中包含 `<script`、`javascript:`、`function(` 或 `eval(`（不区分大小写），返回错误码 `forbidden_code_pattern`。
   - 长度限制：`name <= 80` 字符、`notes <= 2000` 字符、字符串型配置项 `<= 80` 字符；玩法 `priority` 必须在 `0..1000` 之间。
5. **前向 Schema 版本拒绝（`schemaVersion = 1`）**：
   - 当前支持版本固定为 `RunProfile.CurrentSchemaVersion = 1`。
   - `schemaVersion > 1` 在校验、导入及磁盘加载时统一拒绝（错误码 `unsupported_schema_version`），防止旧版本程序误解或覆盖未来新版方案；`schemaVersion < 1` 返回 `invalid_schema_version`。
6. **内置预设防复活与导入防覆盖**：
   - 删除内置预设时，其 ID 会写入 `deleted_presets.json`，后续重启或 `Reload()` 不会自动重新生成；若用户再次以同一 ID 创建方案，则从 `deleted_presets.json` 移除标记。
   - 导入 JSON 时若 `id` 与现有方案冲突，不会覆盖原方案，而是自动分配唯一拷贝 ID（`<base>_copy_N`），返回 `savedAsCopy = true`、`originalId = "<oldId>"` 并将副本 `isPreset` 置为 `false`。

### 3.3 四个内置锐眼预设（Built-in Deadeye Presets）

四个内置预设均绑定 `BuildProfileRegistry` 中的 `buildProfileId = "deadeye_leveling"`：

| 预设 ID | 名称 | 模式 (`modeId`) | 核心配置摘要 |
|---|---|---|---|
| `preset_deadeye_campaign` | 锐眼剧情开荒 (Deadeye Campaign) | `campaign` | `campaignProfileId="act1_act2_route"`（仅覆盖显式 7 个区域），`allowOptionalMechanics=false`，`stopOnUnknownZone=true`，`maxZoneTicks=40`；玩法均默认关闭 |
| `preset_deadeye_endgame_expedition` | 锐眼终局先祖秘藏 (Deadeye Endgame Expedition) | `endgame` | `minMapClearPct=80`，`bossRequired=true`，`maxMapTicks=60`；启用 `expedition`（P90，日志优先）与 `strongbox`（P45，`minRarity="Rare"`） |
| `preset_deadeye_endgame_breach` | 锐眼终局裂隙迷雾 (Deadeye Endgame Breach) | `endgame` | `minMapClearPct=80`，`bossRequired=true`，`maxMapTicks=60`；启用 `breach`（P90，`targetSplinterThreshold=12`）与 `delirium`（P65，`targetRewardStage=4`） |
| `preset_deadeye_endgame_hybrid` | 锐眼终局全玩法混刷 (Deadeye Endgame Hybrid) | `endgame` | `minMapClearPct=85`，`bossRequired=true`，`maxMapTicks=80`；启用全部 8 种玩法，优先级按 85 → 75 → 65 → 60 → 55 → 50 → 45 → 40 递减 |

---

## 4. `RunProfile` 完整 JSON 示例与字段参考

### 4.1 完整合法 `RunProfile` JSON 示例

```json
{
  "schemaVersion": 1,
  "id": "deadeye_t5_expedition_breach",
  "name": "锐眼 T5 炸坟裂隙混刷 (Deadeye T5 Expedition + Breach)",
  "modeId": "endgame",
  "buildProfileId": "deadeye_leveling",
  "campaignProfileId": null,
  "modeSettings": {
    "minMapClearPct": 80,
    "bossRequired": true,
    "requireAllEnabledMechanics": false,
    "maxMapTicks": 60
  },
  "mechanics": [
    {
      "id": "expedition",
      "enabled": true,
      "priority": 90,
      "settings": {
        "maxRemnantRisk": 6,
        "prioritizeLogbooks": true,
        "minExplosivesToCommit": 2
      }
    },
    {
      "id": "breach",
      "enabled": true,
      "priority": 75,
      "settings": {
        "minTimeRemainingSec": 15,
        "targetSplinterThreshold": 10,
        "abortOnLowStability": true
      }
    },
    {
      "id": "strongbox",
      "enabled": true,
      "priority": 45,
      "settings": {
        "minRarity": "Rare",
        "rollCurrency": false,
        "skipCorrupted": false
      }
    }
  ],
  "isPreset": false,
  "notes": "Offline planning profile prioritizing Expedition logbooks over Breach splinters.",
  "updatedAtUtc": "2026-12-19T00:00:00Z"
}
```

### 4.2 `RunProfile` 与 `RunMechanicConfig` 字段参考

| 字段 | 类型 | 必填 / 默认值 | 校验与语义说明 |
|---|---|---|---|
| `schemaVersion` | `int` | 必填，默认 `1` | 必须等于 `1`；`< 1` 返回 `invalid_schema_version`，`> 1` 返回 `unsupported_schema_version` |
| `id` | `string` | 必填 | 必须匹配 `^[a-z0-9][a-z0-9_-]{1,63}$`；创建时不可与已有方案重复（`duplicate_id`），直接决定磁盘文件名 `<id>.json` |
| `name` | `string` | 必填 | 人类可读展示名，去空白后长度 `1..80`，禁止包含可执行代码片段 |
| `modeId` | `string` | 必填，默认 `"campaign"` | 必须存在于 `ModeRegistry`：`campaign`、`endgame`、`ascendancy` 或 `boss` |
| `buildProfileId` | `string` | 必填，默认 `"deadeye_leveling"` | 必须存在于 `BuildProfileRegistry`（如内置 `deadeye_leveling`、`witch_infernalist_sample` 或外部 `config/builds/*.json`） |
| `campaignProfileId` | `string?` | 仅 `campaign` 使用，默认 `null` | `modeId="campaign"` 时必须存在于 `ModeRegistry.CampaignProfiles`（`act1_clearfell` 或 `act1_act2_route`）；保存时与 `modeSettings.campaignProfileId` 自动双向同步 |
| `modeSettings` | `object` | 可选，默认 `{}` | 键必须属于所选 `modeId` 的 `SettingSchema`，逐项校验类型、数值范围、枚举值与安全字符串；缺失项运行时回退到注册表默认值 |
| `mechanics` | `RunMechanicConfig[]` | 可选，默认 `[]` | 不可包含重复 `id`（`duplicate_mechanic`）；未列出的注册玩法在运行时默认按 `enabled=false` 及默认优先级初始化 |
| `mechanics[].id` | `string` | 必填 | 必须存在于 `MechanicRegistry`（8 种之一） |
| `mechanics[].enabled` | `bool` | 必填 | 若为 `true`，其 `id` 必须与当前 `modeId` 兼容，否则校验失败（`incompatible_mode`） |
| `mechanics[].priority` | `int` | 默认 `50` | 整数范围 `0..1000`，数值越大在单 Tick 仲裁中优先级越高 |
| `mechanics[].settings` | `object` | 可选，默认 `{}` | 键必须属于对应玩法的 `SettingSchema`，逐项执行类型、范围与枚举校验 |
| `isPreset` | `bool` | 默认 `false` | 标记是否为内置预设；复制与导入生成的方案自动置为 `false` |
| `notes` | `string` | 可选，默认 `""` | 备注说明，最长 `2000` 字符，禁止包含可执行代码片段 |
| `updatedAtUtc` | `string` (ISO-8601) | 自动更新 | 保存、重命名或复制时由服务端自动更新为当前 UTC 时间 |

---

## 5. 4 种模式 × 8 种赛季玩法覆盖矩阵与确定性仲裁规则

### 5.1 4 种运行模式（`ModeRegistry`）

| 模式 ID | 中/英文名 | 模式配置项（键 / 类型 / 默认 / 范围） | 可完成条件（`Completed`） | 不可完成 / 失败 / 超时条件 |
|---|---|---|---|---|
| `campaign` | 剧情 (`Campaign`) | `campaignProfileId` (`Enum`, 默认 `"act1_clearfell"`, 可选 `act1_clearfell` / `act1_act2_route`)<br>`allowOptionalMechanics` (`Bool`, 默认 `false`)<br>`stopOnUnknownZone` (`Bool`, 默认 `true`)<br>`maxZoneTicks` (`Int`, 默认 `40`, `5..200`) | 场景中全部 `mode_objective` 目标均已完成（跨区保留 `PreservedCampaignGoals`），且未触发未知区域拦截、失败事件或单区超时 | • 进入所选剧情路线覆盖列表之外的区域且 `stopOnUnknownZone=true` → 立即以 **`BlockedUnknownZone`**（`unknown_zone_blocked`）停止<br>• 单区域停留 `zoneTicks >= maxZoneTicks` → **`Timeout`**（`campaign_zone_timeout`）<br>• 收到 `mode_fail` 或目标未达成 → **`Failed`** |
| `endgame` | 终局 (`Endgame`) | `minMapClearPct` (`Int`, 默认 `80`, `20..100`)<br>`bossRequired` (`Bool`, 默认 `true`)<br>`requireAllEnabledMechanics` (`Bool`, 默认 `false`)<br>`maxMapTicks` (`Int`, 默认 `60`, `10..300`) | `MapClearPct >= minMapClearPct`；若 `bossRequired=true` 则需收到 `mode_boss`；若 `requireAllEnabledMechanics=true` 则所有启用且兼容的玩法状态必须均为 `Completed` | • 清图率不足、缺少必需地图首领击杀，或 `requireAllEnabledMechanics=true` 时任一启用玩法非 `Completed`（含 `NotEncountered`/`Skipped`/`Expired`/`Failed`）→ **`Failed`**（`objectives_unmet`）<br>• 超过 `min(scenario.MaxTicks, maxMapTicks)` 仍未完成 → **`Timeout`**（`max_ticks_timeout`） |
| `ascendancy` | 升华 (`Ascendancy`) | `trialType` (`Enum`, 默认 `"sekhemas"`, 可选 `sekhemas` / `chaos`)<br>`requiredRooms` (`Int`, 默认 `3`, `1..10`)<br>`maxHonourLossPct` (`Int`, 默认 `70`, `10..100`)<br>`bossStageRequired` (`Bool`, 默认 `true`) | `RoomsCompleted >= requiredRooms`，累计 `HonourLossPct <= maxHonourLossPct`，且 `bossStageRequired=true` 时已通过 `mode_boss` 试炼首领阶段 | • 累计荣誉损耗 `HonourLossPct > maxHonourLossPct` → 立即以 **`Failed`**（`honour_budget_exceeded`）终止，后续房间不再执行<br>• 房间数不足或未击败试炼首领 → **`Failed`**（`objectives_unmet`）<br>• 耗尽 `MaxTicks` → **`Timeout`** |
| `boss` | 首领 (`Boss`) | `targetBossId` (`String`, 默认 `"count_geonor"`)<br>`requireAllPhases` (`Bool`, 默认 `true`)<br>`maxDeaths` (`Int`, 默认 `1`, `0..6`)<br>`enrageTimeoutTicks` (`Int`, 默认 `40`, `5..120`) | 击败匹配 `targetBossId` 的 `mode_boss` 事件，若 `requireAllPhases=true` 则需完成场景内全部匹配的 `mode_boss_phase` 阶段，且 `Deaths <= maxDeaths` | • 死亡次数 `Deaths > maxDeaths` → 立即以 **`Failed`**（`max_deaths_exceeded`）终止<br>• `tick >= enrageTimeoutTicks` 且尚未击败首领 → **`Timeout`**（`boss_enrage_timeout`）<br>• 阶段未全清或未击杀目标首领 → **`Failed`**（`objectives_unmet`） |

#### 剧情模式显式区域覆盖说明（绝不虚报全六章实机覆盖）

`campaign` 模式仅承认以下两套离线覆盖列表；**任何未列出的区域都会被诚实识别为未覆盖区域**，不宣称全 6 章已完成实机验证：

| `campaignProfileId` | 名称 | 显式覆盖区域（`CoveredZones`） | 遇到列表外区域的行为 |
|---|---|---|---|
| `act1_clearfell` | Act 1 Clearfell Route（第一章清林路线） | `G1_town`, `G1_2`（2 个区域） | `stopOnUnknownZone=true` 时立即以 `BlockedUnknownZone` 停机 |
| `act1_act2_route` | Act 1 - Act 2 Covered Route（第一章至第二章覆盖路线） | `G1_town`, `G1_2`, `G1_3`, `G1_4`, `G1_15`, `G2_town`, `G2_1`（7 个区域） | `stopOnUnknownZone=true` 时立即以 `BlockedUnknownZone` 停机 |

---

### 5.2 8 种赛季玩法覆盖矩阵（`MechanicRegistry` & `MechanicHandlers`）

> **重要区分：`MappedLeagueMechanic` vs `IsSimulatedLocalRule`（切勿与 `RadarSettings.MechanicStyle` 混淆）**
>
> - `Poe2Live.LeagueMechanic`（`src/POE2Radar.Core/Game/Poe2Live.cs`）仅包含 `Expedition`、`Breach`、`Ritual`、`Delirium`、`Abyss` 等枚举项，**不包含** `Essence`、`Strongbox` 或 `Vaal`。
> - `RadarSettings.MechanicStyle`（`src/POE2Radar.Overlay/RadarSettings.cs`）中虽然存在 `Essence` 与 `Strongbox` 的配置，但那**仅用于雷达覆盖层绘制图标形状与颜色**，并非游戏内存 `LeagueMechanic` 检测枚举。
> - 因此，下表中 `essence`、`strongbox`、`vaal` 显式标记为 **`MappedLeagueMechanic = null`、`IsSimulatedLocalRule = true`**，明确声明其当前仅以本地离线模拟事件规则运行。

| 玩法 ID | 中/英文名（别名） | `MappedLeagueMechanic` | `IsSimulatedLocalRule` | 兼容模式 (`CompatibleModeIds`) | 默认优先级 | 行为改变配置项（键 / 默认 / 范围 / 决策影响） |
|---|---|---|---|---|---|---|
| `expedition` | 先祖秘藏（炸坟）/`Expedition`<br>(`炸坟`, `先祖秘藏`, `expedition`, `logbook`) | `Poe2Live.LeagueMechanic.Expedition` | `false` | `endgame`, `campaign` | `80` | • `maxRemnantRisk` (`Int`, `6`, `1..10`)：遗址 `remnantRisk > maxRemnantRisk` 时跳过（`skip_hazardous_remnant`）<br>• `prioritizeLogbooks` (`Bool`, `true`)：存在日志标记时优先执行 `blast_logbook_stage` 并累计 `logbooksSecured`<br>• `minExplosivesToCommit` (`Int`, `2`, `1..5`)：首次爆破前 `explosivesAvailable < minExplosivesToCommit` 时跳过（`skip_low_explosives`） |
| `breach` | 裂隙 / `Breach`<br>(`裂隙`, `breach`) | `Poe2Live.LeagueMechanic.Breach` | `false` | `endgame`, `campaign` | `70` | • `minTimeRemainingSec` (`Int`, `15`, `5..60`)：初发现时剩余时间不足则跳过（`skip_low_time`）<br>• `targetSplinterThreshold` (`Int`, `10`, `1..50`)：累计碎片达标即 `Completed`；倒计时归零未达标则 `Expired`<br>• `abortOnLowStability` (`Bool`, `true`)：稳定度 `< 25%` 时安全提前退出（`Skipped`）；关闭时若稳定度跌至 `0%` 则 `Failed` |
| `ritual` | 祭祀 / `Ritual`<br>(`祭祀`, `ritual`) | `Poe2Live.LeagueMechanic.Ritual` | `false` | `endgame`, `campaign` | `65` | • `maxAltarsToRun` (`Int`, `3`, `1..4`)：目标祭坛数为 `min(maxAltarsToRun, totalAltars)`<br>• `minTributeForDefer` (`Int`, `800`, `100..5000`)：累计贡品达标时标记 `deferredReward=1`<br>• `skipChaosHazard` (`Bool`, `true`)：存在 `hasChaosHazard` 时跳过（`skip_chaos_hazard`） |
| `delirium` | 惊悸迷雾 / `Delirium`<br>(`迷雾`, `惊悸迷雾`, `delirium`) | `Poe2Live.LeagueMechanic.Delirium` | `false` | **`endgame` 仅限终局** | `60` | • `targetRewardStage` (`Int`, `4`, `1..10`)：期望奖励层数<br>• `maxFogDepthRisk` (`Int`, `7`, `1..10`)：深度风险超限时安全提前中止（已达目标层则 `Completed`，否则 `Skipped`）<br>• `endEarlyAtTarget` (`Bool`, `false`)：达到 `targetRewardStage` 后立即 `end_delirium_early` 锁定收益 |
| `abyss` | 深渊 / `Abyss`<br>(`深渊`, `abyss`) | `Poe2Live.LeagueMechanic.Abyss` | `false` | `endgame`, `campaign` | `55` | • `maxBranches` (`Int`, `3`, `1..4`)：最多追踪 `min(maxBranches, totalBranches)` 个分支<br>• `enterAbyssalDepths` (`Bool`, `true`)：生成深渊深处时决定是进入清理（`depthsCleared=1`）还是在宝箱处收手（`depthsSkipped=1`）<br>• `maxChaseDistance` (`Int`, `120`, `30..250`)：追踪距离超限时跳过（`skip_long_chase`） |
| `essence` | 精髓 / `Essence`<br>(`精髓`, `essence`) | `null`（本地模拟规则） | **`true`** | `endgame`, `campaign` | `50` | • `minEssenceTier` (`Int`, `2`, `1..6`)：低于此阶跳过（`skip_low_tier_essence`）<br>• `useVaalCorruption` (`Bool`, `false`)：开启且未腐化时先花 1 Tick 腐化（阶数 `+1` 上限 `8`），下一 Tick 再释放<br>• `skipHighTierThreshold` (`Int`, `6`, `2..8`)：初发现阶数 `>= skipHighTierThreshold` 时跳过（`skip_high_tier_essence`） |
| `strongbox` | 保险箱 / `Strongbox`<br>(`保险箱`, `strongbox`) | `null`（本地模拟规则） | **`true`** | `endgame`, `campaign` | `45` | • `minRarity` (`Enum`, `"Magic"`, `Normal`/`Magic`/`Rare`/`Unique`)：稀有度不足时若无法升级则跳过<br>• `rollCurrency` (`Bool`, `false`)：未腐化且稀有度低于 `minRarity` 与 `Rare` 时先花 1 Tick 洗为 `Rare` 再开启<br>• `skipCorrupted` (`Bool`, `false`)：开启时跳过已腐化保险箱（`skip_corrupted_strongbox`） |
| `vaal` | 瓦尔 / `Vaal`<br>(`瓦尔`, `vaal`) | `null`（本地模拟规则） | **`true`** | `endgame`, `campaign` | `40` | • `enterSideArea` (`Bool`, `true`)：为 `false` 时跳过发现的瓦尔侧区（`skip_vaal_side_area`）<br>• `targetVesselCount` (`Int`, `2`, `1..5`)：需清理的瓦尔容器目标数<br>• `abortOnCurseHazard` (`Bool`, `true`)：触发 `hasCurseHazard` 时安全撤退（`abort_vaal_curse`） |

> **兼容性说明**：`ascendancy` 与 `boss` 模式下**不兼容任何上述 8 种赛季玩法**；若在方案中对不兼容模式开启玩法，`RunProfileStore` 与 `OfflineModeRunner` 均会在校验阶段拒绝（`incompatible_mode`）。在 `campaign` 模式下，除 `delirium` 外其余 7 种玩法兼容，但还必须显式开启 `modeSettings.allowOptionalMechanics = true` 才会在剧情推进中执行。

---

### 5.3 确定性仲裁、去重与区域生命周期规则（`OfflineModeRunner`）

`OfflineModeRunner.Run` 使用 `VirtualClock` 与固定种子 `new Random(seed)` 逐 Tick（`0 .. maxTicks`）执行，保证相同 `(profile, scenario, seed)` 产生完全一致的时间线与 SHA-256 `NormalizedDigest`：

1. **运行前深拷贝与守卫校验**：入口立即 `profile.Clone()` 防止外部修改污染运行中状态，并调用 `offlineGuard.AssertZeroRealBackendAccess()`。
2. **`EventId` 幂等去重**：每个 Tick 摄入事件时检查 `seenEventIds.Add(ev.EventId)`；重复非空 `EventId` 直接跳过并累加 `DuplicateEventsIgnored`。
3. **区域切换（`zone_enter`）清理与剧情目标保留**：
   - 更新 `currentZone`、重置 `zoneTicks = 0`、递增 `ZoneTransitions` 并写入 `DecisionCandidateKind.ZoneTransition` 记录。
   - 对所有已启用且兼容的玩法调用 `handler.OnZoneChanged(state, currentZone)`：处于 `Discovered` 或 `InProgress` 的区域内活跃玩法会被标记为 `Skipped`（`zone_exit_cleanup`，`zoneAbortedCount++`），并清空区域内临时标志（`Flags`）。
   - **保留剧情跨区进度**：`ModeRuntimeTracker.PreservedCampaignGoals` 不受区域切换影响，确保已完成的剧情里程碑不会在过图时丢失。
4. **单候选确定性仲裁（每 Tick 仅推进 1 个候选）**：
   - 先过滤不满足条件的玩法并写入 `SkippedCandidateNote`（原因码含 `disabled`、`incompatible`、`campaign_optional_disabled`、`already_ended`、`missing_event` 或处理器返回的 `setting_filtered`/`expired`/`failed`）。
   - 所有处于可推进状态的玩法进入 `eligible` 列表，按 **`Priority DESC`**、相同时按 **`Id ASC`（`StringComparer.OrdinalIgnoreCase`）** 排序。
   - 仅执行排第 1 的 `winner.Handler.ApplyStep(...)`；其余候选玩法记录 `lower_priority` 或 `tie_broken_by_id`，主模式记录 `deferred_for_mechanic`。
   - 仅当本 Tick 无可推进玩法（`eligible.Count == 0`）且主模式存在待处理队列事件（`modeTracker.HasPendingWork`）时，推进 1 步主模式目标。
5. **被动时间流逝（`OnTickPassed`）**：每个 Tick 末尾对仍活跃的玩法调用 `OnTickPassed(state, config, tickStepSec)`（如 `BreachMechanicHandler` 按 `tickStepSec` 扣减 `timeRemainingSec`，归零时按是否达标转为 `Completed` 或 `Expired`）。
6. **终态收敛与对比分析（`CompareRuns`）**：
   - 当 `tick >= maxEventTick` 且无活跃玩法、无待处理模式事件时，依据模式规则收敛为 `Completed` 或 `Failed`；耗尽 `maxTicks` 仍未完成则收敛为 `Timeout`。
   - `OfflineModeRunner.CompareRuns(runA, runB)` 对比两次运行，提取玩法执行顺序 `MechanicOrderA/B`、首个时间线分歧 Tick（`FirstDivergentTick`）、状态/耗时/进度及各玩法指标差异（中英双语 `DifferencesEn` / `DifferencesZh`）。

### 5.4 内置 10 个确定性离线场景（`OfflineScenarioCatalog`）

| 场景 ID | 推荐模式 | 起始区域 | 默认种子 | 验证重点 |
|---|---|---|---|---|
| `endgame_expedition_breach_hybrid` | `endgame` | `Map_Canyon_T5` | `202601` | 旗舰双玩法优先级对决：第 1 Tick 同时发现先祖秘藏与裂隙，调换优先级即可直观翻转执行顺序、裂隙剩余时间与碎片产出 |
| `endgame_map_no_optional_events` | `endgame` | `Map_Strand_T4` | `202602` | 无可选玩法事件的纯刷图：验证 `requireAllEnabledMechanics=false` 时主线仍正常 `Completed` |
| `campaign_clearfell_covered` | `campaign` | `G1_town` | `202603` | 第一章覆盖路线（`G1_town -> G1_2`）：验证重复 `EventId` 去重与跨区保留 `PreservedCampaignGoals` |
| `campaign_unknown_zone_blocked` | `campaign` | `G1_town` | `202604` | 进入未覆盖区域 `G9_unknown_sanctuary`，验证诚实触发 `BlockedUnknownZone` 停机 |
| `ascendancy_sekhemas_pass` | `ascendancy` | `Trial_Sekhemas_Floor1` | `202605` | 塞赫玛试炼通关（3 房 + 试炼首领，总荣誉损耗 `55% <= 70%`） |
| `ascendancy_sekhemas_honour_fail` | `ascendancy` | `Trial_Sekhemas_Floor1` | `202606` | 第 2 房荣誉损耗升至 `85% > 70%`，立即 `Failed`（`honour_budget_exceeded`）且阻断第 3 房 |
| `boss_geonor_pass` | `boss` | `G1_15_Manor_Boss` | `202607` | 吉奥诺伯爵双阶段 + 0 死亡击败（`Completed`） |
| `boss_geonor_fail_deaths` | `boss` | `G1_15_Manor_Boss` | `202608` | 累计死亡 2 次超过 `maxDeaths=1`，立即 `Failed`（`max_deaths_exceeded`） |
| `endgame_all_six_remaining_mechanics_pass` | `endgame` | `Map_Crypt_T6` | `202609` | 依次完成祭祀、迷雾、深渊、精髓、保险箱、瓦尔 6 玩法，并切换至首领竞技场验证切图状态清理 |
| `endgame_mechanics_hazard_and_expire` | `endgame` | `Map_VaalRuins_T8` | `202610` | 全 8 种玩法非通关分支（配置过滤、高危跳过、超时失效）与终局主线收尾 |

---

## 6. 如何新增一种赛季玩法（Exact 3-Step Guide）

向离线 Modes 子系统新增一种玩法只需完成以下 3 个步骤，无需改动 Web 前端或 `ApiServer` 路由（`/modes` 界面和 `/api/modes/catalog` 会自动根据注册表 Schema 渲染配置表单与校验规则）：

### Step 1：在 `MechanicRegistry` 注册 Schema

编辑 `src/POE2Radar.Core/Modes/ModeAndMechanicRegistries.cs`，在 `MechanicRegistry._mechanics` 中追加一条 `MechanicDefinition`：

```csharp
new MechanicDefinition(
    Id: "shrine",
    NameEn: "Shrine",
    NameZh: "神龛",
    Aliases: ["神龛", "shrine"],
    DescriptionEn: "Capture nearby Shrines while skipping cursed or dangerous shrines.",
    DescriptionZh: "获取附近神龛增益，并按配置跳过高危或诅咒神龛。",
    MappedLeagueMechanic: null, // 若 Poe2Live.LeagueMechanic 无对应枚举，务必填 null
    IsSimulatedLocalRule: true, // 并显式标注为本地模拟规则
    SimulationRuleNoteEn: "Poe2Live.LeagueMechanic has no Shrine enum; executed via local simulated event rules.",
    SimulationRuleNoteZh: "Poe2Live.LeagueMechanic 暂无独立 Shrine 枚举，本项以本地模拟事件规则执行。",
    CompatibleModeIds: ["endgame", "campaign"],
    DefaultPriority: 35,
    Settings:
    [
        new SettingSchema(
            Key: "skipCursedShrine",
            LabelEn: "Skip Cursed Shrine",
            LabelZh: "跳过诅咒神龛",
            DescriptionEn: "Skip shrines flagged with curse hazards.",
            DescriptionZh: "检测到诅咒危害标记时跳过该神龛。",
            Kind: SettingValueKind.Bool,
            DefaultValue: ModeJson.Bool(true))
    ])
```

### Step 2：实现 `IOfflineMechanicHandler` 并注册到 `MechanicHandlerRegistry`

编辑 `src/POE2Radar.Core/Modes/MechanicHandlers.cs`：

1. 继承 `OfflineMechanicHandlerBase` 实现新处理器，覆写 `OnDiscover`、`EvaluateCandidate`、`ApplyStep`（若玩法受时间流逝或增量事件影响，再覆写 `OnProgress` / `OnTickPassed`）：
   ```csharp
   public sealed class ShrineMechanicHandler : OfflineMechanicHandlerBase
   {
       public ShrineMechanicHandler() : base("shrine") { }

       protected override void OnDiscover(MechanicRuntimeState state, ScenarioEvent ev, RunMechanicConfig config, Random rng)
       {
           var cursed = ModeJson.TryGetBool(ev.Data, "isCursed", out var c) && c;
           state.Status = MechanicOutcomeStatus.Discovered;
           state.ZoneActive = true;
           state.DiscoveredTick = ev.Tick;
           state.ProgressCurrent = 0;
           state.ProgressTarget = 1;
           state.SetFlag("isCursed", cursed);
           state.SetMetric("shrinesCaptured", 0);
       }

       public override MechanicStepEvaluation EvaluateCandidate(MechanicRuntimeState state, RunMechanicConfig config)
       {
           if (!state.ZoneActive || state.Status is not (MechanicOutcomeStatus.Discovered or MechanicOutcomeStatus.InProgress))
               return InactiveEvaluation(state);

           if (state.GetFlag("isCursed") && GetBoolSetting(config, "skipCursedShrine", true))
           {
               const string en = "Skipped cursed Shrine (skipCursedShrine=true).";
               const string zh = "已开启跳过诅咒神龛配置，跳过该神龛。";
               return new MechanicStepEvaluation(false, "skip_cursed_shrine", "skipped", en, zh, "setting_filtered", en, zh);
           }

           return new MechanicStepEvaluation(true, "capture_shrine", "completed", "Capture Shrine buff.", "获取神龛增益。");
       }

       public override void ApplyStep(MechanicRuntimeState state, RunMechanicConfig config, Random rng)
       {
           var eval = EvaluateCandidate(state, config);
           if (!eval.HasCandidate)
           {
               if (eval.SkipReasonCode == "setting_filtered")
                   MarkSettingSkipped(state, eval.Action, eval.SkipReasonEn ?? eval.SummaryEn, eval.SkipReasonZh ?? eval.SummaryZh);
               return;
           }

           state.SetMetric("shrinesCaptured", 1);
           state.ProgressCurrent = 1;
           state.Status = MechanicOutcomeStatus.Completed;
           state.ZoneActive = false;
           state.LastAction = eval.Action;
           state.LastOutcome = "completed";
           state.SummaryEn = "Shrine captured.";
           state.SummaryZh = "神龛已获取。";
       }
   }
   ```
2. 在同文件底部的 `MechanicHandlerRegistry._handlers` 列表中加入 `new ShrineMechanicHandler()`。

### Step 3：补充离线通过/过滤场景与 `--selftest-offline` 测试

1. 在 `src/POE2Radar.Core/Modes/OfflineScenarioCatalog.cs` 中添加（或扩展）包含新玩法 `mechanic_discover` 事件的通关场景与配置过滤/失败场景。
2. 在 `src/POE2Radar.Overlay/Scripting/ScriptSelfTest.cs` 的 `--selftest-offline` 套件中新增断言：
   - 验证配置变更确实改变执行结果（例如 `skipCursedShrine=true` 产出 `Skipped` vs `false` 产出 `Completed`）。
   - 验证相同种子运行两次 `NormalizedDigest` 严格一致且 `RealBackendAccessCount == 0`。
3. 重新编译并运行自测确认全绿：
   ```powershell
   dotnet build POE2Radar.slnx
   dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest-offline
   ```

---

## 7. HTTP API 参考（`/modes` 与 13 个 `/api/modes/*` 端点）

所有端点均在 `ApiServer` 中以 UTF-8 `camelCase` JSON 与字符串枚举形式提供，仅绑定本机回环地址（独立模式默认 `http://localhost:7781`，主程序模式 `http://localhost:7777`），不接触游戏进程内存或输入设备。

### 7.1 页面与 13 个 REST 端点总览

| # | 方法 | 路径 | Query / Request Body | 响应摘要 |
|---|---|---|---|---|
| — | `GET` | `/modes` | 无 | 返回 `ModesHtml` 离线中英双语运行方案与模拟工作台单页 HTML |
| 1 | `GET` | `/api/modes/catalog` | 无 | 返回 `{ modes, mechanics, campaignProfiles, buildProfiles, scenarios }` 完整只读元数据目录 |
| 2 | `GET` | `/api/modes/profiles` | 无 | 返回 `{ profiles, activeProfileId, corruptedFiles }`（含磁盘损坏文件告警列表） |
| 3 | `POST` | `/api/modes/profile` | Query：`?create=true\|false`（默认 `false`）<br>Body：完整 `RunProfile` JSON | 校验并原子落盘方案；成功返回 `{ ok: true, profile, activeProfileId }`，校验失败返回 `400` + `{ ok: false, errors: FieldValidationError[] }` |
| 4 | `DELETE` | `/api/modes/profile` | Query：`?id=<safeId>` | 删除指定方案（内置预设写入 `deleted_presets.json`），返回 `{ ok: true, activeProfileId }`；不存在返回 `404` |
| 5 | `POST` | `/api/modes/profile/duplicate` | Body：`{ "id": "<sourceId>", "newName": "<optional>" }` | 深度克隆并生成唯一 `_copy_N` ID（`isPreset=false`），返回 `{ ok: true, profile }` |
| 6 | `POST` | `/api/modes/profile/rename` | Body：`{ "id": "<safeId>", "name": "<newName>" }` | 仅修改展示名称（保持 ID 与文件路径不变），返回 `{ ok: true, profile }` |
| 7 | `GET` | `/api/modes/profile/export` | Query：`?id=<safeId>` | 导出格式化 `RunProfile` JSON（适合另存为 `<id>.json`）；不存在返回 `404` |
| 8 | `POST` | `/api/modes/profile/import` | Body：原始 `RunProfile` JSON 文本 | 校验版本与字段后导入；若 ID 已存在自动另存为副本，返回 `{ ok, profile, savedAsCopy, originalId, errors }` |
| 9 | `POST` | `/api/modes/active` | Body：`{ "id": "<safeId>" }` | 切换并持久化当前激活方案到 `active_selection.json`；若存在其他方案的运行中会话则自动停止，返回 `{ ok: true, activeProfileId }` |
| 10 | `GET` | `/api/modes/session` | 无 | 返回当前 `ModeSessionManager` 状态与最近运行历史：`{ session: RunSessionInfo, history: ModeRunResult[] }` |
| 11 | `POST` | `/api/modes/run` | Body：`{ "profileId": "<id>", "scenarioId": "<scenarioId>", "seed": 202601 }`（可选 `stepDelayMs`） | 以指定方案和离线场景运行确定性模拟（`RealBackendAccessCount == 0`），返回 `{ ok: true, result: ModeRunResult, session: RunSessionInfo }` |
| 12 | `POST` | `/api/modes/stop` | 无 | 取消当前运行中的模拟会话，返回 `{ ok: true, session: RunSessionInfo }` |
| 13 | `POST` | `/api/modes/compare` | Body：`{ "runA": ModeRunResult, "runB": ModeRunResult, "labelA?": "...", "labelB?": "..." }` | 调用 `OfflineModeRunner.CompareRuns` 返回 `ModeRunComparison`（执行顺序、首个分歧 Tick 与双语差异列表） |

### 7.2 校验错误格式（`FieldValidationError`）

当保存、重命名、复制、切换激活方案或导入发生校验错误时，接口返回 `400 Bad Request` 及统一双语字段错误数组：

```json
{
  "ok": false,
  "errors": [
    {
      "field": "mechanics[delirium].enabled",
      "code": "incompatible_mode",
      "messageEn": "Mechanic 'Delirium' (delirium) cannot be enabled in mode 'Campaign' (campaign). Compatible modes: [endgame].",
      "messageZh": "玩法 '惊悸迷雾'（delirium）不能在 '剧情'（campaign）模式下启用。兼容模式：[endgame]。"
    }
  ]
}
```

---

## 8. 已知限制与诚实边界（Known Limitations）

1. **模拟事件不代表实机验证行为**：`OfflineModeRunner` 消费的是 `OfflineScenarioCatalog` 中预置或手动构造的确定性 `ScenarioEvent`，用于验证运行方案 Schema、优先级仲裁、状态机分支与回归一致性，**绝不代表已在真实 PoE2 游戏客户端中验证过战斗、拾取、导航或赛季交互**。任何涉及真实游戏进程的偏移、实体与 UI 行为仍须按 [MANUAL_TEST_REQUIRED.md](../MANUAL_TEST_REQUIRED.md) 实机核验。
2. **剧情路线仅覆盖明确列出的区域**：`act1_clearfell`（2 个区域）与 `act1_act2_route`（7 个区域）是仅有的显式覆盖列表；其余章节与区域在 `stopOnUnknownZone=true` 下将主动停止并返回 `BlockedUnknownZone`，绝不伪造全 6 章剧情覆盖。
3. **本地模拟规则玩法尚无实机内存检测枚举**：`essence`、`strongbox`、`vaal` 在 `Poe2Live.LeagueMechanic` 中没有独立枚举（`MappedLeagueMechanic = null`、`IsSimulatedLocalRule = true`），不可将其与 `RadarSettings.MechanicStyle` 的雷达图标样式混为一谈。
4. **仅限本机回环与单并发会话**：`--modes-server` 仅面向本机回环访问（`localhost`），不提供远程鉴权；`ModeSessionManager` 同一时刻仅维持 1 个活跃运行会话（新启动或切换激活方案会自动取消前序会话），内存中最多保留最近 20 条运行历史（`maxHistory = 20`），进程重启后运行历史会清空，但 `config/run-profiles/` 中的方案与 `active_selection.json` 持久保留。
