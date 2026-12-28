# POE2Radar 系统架构文档

本文档记录 POE2Radar 的模块边界、脚本运行时、领域模型、策略调度管线、第一章自动化代理与跨楼层拓扑（`Act1MissionCatalog`、`CampaignProgressReconciler`、`ZoneFloorGraph`、`MemoryStateModels`、`MemoryVerifiedUiOps`）、离线仿真与回放架构、离线数据驱动构筑引擎（`BuildEngine`）、独立离线被动天赋树模拟器（`PassiveTree` / `/passive-tree`）、离线模式与赛季玩法运行方案引擎（`Modes` / `/modes`），以及后续演进方向。所有类型名、文件路径、路由和状态定义均对应当前仓库源码。第一章正式脚本规范与实机排障总结见 [ACT1_CAMPAIGN_LESSONS.md](ACT1_CAMPAIGN_LESSONS.md)，首领招式库见 [ACT1_BOSS_MOVES.md](ACT1_BOSS_MOVES.md)。

## 1. 系统概览与三项目边界规则

仓库包含三个 .NET 10（Windows x64）项目与一个独立 Node.js MCP 服务。每个项目保持单向依赖与清晰职责边界。

| 项目 | 路径 | 职责范围 | 禁止依赖 |
|---|---|---|---|
| `POE2Radar.Core` | `src/POE2Radar.Core/` | 外部只读进程内存读取（`OpenProcess` + `ReadProcessMemory`）、PoE2 偏移表（`Poe2Offsets.cs`）、AOB 特征码扫描、实时游戏状态与空间聚类地标读取（`Game/Poe2Live.cs`, `Game/MemoryStateModels.cs`）、领域模型（`WorldModel`, `AreaIdentity`）、**第一章代理与拓扑核心**（`Agent/*`：`Act1MissionCatalog`, `CampaignProgressReconciler`, `ZoneFloorGraph`, `PerceptionProjection`, `LayeredCostmap`, `ContextSteering`, `UtilityDecisionEngine`, `BehaviorTree`, `HtnMissionPlanner`, `ReactiveAgentKernel`）、带危险权重与视线简化的 A* 寻路（`AStarPathfinder`）、BFS 探索前沿（`FrontierExplorer`）、探索追踪（`ExplorationTracker`）、坐标投影（`MapProjection`, `CameraProjection`）、时间抽象（`IClock`）、内存补丁管理（`CheatManager`）、**离线数据驱动构筑引擎**（`BuildEngine/*`）、**离线官方被动天赋树引擎**（`PassiveTree/*` + 内嵌 GGG 1.0.0 数据）、**离线模式与赛季玩法编排引擎**（`Modes/*`） | 禁止引用 Direct2D、WinForms、`HttpListener`、Jint 或键鼠输入模块 |
| `POE2Radar.Overlay` | `src/POE2Radar.Overlay/` | 主循环（`RadarApp`，144Hz 渲染与 30Hz 世界刷新，常驻观测 `ZoneFloorGraphTracker`）、Direct2D 透明覆盖层、统一输入仲裁器（`InputArbiter`）、自动化规则引擎（`AutoRuleEngine`）、Jint 脚本引擎（`ScriptEngine` 与由 `Act1MissionCatalog` 生成的正式脚本 `00_act1_mission.js`）、零剪贴板内存校验 UI 事务引擎（`MemoryVerifiedUiOps`）、统一战斗引擎（`UnifiedCombatService`）、策略运行时与插件（`StrategyRunner`, `DecisionTraceLog`, `AutoFlaskPlugin`, `SessionRecorderPlugin`）、业务策略模块（`NavigatorService`, `DefaultArpgCombatRoutine`, `CampaignProfileMode`, `ReactiveMissionMode`）、离线物理模拟器与回放（`Simulation/*`）、本地并发 HTTP 服务与 Web 控制台（`ApiServer` 含 `/api/floor-graph`、`/api/memory/*`、`/api/ops/*`、`/api/combat/automation`、`/api/build/*`、`/api/tree/*` 与 `/api/modes/*`，支持 `--tree-server`、`--modes-server` 与 `--selftest-offline` 纯离线启动） | 禁止内嵌逆向扫描探针 CLI 逻辑 |
| `POE2Radar.Research` | `src/POE2Radar.Research/` | 开发期偏移探测、内存转储与版本校验 CLI（`--verify`, `--probe-npc`, `--probe-ui`, `--probe-quests` 等） | 不参与 `Overlay.exe` 发布打包 |
| `poe2radar-mcp` | `mcp-server/index.js` | Node.js stdio MCP 服务，将 `http://localhost:7777` 封装为 39 个 AI 工具（含 6 个 `BuildEngine` 工具与 6 个 `PassiveTree` 工具） | 不直接读写游戏进程内存 |

### 外部只读与安全约束

- 进程访问仅通过 Win32 外部进程 API 执行。项目不进行 DLL 注入、函数 Hook 或网络封包拦截。
- 键鼠模拟仅在游戏窗口处于前台、角色在局内、满足冷却且用户主动开启时生效，并受 `F6`（脚本启停）与 `F8`（自动规则总开关）控制。
- 实机运行时，`RadarApp` 将 `AutoRuleEngine`、`ScriptEngine` 与 `StrategyRunner` 全部接入共享的 `InputArbiter`。生存级药剂按键（`InputPriority.Survival`）可抢占普通脚本和导航动作，且脚本退出触发的 `ReleaseAll()` 不会打断在途生存按键。
- 模拟模式（Dry-Run）与离线回放通过 `DryRunInputGuard` 在对象装配期替换 `IScriptInput`，从结构上阻断真实操作系统输入。
- 构筑引擎（`BuildEngine`）、`/api/build/*`、被动天赋树模拟器（`PassiveTree`、`/passive-tree`、`/api/tree/*`、`--tree-server`）以及离线模式与赛季玩法引擎（`POE2Radar.Core/Modes`、`/modes`、`/api/modes/*`、`--modes-server`、`--selftest-offline`）严格保持**纯本地离线**，绝不枚举或附加 PoE2 游戏进程、绝不读取内存、绝不发送任何键鼠输入（`OfflineModeRunner` 由 `StrictOfflineGuard` 强制断言 `RealBackendAccessCount == 0`）。

## 2. 系统总体架构与核心决策

### 2.1 当前运行架构

系统将实时游戏采集、离线物理仿真与快照回放统一抽象在 `IScriptRuntime` 接口之后。`ScriptEngine` 与 `StrategyRunner` 均只消费不可变的 `ScriptGameSnapshot`、`IScriptInput` 与 `IClock`，不感知底层数据来自真实 PoE2 进程还是离线模拟器。

```mermaid
flowchart LR
    PoE2["PathOfExile.exe (游戏进程)"]
    Core["POE2Radar.Core (Poe2Live / WorldModel / AStarPathfinder / FrontierExplorer / CameraProjection / IClock)"]
    RadarApp["RadarApp (144Hz 渲染 / 30Hz 刷新)"]
    Sim["OfflineSimulatorRuntime (4 场景 2D 物理 + VirtualClock)"]
    Replay["SessionReplayRuntime (JSONL + RLE 快照回放)"]
    Runtime["IScriptRuntime (ScriptGameSnapshot / IScriptInput / IClock)"]
    Engine["ScriptEngine + ScriptSession (Jint 4 状态机)"]
    HostApi["ScriptHostApi (Scripting/Api 7 模块)"]
    Strategy["StrategyRunner (WorldModel / IBotMode / ICombatRoutine / IPlugin / NavigatorService)"]
    AutoRules["AutoRuleEngine (Survival 药剂与防御规则)"]
    Arbiter["InputArbiter (优先级仲裁 + 速率限制)"]
    Guard["DryRunInputGuard (记录 DryRunAction)"]
    NativeInput["NativeScriptInput (SendInputNative)"]
    OverlayUI["OverlayRenderer (Direct2D 覆盖层)"]
    BuildEng["BuildEngine (POE2Radar.Core 离线构筑引擎 / config/builds/*.json)"]
    PassiveTree["PassiveTree (POE2Radar.Core 官方 1.0.0 树 / config/passive-tree/)"]
    ModesEng["Modes (POE2Radar.Core 4 模式 / 8 玩法 / config/run-profiles/)"]
    Api["ApiServer (并发异步 HTTP :7777 / --tree-server / --modes-server)"]
    Web["Web UI (Dashboard + /passive-tree + /modes 离线工作台)"]
    MCP["mcp-server (39 个 stdio 工具)"]

    PoE2 --> Core
    Core --> RadarApp
    RadarApp --> OverlayUI
    RadarApp --> Api
    RadarApp --> Runtime
    RadarApp --> AutoRules
    BuildEng --> Api
    PassiveTree --> Api
    ModesEng --> Api
    Sim --> Runtime
    Replay --> Runtime
    Runtime --> Engine
    Runtime --> Strategy
    Engine --> HostApi
    HostApi --> Guard
    HostApi --> Arbiter
    Strategy --> Arbiter
    AutoRules --> Arbiter
    Arbiter --> NativeInput
    Api --> Web
    Api --> MCP
```

### 2.2 策略调度分层与扩展边界

策略运行时采用固定周期抢占式分层架构，由 `StrategyRunner` 统一驱动，所有输入经 `InputArbiter` 仲裁落地，每次决策写入 `DecisionTraceLog`。

```mermaid
flowchart TD
    Ingest["数据接入层 (RadarScriptRuntime / OfflineSimulatorRuntime / SessionReplayRuntime)"]
    WorldModel["WorldModel (实体轨迹 / 7 类事件 / TTL 黑名单 / 风筝向量)"]
    Profile["CampaignProfile (声明式区域与目标序列)"]
    Runner["StrategyRunner (抢占式决策周期 + DecisionTraceLog)"]
    Plugins["IPlugin 扩展 (AutoFlaskPlugin / SessionRecorderPlugin)"]
    Combat["ICombatRoutine (DefaultArpgCombatRoutine 索敌与风筝)"]
    BotMode["IBotMode (CampaignProfileMode / 后续 MapFarmMode)"]
    Nav["NavigatorService (A* 缓存 + SimplifyLos + FrontierExplorer + 4 级卡死恢复)"]
    Arbiter["InputArbiter (7 级优先级 + 60/s 限流)"]
    InputOut["输入后端 (NativeScriptInput / DryRunInputGuard / SimInput)"]
    AiLoop["AI MCP 闭环 (39 工具: 构筑与天赋树仿真 + 脚本调试 -> /api/sim/run 回归 -> Dry-Run -> 实机)"]

    Ingest --> WorldModel
    WorldModel --> Runner
    Profile --> BotMode
    Runner --> Plugins
    Runner --> Combat
    Runner --> BotMode
    Combat --> Nav
    BotMode --> Nav
    Plugins --> Arbiter
    Combat --> Arbiter
    BotMode --> Arbiter
    Nav --> Arbiter
    Arbiter --> InputOut
    AiLoop --> Profile
    AiLoop --> Ingest
```

### 2.3 核心架构决策

以下五项权衡决定了当前实现形态：

1. **C# 核心运行时配合 JavaScript 策略脚本**。底层内存解析、A* 寻路、坐标投影、领域状态机与并发控制留在强类型 C# 中，剧情和实验性逻辑用 Jint 4 执行 JS 脚本，兼顾性能、热更新与 AI 生成效率。
2. **2D 确定性物理模拟器**。仿真器使用网格可通行数组与可逆等距相机矩阵运行固定步长 2D 物理，不追求 3D 渲染保真度，保证脚本和策略回归在秒级内稳定复现。
3. **只读采集边界锁定**。离线重构不改动底层内存读取（`ProcessHandle`, `MemoryReader`, `Poe2Live`）和 Win32 底层发键（`SendInputNative`），实机核验项按 `MANUAL_TEST_REQUIRED.md` 单独闭环。
4. **JSONL 搭配 RLE 地形快照回放**。录制器按行追加帧快照，并将重复出现的地形网格按 `AreaHash` 去重与游程编码（RLE），实现低体积落盘与确定性离线复盘。
5. **抢占式策略分层与统一输入仲裁**。`StrategyRunner`、`WorldModel` 与 `InputArbiter` 复用同一 `IScriptRuntime` 与 `IClock`，同一套战斗、导航与剧情配置无需修改即可在实机和 `OfflineSimulatorRuntime` 中运行。

## 3. 脚本运行时深度解析

### 3.1 `ScriptSession` 状态机与会话隔离

每次调用 `ScriptEngine.RunCode` 或 `ScriptEngine.RunFile` 都会分配单调递增的 `SessionId` 并创建独立的 `ScriptSession`（`src/POE2Radar.Overlay/Scripting/ScriptSession.cs`），消除快速重启或暂停态求值带来的跨运行竞态。

```mermaid
flowchart LR
    Idle["Idle (初始空闲)"]
    Starting["Starting (创建线程与上下文)"]
    Running["Running (Jint 执行中)"]
    Paused["Paused (命中行断点或单步暂停)"]
    Stopping["Stopping (收到 Stop 请求)"]
    Completed["Completed (脚本正常结束)"]
    Cancelled["Cancelled (用户中止或取消令牌触发)"]
    Faulted["Faulted (语法错误或运行时异常)"]

    Idle --> Starting
    Starting --> Running
    Running --> Paused
    Paused --> Running
    Running --> Stopping
    Paused --> Stopping
    Starting --> Stopping
    Running --> Completed
    Running --> Faulted
    Starting --> Faulted
    Stopping --> Cancelled
    Running --> Cancelled
    Paused --> Cancelled
```

关键隔离机制包括：

- **独立同步对象**。每个 `ScriptSession` 独占 `CancellationTokenSource Cts`、`ManualResetEventSlim DebugWake`、`DryRunInputGuard? DryRunGuard` 与挂起求值槽位 `_pendingEval`。
- **防死锁中止序列**。`ScriptEngine.Stop()` 先将活跃会话置为 `Stopping`，调用 `session.CancelAndWakePendingEval()` 取消令牌并唤醒阻塞的暂停求值请求，再执行 `workerToJoin.Join(1500)`。即使在断点暂停且有并发 REPL 求值时中止脚本，也不会死锁。
- **循环断点复位**。`OnDebugHook` 记录 `(LastPausedLine, LastPausedColumn)` 并在 `Continue()` 时将二者重置为 `-1`，循环体内的行断点在每一轮迭代都能再次命中。
- **暂停态栈帧求值**。处于 `Paused` 状态时，`ScriptEngine.Evaluate` 通过 `session.TryEnqueueEval(expression)` 将表达式投递到暂停中的 Jint 工作线程执行 `engine.Debugger.Evaluate`，可访问当前局部变量与闭包。新求值覆盖旧请求时，旧请求立即收到 `"Superseded by a newer evaluation request"` 错误。
- **会话历史留存**。会话结束时通过 `RecordFinishedSessionLocked` 生成 `ScriptSessionSummary` 并写入最多保留 20 条记录的 `_recentSessions` 队列，同时保留最近一次 Dry-Run 的操作记录供 `/api/scripts/sessions` 查询。

### 3.2 `ScriptHostApi` 七模块拆分

`ScriptHostApi`（`src/POE2Radar.Overlay/Scripting/ScriptHostApi.cs`）为外观类，具体实现位于 `src/POE2Radar.Overlay/Scripting/Api/` 下的 7 个文件：

| 文件 | 包含类型 | 职责 |
|---|---|---|
| `ScriptHostContext.cs` | `ScriptHostContext` | 持有 `IScriptRuntime`、`EffectiveInput`、`DryRunInputGuard`、`IClock`、`CancellationToken`、`Engine`，提供前台门控 `EnsureForegroundOrDryRun`、通配符匹配、DTO 转换与参数解析 |
| `ScriptDtos.cs` | `ScriptEntity`, `ScriptUiOption`, `ScriptQuest`, `ScriptLandmark`, `ScriptScreenPoint`, `ScriptGridPoint` | 暴露给 JS 沙箱的不可变记录类型 |
| `GameAndPlayerApi.cs` | `GameApi`, `PlayerApi`, `ScriptMetaApi` | 区域状态、进图与切图等待、角色坐标与三围、步骤显示与 `_state.json` 持久化 |
| `WorldQueryApi.cs` | `WorldApi` | 实体多条件过滤（含 `hasQuestMarker`, `poi`, `iconComplete`）、`findQuestNpcs`、`findBosses`、地标检索与基于 `CameraProjection` 的 3D 或网格到屏幕投影 |
| `NavigationApi.cs` | `NavApi` | A* 寻路、基于 `AStarPathfinder.SimplifyLos(..., maxSegmentGrid: 24)` 的视线路径抽稀、路径缓存（同区域、目标偏移不超过 6 格、缓存年龄小于 1500ms、玩家偏航不超过 15 格）、基于 `FrontierExplorer.FindBestFrontier` 的未探索点检索（带步长 12 兜底）、卡位翻滚、安全点击框裁剪与目标交互 |
| `CombatApi.cs` | `CombatApi` | 瞄准攻击、按 Boss > Unique > Rare > 距离优先级清怪、低血翻滚走位、开关 `AutoRulesEnabled` |
| `InputAndUiApi.cs` | `InputApi`, `UiApi`, `QuestApi` | 键鼠底层封装、NPC 对话框高 DPI 画布到窗口像素缩放与选项点击、任务列表查询 |

### 3.3 `DryRunInputGuard` 结构级隔离

`DryRunInputGuard`（`src/POE2Radar.Overlay/Scripting/DryRunInputGuard.cs`）实现 `IScriptInput`。在 `ScriptHostContext` 构造函数中：

- 当 `dryRun == true` 时，`EffectiveInput` 绑定为 `DryRunInputGuard` 实例。
- 当 `dryRun == false` 时，`EffectiveInput` 绑定为 `runtime.Input`（实机下为 `RadarApp` 的共享 `InputArbiter`）。

所有 `InputApi`、`NavApi`、`CombatApi` 与 `UiApi` 仅通过 `_ctx.EffectiveInput` 发送动作。在 Dry-Run 模式下，代码路径无法触达 `NativeScriptInput`。每个拦截动作生成一条 `DryRunAction(TimestampUtc, Kind, Detail)`，写入上限 500 条的环形队列，同时递增 `ActionCount` 并输出 `[DRY-RUN]` 日志。

### 3.4 `IClock` 确定性时间抽象

`src/POE2Radar.Core/Time/IClock.cs` 定义统一时间接口：

- `IClock` 暴露 `DateTime UtcNow` 与 `void Sleep(int ms, CancellationToken ct = default)`。
- `SystemClock.Instance` 用于实机运行，在令牌可取消时通过 `ct.WaitHandle.WaitOne(ms)` 实现可中断休眠。
- `VirtualClock` 用于离线仿真与回放，维护单调递增的虚拟 UTC 时间、`TotalSleepMs`、`SleepCalls` 与 `Action<int>? OnSleep` 回调。脚本休眠、策略周期步进、`WorldModel` 黑名单过期与 `InputArbiter` 限流窗口均消费 `IClock`，使长时间流程在毫秒级内确定性跑完。

### 3.5 线程安全与并发保障

Overlay 同时运行渲染线程（144Hz）、世界刷新循环（30Hz）、脚本工作线程、策略工作线程与 HTTP 并发处理任务。下表列出共享状态组件的并发保护机制：

| 组件 | 文件 | 并发保护机制 |
|---|---|---|
| `WatchedEntities` | `src/POE2Radar.Overlay/Web/WatchedEntities.cs` | `lock (_lock)` 保护 `_entries` 读写与磁盘保存，`All` 返回防御性字典副本 |
| `PathingTargets` | `src/POE2Radar.Overlay/Web/PathingTargets.cs` | `lock (_lock)` 保护 `_entries` 与 `_currentIndex`，`All` 返回数组副本，`FindNearestPattern` 先锁内拷贝启用列表再锁外遍历实体 |
| `RadarSettings` | `src/POE2Radar.Overlay/RadarSettings.cs` | `SyncRoot` 配合 `WithLock`、`ToJsonSnapshot`、`ResetToDefaults`、`Save` 保证批量修改与 JSON 序列化一致 |
| `ExplorationTracker` | `src/POE2Radar.Core/Pathfinding/ExplorationTracker.cs` | `lock (_lock)` 保护 `_visited`，支持 `Update(x, y, AreaIdentity)` 值语义区域切换与 `SnapshotVisited()` 快照 |
| `CustomLandmarkData` | `src/POE2Radar.Core/Game/CustomLandmarkData.cs` | `Lazy<T>` 保证内嵌 JSON 资源只加载一次，预构建按前缀长度降序排列的 `_prefixEntries` 只读数组 |
| `WorldModel` | `src/POE2Radar.Core/Domain/WorldModel.cs` | `lock (_lock)` 保护实体轨迹 `_tracks`、TTL 黑名单 `_blacklist` 与上限 200 条的事件队列 `_events` |
| `InputArbiter` | `src/POE2Radar.Overlay/Input/InputArbiter.cs` | `SemaphoreSlim(1, 1)` 串行化底层输入分发，`Interlocked` 与 `Volatile` 追踪生存级抢占与统计计数 |
| `NavigatorService` | `src/POE2Radar.Overlay/Modules/NavigatorService.cs` | `lock (_lock)` 保护缓存路径、卡死计时、卡死等级与 `_blockedCells`，计算 A* 时在锁外执行 |
| `DecisionTraceLog` | `src/POE2Radar.Overlay/Runtime/DecisionTrace.cs` | `lock (_lock)` 保护上限 300 条的环形队列，返回数组切片快照 |
| `SessionRecorderPlugin` | `src/POE2Radar.Overlay/Runtime/Plugins.cs` | `lock (_lock)` 保护 `SnapshotRecorder` 生命周期与帧写入，`volatile _enabled` 控制启停 |
| `BuildProfileRegistry` | `src/POE2Radar.Core/BuildEngine/BuildProfileRegistry.cs` | `lock (_sync)` 保护 `_profiles` 字典读取、排序列表快照与运行时热注册 |
| `PassiveTreeRepository` | `src/POE2Radar.Core/PassiveTree/PassiveTreeRepository.cs` | `ConcurrentDictionary` 配合 `Lazy<PassiveTreeData>`（`ExecutionAndPublication`）保护多版本内嵌与外部 `config/passive-tree/*` 解析缓存 |
| `RunProfileStore` | `src/POE2Radar.Core/Modes/RunProfileStore.cs` | `lock (_sync)` 保护内存方案表、损坏文件清单与激活/删除标记，配合 `WriteFileAtomic`（临时文件刷盘 + 原子替换）落盘 |
| `ModeSessionManager` | `src/POE2Radar.Core/Modes/OfflineModeRunner.cs` | `lock (_sync)` 保护单活跃会话生命周期、取消令牌切换（新运行或切换激活方案自动中止旧会话）及上限 20 条的运行历史链表 |
| `ApiServer` | `src/POE2Radar.Overlay/Web/ApiServer.cs` | `Loop()` 接收 `HttpListenerContext` 后通过 `Task.Run(() => HandleSafe(ctx))` 并发分发，长耗时调试、构筑推演或仿真请求不阻塞 `/state` 与 `/health` |

## 4. 领域模型、寻路升级与策略运行时

### 4.1 `WorldModel` 帧事件与实体追踪

`WorldModel`（`src/POE2Radar.Core/Domain/WorldModel.cs`）将逐帧原始快照（`WorldFrameInput`）转换为可查询的领域状态与增量事件流：

- **七类增量事件（`WorldEventKind`）**。每次调用 `Update(WorldFrameInput)` 时对比上一帧状态，生成 `ZoneChanged`、`EntitySpawned`（Boss、Unique、NPC 或传送门首次出现）、`EntityDied`、`BossWokeUp`（Boss 或 Unique 从不可选中转为可选中且存活）、`DialogOpened`、`DialogClosed` 与 `QuestCompleted`，并写入上限 `MaxEvents = 200` 的事件环形队列。
- **实体轨迹与速度（`EntityTrack`）**。按实体 ID 记录 `FirstSeenUtc`、`LastSeenUtc`、坐标与速度向量 `(Grid - prev.Grid) / dtSec`，切图时自动清空轨迹、黑名单与对话状态。
- **TTL 实体黑名单（`BlacklistEntry`）**。通过 `Blacklist(entityId, ttl, reason)` 与 `IsBlacklisted(entityId)` 基于 `IClock` 自动淘汰不可达目标，防止卡死循环。
- **战术空间查询**。提供 `FindHostileMonsters`、`FindBosses`（支持 `includeDormant`）、`FindQuestNpcs`、`ComputeMonsterCentroid` 与 `ComputeKiteDirection`。风筝向量按威胁权重（Boss 或 Unique 3.0，Rare 2.0，Magic 1.3，普通 1.0）与距离权重叠加反方向合力，合力抵消时回退至最近敌人的垂直切向。

### 4.2 寻路升级：`AStarPathfinder` 与 `FrontierExplorer`

核心寻路库（`src/POE2Radar.Core/Pathfinding/`）新增三项离线能力：

- **池化内存与危险代价 A***。`AStarPathfinder.FindPath` 使用 `ArrayPool<T>.Shared` 租借 `gScore`、`cameFrom` 与 `closed` 缓冲区减少大地图 GC 分配，并新增接收 `byte[]? dangerCost` 与 `float dangerWeight = 2.0f`（默认 `maxNodes = 300_000`）的重载，每步实际代价为 `cost + dangerCost[ni] * dangerWeight`，支持绕开地面危险区或密集怪群。
- **视线检测与字符串拉直（`HasLineOfSight` / `SimplifyLos`）**。`HasLineOfSight` 使用带对角防穿角保护的网格 Bresenham 遍历判定两点间直线是否完全可通行；`SimplifyLos`（默认 `maxSegmentGrid = 28`）沿路径贪心拉直为最少拐点集合，减少长走廊中的多余点击。
- **BFS 探索前沿聚类（`FrontierExplorer`）**。`FindBestFrontier` 在步长为 2 的粗粒度网格上执行 4 方向 BFS（默认 `minDist = 18`, `maxDist = 260`, `maxVisited = 60_000`），校验中点与目标格均可通过，支持 `isBlocked` 屏蔽卡死格；随后用二维前缀和统计半径 4 粗格（8 网格）内的未探索集群密度，按 `(cluster + 4f) / (dist + 12f)` 选出最优 `FrontierTarget(X, Y, Distance, ClusterSize)`。

### 4.3 `InputArbiter` 优先级仲裁与速率限制

`InputArbiter`（`src/POE2Radar.Overlay/Input/InputArbiter.cs`）实现 `IScriptInput` 与 `IDisposable`，统一协调多路并发输入：

- **七级输入优先级（`InputPriority`）**。按从低到高排序为 `Low (0)`、`Explore (10)`、`Navigation (20)`、`Objective (30)`、`Combat (40)`、`Dialog (50)`、`Survival (100)`。
- **生存级抢占与隔离**。`priority >= InputPriority.Survival` 的动作绕过速率限制并在进入前后维护 `_survivalPending` 与 `_activeSurvivalCount`。只要有生存动作等待或执行，低优先级动作立即返回 `false` 并累计 `RejectedByPriority`。调用无参 `ReleaseAll()` 等价于 `ReleaseAll(includeSurvival: false)`，防止脚本中止清键时打断自动药剂。
- **滑动窗口限流**。非生存动作受 1 秒滑动窗口限制（默认 `maxActionsPerSecond = 60`，计时走 `IClock`），超限请求返回 `false` 并累计 `RejectedByRateLimit`。
- **作用域封装与观测**。`CreateScopedInput(InputPriority)` 返回固定优先级的 `IScriptInput` 适配器，`GetStats()` 返回 `InputArbiterStats` 供 `/api/strategy/status` 观测。
- **实机装配**。`RadarApp` 创建单一 `InputArbiter(NativeScriptInput.Instance)` 实例，将 `AutoRuleEngine` 规则按键以 `InputPriority.Survival` 异步提交，并将同一实例注入 `RadarScriptRuntime.Input` 与 `StrategyRunner`。

### 4.4 模块化策略组件：`NavigatorService`、`ICombatRoutine` 与 `IBotMode`

位于 `src/POE2Radar.Overlay/Modules/` 下的三个业务模块分别负责移动、战斗与目标编排：

1. **`NavigatorService`**（`NavigatorService.cs`）。
   - `StepToward` 复用与 `NavApi` 一致的路径缓存策略（同 `AreaHash`、目标偏移不超过 6 格、缓存年龄小于 1500ms、玩家偏航不超过 15 格），结合 `AStarPathfinder.FindPath`（`maxNodes = 300_000`）与 `SimplifyLos`，按 18 格前瞻点投影到安全屏幕框（X 限幅 `[14%, 86%]`，Y 限幅 `[14%, 78%]`）后发键。
   - `ExploreFrontier` 调用 `FrontierExplorer.FindBestFrontier` 避开已标记卡死格，并以 `InputPriority.Explore` 驱动探索移动。
   - **四级卡死恢复**。当玩家在 `stuckThresholdMs`（默认 `2000ms`）内移动距离小于 `2.0` 格时逐级升级：Tier 1 尝试垂直或后向侧移（14 / 10 / 6 格）；Tier 2 将当前格与前方 2 格加入 `_blockedCells` 并强制重算 A*；Tier 3 朝目标方向触发翻滚（`Space`, `0x20`）；Tier 4 清除缓存，若存在 `targetEntityId` 则在 `WorldModel` 中拉黑 30 秒（reason 为 `"nav_stuck"`），返回 `NavStepStatus.Unreachable`。
2. **`ICombatRoutine` 与 `DefaultArpgCombatRoutine`**（`CombatRoutine.cs`）。
   - `CombatConfig` 配置技能轮换列表（默认 `["Q", "RMB"]`）、索敌半径（`48` 格）、理想射程区间（`10..36` 格）、低血风筝阈值（`35%`）与按键保持时长（`80ms`）。
   - `ShouldEngage` 在索敌半径内有敌对存活怪物，或在 `EngageRadius + 20` 格内有休眠存活 Boss 时返回 `true`。
   - `EvaluateTick` 先判断低血风筝（血量低于 `KiteHpPct` 且 25 格内有怪时沿 `WorldModel.ComputeKiteDirection(25f)` 方向翻滚），再按 `Boss > Unique > Rare > 距离` 选择主目标，超出射程或不在屏内时调用 `NavigatorService.StepToward` 靠近，在射程内轮换技能释放；对休眠 Boss 则靠近至 22 格内等待唤醒。
3. **`IBotMode` 与 `CampaignProfileMode`**（`BotModesAndProfiles.cs`）。
   - 声明式模型包含 `CampaignProfile`、`ZoneProfile` 与 `ProfileGoal`。`ProfileGoal.Type` 支持 `talkNpc`、`killBoss`、`landmark`、`interact`、`portal` 五种目标类型，支持可选 `DialogOption`、`RequiresQuest` 与 `Once` 去重。
   - `CampaignProfile.CreateDefaultClearfell()` 内置 Act 1 营地（`G1_town`：`talk_una` -> `exit_clearfell`）与野外（`G1_2`：`kill_clearfell_boss` -> `visit_mud_burrow` -> `enter_next_zone`）配置。
   - 一次性目标完成状态写入 `ScriptStorage`（键格式 `profile:{areaHash}:{goalId}`）。`ExpectsDialog` 告知 `StrategyRunner` 当前区域是否有未完成的 `talkNpc` 目标。未配置区域或目标不可见时自动回退至传送门交互或 `NavigatorService.ExploreFrontier`。

### 4.5 `StrategyRunner`、`IPlugin` 与 `DecisionTrace`

`StrategyRunner`（`src/POE2Radar.Overlay/Runtime/StrategyRunner.cs`）将领域模型、插件、战斗例程与模式组合成固定周期抢占式决策器，支持单步执行（`StepOnce`）、确定性批量步进（`RunTicks`）与后台循环（`Start` / `Stop`）。

```mermaid
flowchart TD
    Snap["读取 ScriptGameSnapshot + WorldModel.Update"]
    Zone{"检测到 ZoneChanged?"}
    ZoneReset["Navigator.ClearCache + 通知 Mode 与全部 IPlugin"]
    Passive["运行被动观察插件 (Band == Idle, 如 SessionRecorderPlugin)"]
    InGame{"snap.InGame?"}
    IdleOut["记录 Idle Trace"]
    B1["Band 1: Survival 插件 (AutoFlaskPlugin)"]
    B2["Band 2: HazardDodge 插件"]
    B3["Band 3: Interrupt 插件 / Escape 关闭非预期 NPC 对话框"]
    B4["Band 4: Combat 插件 / ICombatRoutine.ShouldEngage"]
    B5["Band 5: Objective 插件 / IBotMode.EvaluateTick"]
    B6["Band 6: Navigation 插件兜底 / Idle"]
    Trace["写入 DecisionTraceLog (上限 300 条) + IClock.Sleep"]

    Snap --> Zone
    Zone -->|Yes| ZoneReset
    Zone -->|No| Passive
    ZoneReset --> Passive
    Passive --> InGame
    InGame -->|No| IdleOut
    InGame -->|Yes| B1
    B1 -->|未处理| B2
    B2 -->|未处理| B3
    B3 -->|未处理| B4
    B4 -->|未处理| B5
    B5 -->|未处理| B6
    B1 -->|已处理| Trace
    B2 -->|已处理| Trace
    B3 -->|已处理| Trace
    B4 -->|已处理| Trace
    B5 -->|已处理| Trace
    B6 --> Trace
    IdleOut --> Trace
```

内置两类 `IPlugin` 实现（`src/POE2Radar.Overlay/Runtime/Plugins.cs`）：

- **`AutoFlaskPlugin`**（`Band = DecisionBand.Survival`）。桥接 `AutoRuleEngine`，基于当前快照与 `WorldModel` 构造 `AutoRuleContext`，命中规则后以 `InputPriority.Survival` 触发按键并调用 `MarkFired`。
- **`SessionRecorderPlugin`**（`Band = DecisionBand.Idle`）。作为被动观察者挂载 `SnapshotRecorder`，提供 `StartRecording(path, sessionName?)`、`StopRecording()` 与 `RecordedFrames`，在不中断决策链的前提下按虚拟耗时录制每一帧快照。

每轮决策生成 `DecisionTrace(Tick, TimestampUtc, AreaCode, Band, Actor, Action, Outcome, DurationMs)` 写入 `DecisionTraceLog`（上限 300 条）。`ApiServer` 暴露 `/api/strategy/status`、`/api/strategy/traces`、`/api/strategy/start`、`/api/strategy/stop`、`/api/sim/run`、`/api/build/*` 与 `/api/tree/*` 端点，`mcp-server/index.js` 将上述调试、策略观测、离线仿真、构筑规划与被动天赋树仿真能力封装为 39 个标准 MCP 工具。

## 5. 离线物理模拟器与快照回放

### 5.1 `OfflineSimulatorRuntime`

`OfflineSimulatorRuntime`（`src/POE2Radar.Overlay/Simulation/OfflineSimulatorRuntime.cs`）实现 `IScriptRuntime`，使用 `VirtualClock` 驱动固定步长物理仿真（`FixedTickMs = 50ms`），无需启动 PoE2 客户端即可端到端验证 JS 脚本或 `StrategyRunner` 策略。

#### 四个内置场景（`SimScenarios`）

| 场景工厂方法 | 起始区域 | 验证重点 |
|---|---|---|
| `SimScenarios.ClearfellCampaign()` | `G1_town` -> `G1_2` | 完整剧情闭环：城镇与 Una 对话推进任务、交互传送门切图、野外清怪、接近并唤醒休眠 Boss `BeiraOfTheRottenPack`、击杀完成任务 `a1q1_clearfell` |
| `SimScenarios.MultiPhaseBoss()` | `G1_boss_arena` | 休眠 Boss 唤醒机制：`TheDevourer` 初始 `IsTargetable = false`，玩家进入 `WakeupDistance = 35` 格并停留 `WakeupDelayMs = 400ms` 后变为可攻击目标 |
| `SimScenarios.NarrowCorridorMaze()` | `G1_maze` | U 型迷宫障碍寻路：120x100 网格中央存在实心墙（`x in [40..79], y >= 30`），验证 A* 绕行顶部走廊并开启终点宝箱 |
| `SimScenarios.HighDpiTownDialog()` | `G1_town` | 高 DPI 对话框与相位 NPC 过滤：`1706x897@(0,23)` 窗口映射 `2560x1600` UI 画布；同时存在隐藏相位 NPC `UnaVisitedAct2`（`IsTargetable = false`）与活跃 `Una`，验证选项精确点击命中 |

#### 物理与投影机制

- **2D 可通行碰撞与沿墙滑动**。左键点击空地时，将屏幕坐标反投影为目标网格坐标，按 `MoveSpeedCellsPerSec = 100` 与 `holdMs`（裁剪在 `30..1000ms`）计算移动距离，并以 `MovementStepSize = 0.5` 格步进。撞到不可通行格时累加 `WallCollisions`；若沿对角线擦墙（单轴方向分量 `>= 0.15` 且单轴落点可通行），允许切向滑行，正面撞墙则停止。
- **可逆等距相机矩阵**。`BuildCameraMatrix(playerGridX, playerGridY)` 按 `MapProjection.CameraCos` 与 `CameraSin`（38.7 度等距视角）及视野半宽（横向 110 格、纵向 90 格）构造 4x4 正交投影矩阵。`CameraProjection.ScreenToGridApprox` 先用 2x2 线性方程组求解析逆（行列式阈值 `1e-12`），退化时回退至有限差分 Jacobian 数值求逆，实测正反投影往返误差约 0.077 格。
- **高 DPI 对话框命中测试**。当 `_openDialog != null` 时，左键点击进入 `TrySelectDialogOptionLocked`，按 `WindowWidth / UiCanvasWidth` 与 `WindowHeight / UiCanvasHeight` 将选项矩形转换到屏幕像素空间，命中后更新任务状态、清除 NPC 任务标记并按配置关闭对话框。
- **战斗与怪物 AI**。右键点击或攻击技能键（`Q/W/E/R/T/1-5`）对 `AttackRange = 65` 格内最靠近准星的可攻击敌方怪物造成 `120` 伤害；`Space` 触发 8 格翻滚；物理步进中怪物在 `30` 格内追击、`12` 格内每 500ms 造成近战伤害（血量下限保护为最大血量 20%），脱战自动回血。
- **量化指标与 HTTP 仿真入口**。`GetMetrics()` 返回 `SimMetrics`（含 `Ticks`、`VirtualElapsedMs`、`Clicks`、`KeyTaps`、`Attacks`、`Kills`、`WallCollisions`、`DialogsOpened`、`DialogOptionsSelected`、`QuestsCompleted`、`ZonesVisited`、`FinalAreaCode`、`FinalPlayerX`、`FinalPlayerY`）。`POST /api/sim/run` 支持以 `script` 模式（传入 `code` 或 `scriptName`）或 `strategy` 模式（默认运行 `StrategyRunner` + `CampaignProfile.CreateDefaultClearfell()`）一键执行上述 4 个场景并返回量化结果。

### 5.2 `SnapshotRecorder` 与 `SessionReplayRuntime`

`src/POE2Radar.Overlay/Simulation/SnapshotReplay.cs` 提供实机或模拟会话的录制与离线回放。

#### JSONL 与 RLE 地形格式

文件为 UTF-8 无 BOM 的 JSON Lines（camelCase，忽略 `null` 字段）：

1. **文件头（第 1 行）**。`{"type":"header","version":1,"session":"...","recordedAtUtc":"..."}`。
2. **帧记录（后续每行）**。`{"type":"frame","seq":0,"t":0,"inGame":true,"areaCode":"G1_town","areaHash":4097,"playerGrid":[30,30],...}`，包含 `vitals`、`entities`、`landmarks`、`cameraMatrix`、`window`、`npcDialog`、`quests`、`exploredCount`。
3. **地形去重与 RLE 压缩**。`SnapshotRecorder` 维护 `_recordedTerrainHashes`。同一 `AreaHash` 仅在首次录制时写入 `terrainWidth`、`terrainHeight` 与 `terrainRle`。`TerrainRle.Encode` 将扁平 0/1 字节数组编码为 `0:240,1:116,0:4,...` 形式（实测压缩比约 32.7x）。`SessionReplayRuntime.LoadFromLines` 解码后按 `AreaHash` 缓存地形对象，后续帧自动复用。

#### 回放执行流程

`SessionReplayRuntime` 实现 `IScriptRuntime`，内部固定使用 `VirtualClock` 和 `DryRunInputGuard`。脚本或策略执行 `sleep(ms)` 时，`VirtualClock.OnSleep` 自动累加虚拟耗时并快进到时间戳 `t <= _virtualElapsedMs` 的最新帧；测试代码也可手动调用 `AdvanceFrame()` 逐帧步进。结束后调用 `GetSummary()` 获取 `ReplaySummary(TotalFrames, FramesPlayed, AreasSeen, AttemptedActions)`，用于离线回归断言脚本或策略在真实录像下的决策行为。

## 6. 离线数据驱动构筑引擎（`BuildEngine`）

`src/POE2Radar.Core/BuildEngine/` 提供完全独立于 PoE2 进程内存与输入链路的离线构筑规划引擎，用于角色阶段判定、属性/DPS/EHP 核算、宝石与装备硬需求检查、天赋树连通性与洗点推演，以及目标加权的装备替换对比。完整设计与 JSON Schema 参考见 [BUILD_ENGINE.md](BUILD_ENGINE.md)。

| 组件 | 文件 | 职责 |
|---|---|---|
| 领域模型 | `BuildModels.cs` | `BuildProfile`、`StatScalingRules`、`GemSpec`、`BuildStage`、`PassiveTreeGraph`、`CharacterState`、`EquipmentItem`、`BuildAdjustmentPlan` 与字符串枚举 |
| 流派注册表 | `BuildProfileRegistry.cs` | 加载内嵌 JSON（`deadeye_leveling.json`, `witch_infernalist_sample.json`）与外部 `config/builds/*.json`，执行图可达性与引用完整性校验，支持热注册与落盘 |
| 阶段解析与属性核算 | `StageResolver.cs`, `StatCalculator.cs` | 按等级/章节/区域前缀解析阶段；基于 `StatScalingRules` 与 `ConditionalScalingBonuses` 数据驱动计算三围、四抗、精魂、DPS 与 EHP（零职业硬编码） |
| 需求检查与天赋图引擎 | `RequirementChecker.cs`, `PassiveTreeEngine.cs` | 校验装备/宝石等级、属性、武器类型、插槽、标签与精魂上限；执行 BFS 最短路径、互斥分支校验、安全可洗叶节点识别与金币/断链事务模拟 |
| 换装对比与方案编排 | `EquipmentEvaluator.cs`, `BuildDiffPlanner.cs` (`BuildAdvisor`) | 按 `Clear` / `Boss` / `Survival` 权重对比候选装备给出 `SwapVerdict`；整合 `GearCheckpoints`、`PendingVerification` 与跨版本增量 `BuildDiff` |
| 序列化与演示工厂 | `BuildSerialization.cs`, `SimulatedCharacterFactory.cs` | 读写 `CharacterState` / `BuildAdjustmentPlan` JSON（兼容旧版 `配点助手.html` 的 `deadeye-plan.json`）；为任意流派生成离线演示角色 |

## 7. 离线官方被动天赋树模拟器（`PassiveTree` 与 `/passive-tree`）

`src/POE2Radar.Core/PassiveTree/` 与 `src/POE2Radar.Overlay/Web/PassiveTreeHtml.cs` 提供基于 GGG 官方 PoE2 `1.0.0` 导出数据（5,593 节点、2,046 分组、6,585 连线，SHA-256 `765bcfa6f95d7361d8f0dbd820a38b32fe0a02ecf616bfbac75eba4b8e0f5966`）的 100% 离线被动天赋树仿真引擎与 WebGL 交互式模拟器，完整文档见 [PASSIVE_TREE_SIMULATOR.md](PASSIVE_TREE_SIMULATOR.md)。

| 组件 | 文件 | 职责 |
|---|---|---|
| 模型与轨道常数 | `PassiveTreeModels.cs` | 13 类 `TreeNodeKind`、验证通过的 PoE2 1.0.0 轨道半径 `[0,82,164,334,488,657,839,250,1076,1320]` 与槽位 `[1,12,24,24,72,72,72,24,72,144]`、`PassiveTreeData` 索引与中英双语检索 |
| 双语清理与本地化 | `PassiveTreeLocalization.cs` | 清除 GGG 词缀标记，翻译职业、升华、节点类型、精选大点/基石与常见词缀句式 |
| 官方树解析器 | `OfficialTreeParser.cs` | 解析原始或 `.gz` 官方 `data.json`、校验坐标误差（实测 `< 0.1px`，`0.095px`）、构建无向图与曲线弧段几何（`connections[].orbitX/orbitY` 与同组同轨道 PoB2 弧线） |
| 多版本仓库 | `PassiveTreeRepository.cs` | 线程安全 `Lazy<PassiveTreeData>` 缓存；加载内嵌 `1.0.0` 并自动发现 `config/passive-tree/<ver>/` 外部补丁覆盖（零重新编译升级） |
| 构筑状态与分享码 | `PassiveTreeBuildState.cs` | `TreeAllocationLayer`（`Main`/`WeaponSet1`/`WeaponSet2`）、`TreeBuildSnapshot`、`PassiveTreeSerializer`（JSON 与 `POE2TREE1:` GZip+Base64Url 分享码）及全部报告 DTO |
| 诚实属性聚合器 | `PassiveTreeStatAggregator.cs` | 分层汇总 Main / Set I / Set II 52 个确定性线性桶与三围；显式输出 `UnimplementedMechanics` 并拒绝生成伪造 DPS |
| 路径与分配引擎 | `PassiveTreeSimulator.cs` | 多源 BFS 最短路径、武器套规则与无缝提升、防断链/级联撤回、构筑对比、多目标候选规划与官方 1.0.0 锐眼闪电箭开荒预设（53 常规 + 6 升华点） |
| WebGL 交互界面 | `PassiveTreeHtml.cs`（Overlay） | `/passive-tree` 单页模拟器，使用本地内嵌 PixiJS v8.6.6（`/assets/pixi.min.js`，MIT）、原创程序化 GPU 纹理缓存与空间网格视口裁剪（`CELL = 1600`），支持 `--tree-server` 独立离线启动 |

## 8. 离线模式、赛季玩法与运行方案引擎（`POE2Radar.Core/Modes` 与 `/modes`）

`src/POE2Radar.Core/Modes/` 与 `src/POE2Radar.Overlay/Web/ModesHtml.cs` 提供完全独立于 PoE2 进程内存与 Win32 输入链路的离线运行方案管理、确定性单候选仲裁仿真与对比回放系统，完整规范见 [MODES_AND_RUN_PROFILES.md](MODES_AND_RUN_PROFILES.md)。

| 组件 | 文件 | 职责 |
|---|---|---|
| 模型与隔离守卫 | `ModeModels.cs` | `RunProfile`（`schemaVersion=1`）、`RunMechanicConfig`、`ModeDefinition`、`MechanicDefinition`、`SettingSchema`、`OfflineScenario`、`ModeRunResult`、`ModeRunComparison` 与 `StrictOfflineGuard`（断言 `RealBackendAccessCount == 0`） |
| 模式与玩法注册表 | `ModeAndMechanicRegistries.cs` | 注册 4 种模式（`campaign` 含 `act1_clearfell`/`act1_act2_route` 显式区域覆盖与未知区阻断、`endgame`、`ascendancy`、`boss`）与 8 种玩法（5 种映射 `Poe2Live.LeagueMechanic` + `essence`/`strongbox`/`vaal` 显式标注 `IsSimulatedLocalRule=true`）及 Schema 校验 |
| 持久化方案仓库 | `RunProfileStore.cs` | 管理 `config/run-profiles/`（`<safeId>.json`、`active_selection.json`、`deleted_presets.json`）、播种 4 个内置锐眼预设（绑定 `deadeye_leveling`）、严格安全 ID 正则与前向版本拒绝、原子落盘及损坏文件原样保留 |
| 玩法处理器与注册表 | `MechanicHandlers.cs` | `IOfflineMechanicHandler`、`OfflineMechanicHandlerBase`、8 个行为受配置驱动的玩法状态机与 `MechanicHandlerRegistry` |
| 离线执行与会话管理 | `OfflineModeRunner.cs` | `VirtualClock` 驱动、按 `EventId` 去重、单候选确定性仲裁（`Priority DESC` + `Id ASC` 平局破除）、切图清理但保留剧情目标、`NormalizedDigest`（SHA-256）、`CompareRuns` 与 `ModeSessionManager` |
| 离线场景目录 | `OfflineScenarioCatalog.cs` | 10 个确定性离线验证场景，覆盖全部 4 种模式与 8 种玩法的通关、过滤、失败与切图分支 |
| Web 界面与离线入口 | `ModesHtml.cs`, `ApiServer.cs`, `Program.cs` | `/modes` 中英双语工作台、13 个 `/api/modes/*` 端点、`--modes-server <port> [--data-dir <dir>]` 回环独立服务与 `--selftest-offline` 纯离线自测套件 |

## 9. 分阶段演进路线图

### 已完成阶段

1. **核心抽象与线程安全基础**。在 `POE2Radar.Core` 落地 `IClock`（`SystemClock` / `VirtualClock`）、`AreaIdentity` 与 `CameraProjection`（含解析与数值逆投影）；为 `ExplorationTracker`、`CustomLandmarkData`、`WatchedEntities`、`PathingTargets`、`RadarSettings` 补齐线程安全与快照接口。
2. **脚本运行时与 API 重构**。引入 `ScriptSession` 八状态机与 20 条会话历史；将 `ScriptHostApi` 拆分为 `Scripting/Api/` 下 7 个模块并增加路径缓存；通过 `DryRunInputGuard` 实现结构级输入隔离；修复循环断点与暂停态求值停止死锁；将 `ApiServer` 升级为 `Task.Run` 异步并发分发。
3. **离线仿真与快照回放**。完成 `OfflineSimulatorRuntime`（4 场景、2D 碰撞与沿墙滑动、可逆相机、高 DPI 对话命中、Boss 休眠唤醒）与 `SnapshotRecorder` / `SessionReplayRuntime`（JSONL + RLE）。
4. **领域模型、寻路升级与统一输入仲裁**。新增 `WorldModel`（7 类事件、实体速度轨迹、TTL 黑名单与风筝向量）；升级 `AStarPathfinder` 支持 `ArrayPool` 缓冲、危险权重 `dangerCost`、`HasLineOfSight` 与 `SimplifyLos`；新增 `FrontierExplorer` 聚类前沿探索并接入 `NavApi`；落地 `InputArbiter`（7 级优先级、生存级抢占与 60/s 限流）并在 `RadarApp` 中统一接管 `AutoRuleEngine`、`ScriptEngine` 与 `StrategyRunner`。
5. **策略运行时、插件与 AI 闭环工具**。实现 `NavigatorService`（4 级卡死恢复）、`ICombatRoutine` / `DefaultArpgCombatRoutine`、`IBotMode` / `CampaignProfileMode`、`IPlugin`（`AutoFlaskPlugin`, `SessionRecorderPlugin`）与 `StrategyRunner` / `DecisionTraceLog`；在 `ApiServer` 开放 `/api/strategy/*` 与 `/api/sim/run`；将 `mcp-server/index.js` 扩展至 27 个工具，并将 `--selftest` 扩展至 30 项离线自动化测试。
6. **离线数据驱动构筑引擎（`BuildEngine`）**。在 `POE2Radar.Core` 落地零职业硬编码的 JSON 流派构筑引擎（内置 `deadeye_leveling` 与 `witch_infernalist_sample`，支持 `config/builds/*.json` 与旧版 `deadeye-plan.json` 导入）；在 `ApiServer` 开放 8 个纯本地 `/api/build/*` 端点，在 Web Dashboard 新增“构筑引擎 / Build Engine”标签页，并将 `mcp-server/index.js` 扩展至 33 个工具（新增 6 个 `build_*` 工具）与对应离线自测。
7. **独立离线官方被动天赋树模拟器（`PassiveTree` & `/passive-tree`）**。在 `POE2Radar.Core` 落地基于 GGG 官方 PoE2 `1.0.0` 导出数据（5,593 节点、`< 0.1px` 轨道校验、直/弧连线、三层武器套规则、诚实属性核算与 `POE2TREE1:` 分享码）的离线天赋树引擎，支持 `config/passive-tree/<ver>/` 零编译版本升级；在 `Overlay` 新增 PixiJS v8 WebGL `/passive-tree` 模拟器、本地 `/assets/pixi.min.js`、`--tree-server` 独立离线服务与 11 个 `/api/tree/*` 端点，并将 `mcp-server/index.js` 扩展至 39 个工具（新增 6 个 `tree_*` 工具）。
8. **离线模式、赛季玩法与运行方案系统（`POE2Radar.Core/Modes` & `/modes`）**。在 `POE2Radar.Core/Modes` 落地 4 种运行模式、8 种赛季玩法处理器、原子落盘与防损坏的 `RunProfileStore`（4 个内置锐眼预设）、10 个确定性离线场景与 `StrictOfflineGuard`；在 `Overlay` 新增 `/modes` 双语工作台、13 个 `/api/modes/*` 端点、`--modes-server <port> [--data-dir <dir>]` 回环独立服务与 `--selftest-offline` 纯离线自测入口。

### 下一阶段计划

1. **实机偏移与交互核验**。按 `MANUAL_TEST_REQUIRED.md` 在实机环境中核验城镇相位 NPC 可见标志（`Render.DisableRendering +0x82`）、`NpcComponent.MarkerEnabled (+0x20)`、`ServerData` 任务状态偏移及高 DPI 实机对话框点击精度。
2. **最小权限进程句柄拆分**。将 `ProcessHandle.AttachToProcess` 拆分为默认只读句柄，仅在用户开启内存补丁时按需申请写权限。
3. **更多策略模式与控制台前端扩展**。基于现有 `IBotMode` 与 `IPlugin` 扩展 `MapFarmMode` 与 `TownResupplyMode`，并在 Web Dashboard 中增加策略决策追踪面板与一键离线仿真界面。
