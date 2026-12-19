# POE2Radar 系统架构文档

本文档记录 POE2Radar 的模块边界、脚本运行时机制、离线仿真与回放管线，以及下一阶段的架构演进方向。所有类型名、文件路径与状态定义均对应当前仓库源码。

## 1. 系统概览与三项目边界规则

仓库包含三个 .NET 10（Windows x64）项目与一个独立 Node.js MCP 服务。每个项目有严格的依赖方向与职责边界。

| 项目 | 路径 | 职责范围 | 禁止依赖 |
|---|---|---|---|
| `POE2Radar.Core` | `src/POE2Radar.Core/` | 外部进程内存读取、PoE2 偏移表（`Poe2Offsets.cs`）、AOB 特征码扫描、实时游戏状态读取（`Poe2Live`）、A* 寻路、坐标投影（`MapProjection`, `CameraProjection`）、探索追踪（`ExplorationTracker`）、时间抽象（`IClock`）、域标识（`AreaIdentity`）、内存补丁管理（`CheatManager`） | 禁止引用 Direct2D、WinForms、`HttpListener`、Jint 或键鼠输入模块 |
| `POE2Radar.Overlay` | `src/POE2Radar.Overlay/` | 主循环（`RadarApp`：144Hz 渲染 / 30Hz 世界刷新）、Direct2D 透明覆盖层、自动化规则引擎（`AutoRuleEngine`）、Jint 脚本引擎（`ScriptEngine`）、离线物理模拟器与回放（`Simulation/*`）、本地并发 HTTP 服务与 Web 控制台（`ApiServer`, `DashboardHtml`） | 禁止内嵌逆向扫描探针 CLI 逻辑 |
| `POE2Radar.Research` | `src/POE2Radar.Research/` | 开发期偏移探测、内存转储与版本校验 CLI（`--verify`, `--probe-npc`, `--probe-ui`, `--probe-quests` 等） | 不参与 `Overlay.exe` 发布打包 |
| `poe2radar-mcp` | `mcp-server/index.js` | Node.js stdio MCP 服务，将 `http://localhost:7777` 封装为 19 个 AI 工具 | 不直接读写游戏进程内存 |

### 外部只读与安全约束

- 进程访问仅通过 Win32 外部进程 API 执行。项目不进行 DLL 注入、函数 Hook 或网络封包拦截。
- 键鼠模拟仅在游戏窗口处于前台、角色在局内、满足冷却且用户主动开启时生效，并受 `F6`（脚本启停）与 `F8`（自动规则总开关）即时控制。
- 模拟模式（Dry-Run）与离线回放通过 `DryRunInputGuard` 在对象装配期替换 `IScriptInput`，从结构上阻断真实操作系统输入。

## 2. 当前重构架构与长期目标架构

### 2.1 当前重构架构

重构后的系统将实时游戏采集、离线物理仿真与快照回放统一抽象在 `IScriptRuntime` 接口之后。`ScriptEngine` 仅消费不可变的 `ScriptGameSnapshot` 与 `IClock`，不感知底层数据来源是真实 PoE2 进程还是离线模拟器。

```mermaid
flowchart LR
    PoE2["PathOfExile.exe (游戏进程)"]
    Core["POE2Radar.Core (Poe2Live / AStarPathfinder / CameraProjection / IClock)"]
    RadarApp["RadarApp (144Hz 渲染 / 30Hz 刷新)"]
    Sim["OfflineSimulatorRuntime (4 场景 2D 物理 + VirtualClock)"]
    Replay["SessionReplayRuntime (JSONL + RLE 快照回放)"]
    Runtime["IScriptRuntime (ScriptGameSnapshot / IScriptInput / IClock)"]
    Engine["ScriptEngine + ScriptSession (Jint 4 状态机)"]
    HostApi["ScriptHostApi (Scripting/Api 7 模块)"]
    Guard["DryRunInputGuard (记录 DryRunAction)"]
    NativeInput["NativeScriptInput (SendInputNative)"]
    OverlayUI["OverlayRenderer (Direct2D 覆盖层)"]
    Api["ApiServer (并发异步 HTTP :7777)"]
    Web["Web Dashboard (浏览器控制台)"]
    MCP["mcp-server (19 个 stdio 工具)"]

    PoE2 --> Core
    Core --> RadarApp
    RadarApp --> OverlayUI
    RadarApp --> Api
    RadarApp --> Runtime
    Sim --> Runtime
    Replay --> Runtime
    Runtime --> Engine
    Engine --> HostApi
    HostApi --> Guard
    HostApi --> NativeInput
    Api --> Web
    Api --> MCP
```

### 2.2 长期目标架构

长期演进参考 Honorbuddy 的分层模式，并按 PoE2 ARPG 的高频移动、技能轮换与随机地形特征进行裁剪。

```mermaid
flowchart TD
    Ingest["数据接入层 (Live Poe2Live / OfflineSimulator / SessionReplay)"]
    WorldModel["WorldModel (不可变帧快照 + 实体/地形/UI/任务聚合)"]
    Profile["Semantic Profile (声明式剧情目标与刷图策略 JSON)"]
    Runner["StrategyRunner (固定周期决策驱动器)"]
    BotMode["IBotMode (CampaignMode / MapFarmMode / TownResupplyMode)"]
    Combat["ICombatRoutine (职业技能轮换与风筝走位)"]
    Plugins["IPlugin 扩展 (卡死恢复 / 拾取过滤 / 收益统计)"]
    Nav["NavigatorService (A* 路径缓存 + 动态避障 + 过图恢复)"]
    Arbiter["InputArbiter (统一输入仲裁器: 优先级与互斥锁)"]
    InputOut["输入执行后端 (SendInputNative / DryRunInputGuard / SimInput)"]
    AiLoop["AI MCP 闭环 (修改脚本或 Profile -> 离线仿真回归 -> Dry-Run -> 实机)"]

    Ingest --> WorldModel
    WorldModel --> Runner
    Profile --> Runner
    Runner --> BotMode
    Runner --> Combat
    Runner --> Plugins
    BotMode --> Nav
    Nav --> Arbiter
    Combat --> Arbiter
    Plugins --> Arbiter
    Arbiter --> InputOut
    AiLoop --> Profile
    AiLoop --> Ingest
```

### 2.3 核心架构决策

以下四项权衡决定了当前实现形态：

1. **C# 运行时核心 + JavaScript 策略脚本**：底层内存解析、A* 寻路、坐标投影和线程同步留在强类型 C# 中，剧情和刷图流程用 Jint 4 执行 JS 脚本，兼顾执行性能、热更新与 AI 生成效率。
2. **2D 确定性物理模拟器**：以网格可通行数组与等距相机逆投影构建毫秒级 2D 仿真环境，不追求 3D 渲染保真度，确保回归测试在秒级内稳定复现。
3. **只读采集边界锁定**：重构阶段不修改底层内存读取（`ProcessHandle`, `MemoryReader`, `Poe2Live`）和 Win32 输入实现（`SendInputNative`），待实机验证项单独闭环。
4. **JSONL + RLE 地形快照回放**：按行追加录制帧快照，并将重复出现的地形网格按 `AreaHash` 去重与游程编码（RLE），实现低体积落盘与确定性离线复盘。

## 3. 脚本运行时深度解析

### 3.1 `ScriptSession` 状态机与会话隔离

旧版 `ScriptEngine` 将运行态字段平铺在引擎实例上，快速重启或暂停态求值容易发生跨运行竞态。重构后，每次调用 `RunCode` 或 `RunFile` 都会分配一个自增 `SessionId` 并创建独立的 `ScriptSession`（`src/POE2Radar.Overlay/Scripting/ScriptSession.cs`）。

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

关键隔离机制：

- **独立同步原语**：每个 `ScriptSession` 独占 `CancellationTokenSource Cts`、`ManualResetEventSlim DebugWake`、`DryRunInputGuard? DryRunGuard` 与挂起求值槽位 `_pendingEval`。
- **防死锁中止序列**：`ScriptEngine.Stop()` 先将活跃会话置为 `Stopping`，调用 `session.CancelAndWakePendingEval()` 取消令牌并唤醒阻塞的暂停求值请求，再执行 `workerToJoin.Join(1500)`。这样即使在断点暂停且有并发 REPL 求值时停止脚本，也不会死锁。
- **循环断点修复**：`OnDebugHook` 记录 `(LastPausedLine, LastPausedColumn)` 而非仅记录行号，并在 `Continue()` 时将二者重置为 `-1`。循环体内的行断点在每一轮迭代都能准确再次命中。
- **暂停态栈帧求值**：当状态为 `Paused` 时，`ScriptEngine.Evaluate` 通过 `session.TryEnqueueEval(expression)` 将表达式投递到暂停中的 Jint 工作线程，由该线程执行 `engine.Debugger.Evaluate` 并通过 `TaskCompletionSource` 返回结果，可访问当前局部变量与闭包；若新求值覆盖旧请求，旧请求会立即收到 `"Superseded by a newer evaluation request"` 错误而不悬挂。
- **会话历史留存**：会话结束时通过 `RecordFinishedSessionLocked` 生成 `ScriptSessionSummary` 并写入最多保留 20 条记录的 `_recentSessions` 队列，同时保留最近一次 Dry-Run 的操作记录供 `/api/scripts/sessions` 查询。

### 3.2 `ScriptHostApi` 七模块拆分

`ScriptHostApi`（`src/POE2Radar.Overlay/Scripting/ScriptHostApi.cs`）现为轻量外观类，实际实现拆分为 `src/POE2Radar.Overlay/Scripting/Api/` 下的 7 个文件：

| 文件 | 包含类型 | 职责 |
|---|---|---|
| `ScriptHostContext.cs` | `ScriptHostContext` | 持有 `IScriptRuntime`、`EffectiveInput`、`DryRunInputGuard`、`IClock`、`CancellationToken`、`Engine`，提供前台门控 `EnsureForegroundOrDryRun`、通配符匹配、DTO 转换与参数解析 |
| `ScriptDtos.cs` | `ScriptEntity`, `ScriptUiOption`, `ScriptQuest`, `ScriptLandmark`, `ScriptScreenPoint`, `ScriptGridPoint` | 暴露给 JS 沙箱的不可变记录类型 |
| `GameAndPlayerApi.cs` | `GameApi`, `PlayerApi`, `ScriptMetaApi` | 区域状态、进图与切图等待、角色坐标与三围、步骤显示与 `_state.json` 持久化 |
| `WorldQueryApi.cs` | `WorldApi` | 实体多条件过滤（含 `hasQuestMarker`, `poi`, `iconComplete`）、`findQuestNpcs`、`findBosses`、地标检索与基于 `CameraProjection` 的 3D/网格到屏幕投影 |
| `NavigationApi.cs` | `NavApi` | A* 寻路、路径缓存（同区域、目标偏移不超过 6 格、缓存年龄小于 1500ms、玩家偏航不超过 15 格）、卡位翻滚、安全点击框裁剪（防止误点底部技能栏）、探索与目标交互 |
| `CombatApi.cs` | `CombatApi` | 瞄准攻击、按 Boss > Unique > Rare > 距离 优先级清怪、低血翻滚走位、开关 `AutoRulesEnabled` |
| `InputAndUiApi.cs` | `InputApi`, `UiApi`, `QuestApi` | 键鼠底层封装、NPC 对话框高 DPI 画布到窗口像素缩放与选项点击、任务列表查询 |

### 3.3 `DryRunInputGuard` 结构级隔离

`DryRunInputGuard`（`src/POE2Radar.Overlay/Scripting/DryRunInputGuard.cs`）实现 `IScriptInput`。在 `ScriptHostContext` 构造函数中：

- 当 `dryRun == true` 时，`EffectiveInput` 绑定为 `DryRunInputGuard` 实例。
- 当 `dryRun == false` 时，`EffectiveInput` 绑定为 `runtime.Input`。

所有 `InputApi`、`NavApi`、`CombatApi` 与 `UiApi` 仅通过 `_ctx.EffectiveInput` 发送动作。在 Dry-Run 模式下，代码路径根本无法触达 `NativeScriptInput`。每个拦截动作生成一条 `DryRunAction(TimestampUtc, Kind, Detail)`，写入上限 500 条的环形队列，同时递增 `ActionCount` 并输出 `[DRY-RUN]` 日志。

### 3.4 `IClock` 确定性时间抽象

`src/POE2Radar.Core/Time/IClock.cs` 定义统一时间接口：

- `IClock` 暴露 `DateTime UtcNow` 与 `void Sleep(int ms, CancellationToken ct = default)`。
- `SystemClock.Instance` 用于实机运行，当取消令牌可取消时使用 `ct.WaitHandle.WaitOne(ms)` 实现立即响应取消的休眠。
- `VirtualClock` 用于离线仿真与回放，维护单调递增的虚拟 UTC 时间、`TotalSleepMs`、`SleepCalls` 与 `Action<int>? OnSleep` 回调。脚本内调用 `sleep(ms)`、`waitUntil`、`game.waitForZoneChange` 或 `nav.moveTo` 超时判断均消费 `IScriptRuntime.Clock`，使耗时数十秒的脚本流程在毫秒级内确定性跑完。

### 3.5 线程安全与并发保障

Overlay 同时运行渲染线程（144Hz）、世界刷新逻辑（30Hz）、脚本工作线程与 HTTP 请求处理线程。以下共享组件已加锁或快照化：

| 组件 | 文件 | 并发保护机制 |
|---|---|---|
| `WatchedEntities` | `src/POE2Radar.Overlay/Web/WatchedEntities.cs` | `lock (_lock)` 保护 `_entries` 读写与磁盘保存；`All` 返回防御性字典副本 |
| `PathingTargets` | `src/POE2Radar.Overlay/Web/PathingTargets.cs` | `lock (_lock)` 保护 `_entries` 与 `_currentIndex`；`All` 返回数组副本；`FindNearestPattern` 先锁内拷贝启用列表再锁外遍历实体 |
| `RadarSettings` | `src/POE2Radar.Overlay/RadarSettings.cs` | `SyncRoot` 配合 `WithLock`、`ToJsonSnapshot`、`ResetToDefaults`、`Save` 保证批量修改与 JSON 序列化一致 |
| `ExplorationTracker` | `src/POE2Radar.Core/Pathfinding/ExplorationTracker.cs` | `lock (_lock)` 保护 `_visited`；新增 `Update(x, y, AreaIdentity)` 值语义区域切换与 `SnapshotVisited()` 快照 |
| `CustomLandmarkData` | `src/POE2Radar.Core/Game/CustomLandmarkData.cs` | `Lazy<T>` 保证内嵌 JSON 资源只加载一次；预构建按前缀长度降序排列的 `_prefixEntries` 只读数组 |
| `ApiServer` | `src/POE2Radar.Overlay/Web/ApiServer.cs` | `Loop()` 接收 `HttpListenerContext` 后立即通过 `Task.Run(() => HandleSafe(ctx))` 异步并发分发，长耗时脚本调试请求不再阻塞 `/state` 或 `/health` |

## 4. 离线物理模拟器与快照回放

### 4.1 `OfflineSimulatorRuntime`

`OfflineSimulatorRuntime`（`src/POE2Radar.Overlay/Simulation/OfflineSimulatorRuntime.cs`）实现 `IScriptRuntime`，使用 `VirtualClock` 驱动固定步长物理仿真（`FixedTickMs = 50ms`），无需启动 PoE2 客户端即可端到端验证导航、战斗、对话和过图脚本。

#### 四个内置场景（`SimScenarios`）

| 场景工厂方法 | 起始区域 | 验证重点 |
|---|---|---|
| `SimScenarios.ClearfellCampaign()` | `G1_town` -> `G1_2` | 完整剧情闭环：城镇与 Una 对话推进任务、交互传送门切图、野外清怪、接近并唤醒休眠 Boss `BeiraOfTheRottenPack`、击杀完成任务 `a1q1_clearfell` |
| `SimScenarios.MultiPhaseBoss()` | `G1_boss_arena` | 休眠 Boss 唤醒机制：`TheDevourer` 初始 `IsTargetable = false`，玩家进入 `WakeupDistance = 35` 格并停留 `WakeupDelayMs = 400ms` 后变为可攻击目标 |
| `SimScenarios.NarrowCorridorMaze()` | `G1_maze` | U 型迷宫障碍寻路：120x100 网格中央存在实心墙（`x in [40..79], y >= 30`），验证 A* 绕行顶部走廊并开启终点宝箱 |
| `SimScenarios.HighDpiTownDialog()` | `G1_town` | 高 DPI 对话框与相位 NPC 过滤：`1706x897@(0,23)` 窗口映射 `2560x1600` UI 画布；同时存在隐藏相位 NPC `UnaVisitedAct2`（`IsTargetable = false`）与活跃 `Una`，验证选项精确点击命中 |

#### 物理与投影机制

- **2D 可通行碰撞与沿墙滑动**：左键点击空地时，将屏幕坐标反投影为目标网格坐标，按 `MoveSpeedCellsPerSec = 100` 与 `holdMs`（裁剪在 `30..1000ms`）计算移动距离，并以 `MovementStepSize = 0.5` 格步进。撞到不可通行格时累加 `WallCollisions`；若沿对角线擦墙（单轴方向分量 `>= 0.15` 且单轴落点可通行），允许切向滑行，正面撞墙则停止。
- **可逆等距相机矩阵**：`BuildCameraMatrix(playerGridX, playerGridY)` 按 `MapProjection.CameraCos` / `CameraSin`（38.7 度等距视角）与视野半宽（横向 110 格、纵向 90 格）构造 4x4 正交投影矩阵。`CameraProjection.ScreenToGridApprox` 先通过 2x2 线性方程组求解析逆（行列式阈值 `1e-12`），退化时回退至有限差分 Jacobian 数值求逆，实测正反投影往返误差约 0.077 格。
- **高 DPI 对话框命中测试**：当 `_openDialog != null` 时，左键点击进入 `TrySelectDialogOptionLocked`，按 `WindowWidth / UiCanvasWidth` 与 `WindowHeight / UiCanvasHeight` 将选项矩形转换到屏幕像素空间，命中后更新任务状态、清除 NPC 任务标记并按配置关闭对话框。
- **战斗与怪物 AI**：右键点击或攻击技能键（`Q/W/E/R/T/1-5`）对 `AttackRange = 65` 格内最靠近准星的可攻击敌方怪物造成 `120` 伤害；`Space` 触发 8 格翻滚；物理步进中怪物在 `30` 格内追击、`12` 格内每 500ms 造成近战伤害（血量下限保护为最大血量 20%），脱战自动回血。
- **量化指标**：调用 `GetMetrics()` 返回 `SimMetrics`，包含 `Ticks`、`VirtualElapsedMs`、`Clicks`、`KeyTaps`、`Attacks`、`Kills`、`WallCollisions`、`DialogsOpened`、`DialogOptionsSelected`、`QuestsCompleted`、`ZonesVisited`、`FinalAreaCode`、`FinalPlayerX`、`FinalPlayerY`。

### 4.2 `SnapshotRecorder` 与 `SessionReplayRuntime`

`src/POE2Radar.Overlay/Simulation/SnapshotReplay.cs` 提供实机或模拟会话的录制与离线回放。

#### JSONL + RLE 地形格式

文件为 UTF-8 无 BOM 的 JSON Lines（camelCase，忽略 `null` 字段）：

1. **文件头（第 1 行）**：`{"type":"header","version":1,"session":"...","recordedAtUtc":"..."}`。
2. **帧记录（后续每行）**：`{"type":"frame","seq":0,"t":0,"inGame":true,"areaCode":"G1_town","areaHash":4097,"playerGrid":[30,30],...}`，完整包含 `vitals`、`entities`、`landmarks`、`cameraMatrix`、`window`、`npcDialog`、`quests`、`exploredCount`。
3. **地形去重与 RLE 压缩**：`SnapshotRecorder` 维护 `_recordedTerrainHashes`。同一 `AreaHash` 仅在首次录制时写入 `terrainWidth`、`terrainHeight` 与 `terrainRle`。`TerrainRle.Encode` 将扁平 0/1 字节数组编码为 `0:240,1:116,0:4,...` 形式（实测压缩比约 32.7x）。`SessionReplayRuntime.LoadFromLines` 解码后按 `AreaHash` 缓存地形对象，后续帧自动复用。

#### 回放执行流程

`SessionReplayRuntime` 实现 `IScriptRuntime`，内部固定使用 `VirtualClock` 和 `DryRunInputGuard`。脚本执行 `sleep(ms)` 时，`VirtualClock.OnSleep` 自动累加虚拟耗时并快进到时间戳 `t <= _virtualElapsedMs` 的最新帧；测试代码也可手动调用 `AdvanceFrame()` 逐帧步进。结束后调用 `GetSummary()` 获取 `ReplaySummary(TotalFrames, FramesPlayed, AreasSeen, AttemptedActions)`，用于离线回归断言脚本在真实录像下的决策行为。

## 5. 分阶段演进路线图

### 已完成阶段

1. **核心抽象与线程安全基础**：在 `POE2Radar.Core` 落地 `IClock`（`SystemClock` / `VirtualClock`）、`AreaIdentity` 与 `CameraProjection`（含解析/数值逆投影）；为 `ExplorationTracker`、`CustomLandmarkData`、`WatchedEntities`、`PathingTargets`、`RadarSettings` 补齐线程安全与快照接口。
2. **脚本运行时与 API 重构**：引入 `ScriptSession` 八状态机与 20 条会话历史；将 `ScriptHostApi` 拆分为 `Scripting/Api/` 下 7 个模块并增加路径缓存；通过 `DryRunInputGuard` 实现结构级输入隔离；修复循环断点与暂停态求值停止死锁；将 `ApiServer` 升级为 `Task.Run` 异步并发分发并补齐 `/api/scripts/sessions`、`/api/settings/reset` 与扩展 `/state`。
3. **离线仿真、回放与自动化测试**：完成 `OfflineSimulatorRuntime`（4 场景、2D 碰撞与沿墙滑动、可逆相机、高 DPI 对话命中、Boss 休眠唤醒）与 `SnapshotRecorder` / `SessionReplayRuntime`（JSONL + RLE），并将 `--selftest` 扩展至 24 项自动化测试。

### 下一阶段计划

1. **实机偏移与交互核验**：按 `MANUAL_TEST_REQUIRED.md` 在实机环境中核验城镇相位 NPC 可见标志（`Render.DisableRendering +0x82`）、`NpcComponent.MarkerEnabled (+0x20)`、`ServerData` 任务状态偏移及高 DPI 实机对话框点击精度。
2. **输入仲裁与最小权限重构**：引入 `InputArbiter` 统一协调 `AutoRuleEngine` 与 `ScriptEngine` 对 `SendInputNative` 的并发调用；将 `ProcessHandle.AttachToProcess` 拆分为默认只读句柄与仅在启用内存补丁时申请写权限。
3. **声明式策略框架与控制台集成**：在现有 `IScriptRuntime` 之上引入 `WorldModel`、`StrategyRunner`、`IBotMode`、`ICombatRoutine` 与 `Semantic Profile`，并在 Web 控制台与 MCP Server 中开放离线场景一键仿真与录制回放入口。
