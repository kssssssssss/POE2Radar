# POE2Radar 开发文档（工具使用与接口参考）

本文档面向开发者与进阶用户，说明 POE2Radar 的构建方法、各工具（`Overlay`、`--tree-server`、`--modes-server`、`--selftest-offline`、`Research`、`mcp-server`、`publish.ps1`）的用法、本地 HTTP REST API（含 `/api/floor-graph`、`/api/memory/*`、`/api/ops/*`、`/api/combat/automation`、`/api/build/*` 离线构筑引擎、`/passive-tree` / `/api/tree/*` 离线官方被动天赋树模拟器，以及 `/modes` / `/api/modes/*` 离线模式与运行方案引擎）、39 个 MCP 工具、`POE2Radar.Core` C# 核心库接口、脚本模式、策略运行时（`StrategyRunner`）、离线仿真与快照回放。第一章正式版脚本规范与实机排障总结见 [ACT1_CAMPAIGN_LESSONS.md](ACT1_CAMPAIGN_LESSONS.md)，第一章首领招式库见 [ACT1_BOSS_MOVES.md](ACT1_BOSS_MOVES.md)，系统分层设计与内部并发机制见 [ARCHITECTURE.md](ARCHITECTURE.md)，构筑引擎设计与 JSON 流派配置规范见 [BUILD_ENGINE.md](BUILD_ENGINE.md)，离线被动天赋树模拟器完整设计见 [PASSIVE_TREE_SIMULATOR.md](PASSIVE_TREE_SIMULATOR.md)，离线模式、赛季玩法与运行方案完整规范见 [MODES_AND_RUN_PROFILES.md](MODES_AND_RUN_PROFILES.md)。

---

## 1. 项目架构与构建

### 1.1 模块划分

项目采用三层 .NET 10（Windows x64）加独立 Node.js MCP Server 结构：

| 模块 | 路径 | 职责 |
|---|---|---|
| **POE2Radar.Core** | `src/POE2Radar.Core/` | 外部进程内存读写、PoE2 偏移表、AOB 特征码扫描、实时游戏状态读取、领域模型（`WorldModel`, `AreaIdentity`）、带危险权重与视线简化的 A* 寻路（`AStarPathfinder`）、BFS 探索前沿（`FrontierExplorer`）、坐标投影（`MapProjection`, `CameraProjection`）、时间抽象（`IClock`）、作弊补丁引擎、**离线构筑引擎**（`BuildEngine/*`）、**离线官方被动天赋树引擎**（`PassiveTree/*` + GGG 1.0.0 树）、**离线模式与赛季玩法引擎**（`Modes/*`：4 模式 / 8 玩法 / `RunProfileStore` / `OfflineModeRunner`） |
| **POE2Radar.Overlay** | `src/POE2Radar.Overlay/` | 144Hz 渲染与 30Hz 世界刷新主循环、Direct2D 透明覆盖层、WinForms 设置窗、统一输入仲裁器（`InputArbiter`）、自动化规则引擎、Jint 脚本引擎（`ScriptSession` + 7 模块 Host API + `DryRunInputGuard`）、策略运行时与插件（`StrategyRunner`, `DecisionTraceLog`, `AutoFlaskPlugin`, `SessionRecorderPlugin`）、策略模块（`NavigatorService`, `DefaultArpgCombatRoutine`, `CampaignProfileMode`）、离线物理模拟器与回放（`Simulation/*`）、本地并发 HTTP API（含 `/api/build/*`、`/api/tree/*` 与 `/api/modes/*`）、Web 控制台、独立 PixiJS v8 `/passive-tree` 天赋树模拟器与 `/modes` 离线运行方案工作台（支持 `--tree-server`、`--modes-server` 与 `--selftest-offline` 离线启动） |
| **POE2Radar.Research** | `src/POE2Radar.Research/` | 开发期偏移发现、UI/NPC/任务探针与版本更新校验 CLI 工具（不参与 Overlay 打包） |
| **poe2radar-mcp** | `mcp-server/` | 基于 stdio 的 MCP Server，将 `http://localhost:7777` 的 HTTP API 暴露为 AI 可调用的 39 个工具（含 6 个 `build_*` 与 6 个 `tree_*` 离线工具） |

```mermaid
flowchart LR
    PoE2["PathOfExile.exe (游戏进程)"]
    Core["POE2Radar.Core (Poe2Live / WorldModel / AStarPathfinder / FrontierExplorer / CheatManager / BuildEngine / PassiveTree / Modes)"]
    Overlay["POE2Radar.Overlay (RadarApp / InputArbiter / ScriptEngine / StrategyRunner)"]
    Sim["Simulation (OfflineSimulatorRuntime / SessionReplayRuntime)"]
    API["ApiServer (http://localhost:7777 并发异步 / --tree-server / --modes-server)"]
    Web["Web UI (Dashboard + /passive-tree + /modes)"]
    MCP["mcp-server (Node.js stdio 39 工具)"]
    AI["AI 客户端 (Claude / Antigravity)"]
    Res["POE2Radar.Research (CLI 探针)"]

    PoE2 -->|"NtReadVirtualMemory / WriteProcessMemory"| Core
    Core --> Overlay
    Core --> Res
    Sim --> Overlay
    Overlay --> API
    API --> Web
    API --> MCP
    MCP --> AI
```

### 1.2 编译与打包

环境要求：Windows 10/11 x64、.NET 10 SDK；运行 MCP Server 需 Node.js 18+。

```powershell
# 编译整个解决方案（Core + Overlay + Research）
dotnet build POE2Radar.slnx

# 直接运行 Overlay（需管理员权限，且 PoE2 已进入地图或主城）
dotnet run --project src/POE2Radar.Overlay -- --launched

# 仅启动独立离线被动天赋树模拟器服务（无需管理员权限、无需运行 PoE2）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --tree-server 7779
# 随后浏览器打开 http://localhost:7779/passive-tree

# 仅启动独立离线模式与运行方案服务（仅回环监听，支持 --data-dir 隔离目录，无需管理员权限与 PoE2）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --modes-server 7781
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --modes-server 7781 --data-dir <isolated-dir>
# 随后浏览器打开 http://localhost:7781/modes

# 运行纯离线自动化自测（零进程枚举/内存读取/键鼠输入）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest-offline

# 打包单文件自包含 Release 版并生成 zip（输出到 publish/Overlay.exe 与 POE2Radar-<Version>-win-x64.zip）
powershell -ExecutionPolicy Bypass -File .\publish.ps1
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -Version v1.1.0
```

> **CI 自动发布**：推送 `v*` 格式的 Git Tag（如 `git tag v1.1.0 && git push origin v1.1.0`）将触发 `.github/workflows/release.yml`，自动构建单文件 exe 并发布 GitHub Release。

---

## 2. 工具使用指南

### 2.1 `POE2Radar.Overlay`（主程序）

#### 启动机制
- 默认双击或无参启动 `Overlay.exe` 时，程序在同目录创建一个随机英文名称的硬链接（如 `Tocufe.exe`），并以 `--launched` 参数拉起该进程后退出原进程；退出时自动清理历史硬链接。
- 开发调试时直接传入 `--launched` 跳过随机名称重拉起。
- 实机运行需要**管理员权限**以通过 `OpenProcess` 读取或修补游戏进程内存；进入游戏场景（非登录或选人界面）后 `Bootstrap.ResolveGameStateSlot` 才会解析成功。
- **独立离线天赋树服务模式（`--tree-server [port]`）**：传入 `--tree-server 7779` 可在不启动 PoE2、不请求管理员权限的情况下单独拉起本地 HTTP 服务，打开 `http://localhost:7779/passive-tree` 使用 100% 离线的 PixiJS v8 被动天赋树模拟器与 `/api/tree/*` 接口（零内存读取、零键鼠输入）。
- **独立离线模式与运行方案服务模式（`--modes-server <port> [--data-dir <dir>]`）**：仅绑定本机回环（保留 `--tree-server` 行为不变），在不枚举/附加 PoE2 进程且零 Win32 输入的前提下启动 `/modes` 工作台与全部 13 个 `/api/modes/*` 接口；可选 `--data-dir <dir>` 指定隔离的方案存储目录（默认 `config/run-profiles/`）。
- **纯离线自测模式（`--selftest-offline`）**：在无游戏客户端、无管理员权限环境下执行纯离线 Modes / Mechanics / RunProfile 与 HTTP 回归测试，严格断言 `RealBackendAccessCount == 0`。

#### 快捷键与鼠标交互

| 按键 / 操作 | 功能说明 |
|---|---|
| `F1` | 开关 **NoAtlasFog**（移除异界迷雾） |
| `F2` | 开关 **RevealMap**（全图高亮显示） |
| `F3` | 开关 **InfiniteZoom**（解除镜头缩放上限） |
| `F4` | 开关 **EnemyHealthBars**（强制显示敌人血条） |
| `F5` | 开关 **PlayerLightRadius**（修改玩家光照半径，数值在 F9 窗口滑动条调节） |
| `F6` | 启动 / 停止当前选中的脚本（默认 `00_act1_mission.js`） |
| `F7` | 循环切换手动寻路目标（来源 `config/pathing_targets.json` 中已启用项） |
| `Esc` | 清除手动寻路目标，恢复自动寻找最近目标 |
| `F8` | 开关自动药剂 / 自动技能总开关（与 Web 控制台同步，仅游戏窗口前台聚焦时触发） |
| `F9` | 打开 / 隐藏 WinForms 设置窗口（作弊开关与光照滑动条） |
| `F10` | 显示 / 隐藏整个雷达覆盖层 |
| `F11` | 在默认浏览器打开 Web 控制台（`http://localhost:7777`） |
| `PageUp` / `PageDown` | 放大 / 缩小雷达地图比例（`ScaleMul` ±3%） |
| `方向键` | 微调雷达地图偏移（`OffsetX` / `OffsetY` ±4px） |
| `Home` | 重置地图校准参数（`ScaleMul=1, Offset=0`） |
| `Alt + 左键点击` | 点击雷达上的**地标文字**或**实体圆点**，立即启动 A* 寻路导航至该目标 |
| `Shift + 左键点击` | **实体检查器**：按世界坐标投影反查鼠标附近实体，在控制台和覆盖层展示其完整 Metadata、类别、稀有度、血量与标签 |
| `Ctrl + C` | 安全退出程序，自动还原所有被作弊补丁修改的游戏内存字节 |

#### 配置文件（自动持久化）
全部保存于可执行文件同级 `config/` 目录，启动自动加载、修改自动落盘：

| 文件 | 作用 |
|---|---|
| `config/radar_settings.json` | 雷达外观、分类显隐、圆点与字体大小、颜色、小地图、探索迷雾、地形配色、校准参数、药剂阈值等全部设置 |
| `config/watched_entities.json` | 关注实体规则表（`pattern`, `label`, `color`, `enabled`, `size`），为空时加载内置 `default_watched.json` |
| `config/pathing_targets.json` | 自动寻路优先级目标列表（默认含 `AreaTransition`, `Waypoint`, `Checkpoint`, `QuestChest`, `QuestObject`） |
| `config/auto_rules.json` | 自动化按键规则列表（默认含 Life Flask、Mana Flask、Guard Skill） |
| `config/scripts/*.js` | JavaScript 自动过剧情/战斗脚本及持久化状态 `_state.json` |
| `config/builds/*.json` | 外部自定义构筑流派 JSON 配置（启动自动加载，同 `Id` 覆盖内置流派；亦可通过 `POST /api/build/profile?persist=true` 写入） |
| `config/passive-tree/<ver>/` | 外部官方被动天赋树版本覆盖目录（放入 `data.json` 或 `data.json.gz` 及可选 `manifest.json`，零重新编译升级未来游戏版本） |
| `config/run-profiles/` | 离线运行方案目录（`<safeId>.json`、`active_selection.json`、`deleted_presets.json`；默认自动播种 4 个内置锐眼预设，原子落盘并原样保留损坏文件；`--modes-server` 下可由 `--data-dir` 覆盖） |

---

### 2.2 `POE2Radar.Research`（偏移探测与验证 CLI）

用于游戏版本更新后定位漂移的偏移量、验证读取链路及排查结构变化。需在 PoE2 运行且进入场景时，以管理员权限执行：

```powershell
dotnet run --project src/POE2Radar.Research -- <参数>
```

#### 命令行参数一览

| 参数 | 说明 | 使用示例 |
|---|---|---|
| `--verify` | 端到端校验：验证 GameState AOB、主链、区域信息、角色信息、三围、实体列表、地形网格、地标、大小地图 UI、相机矩阵以及全部 5 个作弊 AOB | `... -- --verify` |
| `--chain` | 验证顶层指针链 `GameState -> InGameState -> AreaInstance -> LocalPlayer` | `... -- --chain` |
| `--info` | 输出 `AreaInfo` 代码与名称、`Player` 名称与等级、`Camera` 指针及 Zoom 值与头部浮点转储 | `... -- --info` |
| `--probe-npc` | 列出当前区域全部 NPC、`Targetable` 与 `MinimapIcon` 状态、`NpcComponent.MarkerEnabled (+0x20)` 以及 `NPC +0x00..+0x3F` 64 字节内存转储 | `... -- --probe-npc` |
| `--probe-ui [--text <substr>] [--all]` | 遍历 `UiRoot` 树，扫描 `StdWString` 文本、屏幕矩形坐标与父节点偏移（默认仅输出可见节点，加 `--all` 包含隐藏节点） | `... -- --probe-ui --text "Goodbye"` |
| `--probe-quests` | 扫描 `ServerData [0x0..0x3000)`，搜索 `QuestStates` 相关的 `StdMap` 与 `StdVector` 候选地址 | `... -- --probe-quests` |
| `--aob` | 扫描 `AobPatterns.GameStateRefs` 特征码并打印解析的全局槽位 | `... -- --aob` |
| `--entity <hexAddr>` | 解析指定地址的实体：ID、IsValid、Metadata、全部命名组件及坐标/血量 | `... -- --entity 0x3D23A705200` |
| `--hp <N> [--mana <N>]` | 按当前生命值（可选法力值）全局数值扫描，定位 `Life` 组件及其所属实体 | `... -- --hp 1257 --mana 2220` |
| `--find <hexAddr> [--near <hexAddr>] [--window <N>]` | 指针反查：无 `--near` 时扫描全部私有内存区；有 `--near` 时仅扫描 `[near, near+window)` 并输出相对偏移 | `... -- --find 0x3D23A705200 --near 0x3D21F737000 --window 0x2000` |
| `--dump <hexAddr> [--dump-len <N>]` | 以 16 字节/行转储指定地址内存（默认 256 字节） | `... -- --dump 0x3D21F7370A0 --dump-len 160` |
| `--find-entities [--window <N>]` | 扫描 `AreaInstance` 中所有实体红黑树 `std::map`（用于重新定位 `AwakeEntities` / `SleepingEntities`） | `... -- --find-entities --window 0x4000` |
| `--find-terrain [--window <N>]` | 扫描 `AreaInstance` 中大尺寸 `StdVector`（用于重新定位 `TerrainMetadata`、`GridWalkableData`、`BytesPerRow`） | `... -- --find-terrain --window 0x2000` |
| `--find-map` | 自动搜索 `InGameState` 下的 `UiRoot`（自引用节点），BFS 遍历 UI 树定位 `DefaultShift=(0,-20)` 的地图元素与可见标志位 | `... -- --find-map` |
| `--tiles` | 统计当前区域所有地形瓦片 `.tdt` 路径，列出匹配 Boss/Arena/Waypoint 等关键词的候选地标 | `... -- --tiles` |
| `--rarity` | 采样当前活着的怪物 `ObjectMagicProperties`（`0x00..0x180`），找出取值在 `0..3` 且随怪物变化的稀有度偏移 | `... -- --rarity` |
| `--camera` | 扫描 `InGameState` 指向的对象，寻找能将玩家世界坐标投影到屏幕中心且展开周围怪物的 4x4 矩阵 | `... -- --camera` |
| `--watch` | 后台持续监听换图事件，每次切换区域打印 `AreaInstance` 前 `0x200` 字节转储，便于对比定位 `CurrentAreaHash` 与 `CurrentAreaLevel` | `... -- --watch` |

#### 版本更新（Patch）标准适配流程
1. 执行 `dotnet run --project src/POE2Radar.Research -- --verify` 快速定位失效环节。
2. 若 `GameState` AOB 失效，检查 `AobPatterns.GameStateRefs`；再通过 `--hp` 与 `--find` 定位新的 `AreaInstance.LocalPlayer` 偏移。
3. 分别运行 `--find-entities`、`--find-terrain`、`--find-map`、`--camera`、`--info`、`--rarity`、`--probe-npc`、`--probe-ui`、`--probe-quests` 与 `--watch` 确认 `Poe2Offsets.cs` 中的偏移值。
4. 若 `--verify` 中某项作弊提示 `pattern not found`，在 `CheatDefinition.cs` 中通配漂移的结构体偏移或寄存器编码并确认全 `.text` 唯一命中。
5. 再次运行 `--verify` 确认全部通过，最后运行 `.\publish.ps1` 重新打包。

---

### 2.3 `mcp-server`（AI / MCP 集成工具）

`mcp-server/index.js` 是基于 `@modelcontextprotocol/sdk` 的 stdio MCP 服务，将运行中的 `Overlay` HTTP API（`http://localhost:7777`）包装为标准 MCP 工具，供 AI 客户端实时读写游戏数据、雷达配置与脚本引擎。

#### 安装与配置

```powershell
cd mcp-server
npm install
```

在支持 MCP 的客户端（如 Claude Code、Antigravity）配置中添加：

```json
{
  "mcpServers": {
    "poe2radar": {
      "command": "node",
      "args": ["C:/Users/hpcq4/Desktop/WED3/POE2Radar/mcp-server/index.js"]
    }
  }
}
```

> 使用前确保 `POE2Radar.Overlay` 已启动并在 `http://localhost:7777` 监听。

#### MCP 工具列表（共 39 个）

| 工具名 | 参数 | 对应 HTTP 接口 | 功能说明 |
|---|---|---|---|
| `game_state` | 无 | `GET /state` | 获取当前区域、玩家坐标、HP/Mana/ES 百分比、探索计数、对话 UI、任务列表、实体分类统计 |
| `get_entities` | `category?`, `alive?`, `search?`, `radius?`, `limit?` (默认 100) | `GET /entities` | 查询当前区域实体，支持按分类、存活状态、关键词（本地二次过滤）、距离半径筛选 |
| `get_landmarks` | 无 | `GET /landmarks` | 列出当前区域地形特征地标及距玩家距离 |
| `get_watched` | 无 | `GET /api/watched` | 获取当前关注实体规则列表 |
| `watch_entity` | `pattern` (必填), `label` (必填), `color?` (`#ff5555`), `size?` (`7`) | `POST /api/watched` | 新增关注实体规则与自定义雷达显示名称 |
| `unwatch_entity` | `pattern` (必填) | `DELETE /api/watched` | 删除指定关注实体规则 |
| `get_settings` | 无 | `GET /api/settings` | 获取全部雷达视觉与功能配置 |
| `update_settings` | `settings` (`Record<string, any>`) | `POST /api/settings` | 局部更新任意雷达配置字段并立即持久化 |
| `get_pathing` | 无 | `GET /api/pathing` | 获取自动寻路目标列表及当前选中索引 |
| `set_path_target` | `pattern` (必填), `label?` | `POST /api/pathing` | 新增寻路目标规则 |
| `get_rules` | 无 | `GET /api/rules` | 获取自动药剂与自动技能规则引擎开关与规则列表 |
| `add_rule` | `name` (必填), `key` (必填，如 `"Q"`, `"1"`), `cooldown?` (`2`), `hpBelow?`, `manaBelow?`, `enemiesNearby?` | `POST /api/rules` | 新增自动化按键规则（单字符自动转为大写 ASCII/VK 码） |
| `search_database` | `query` (必填) | `GET /api/database` | 在内置 6,692 条 GGPK 实体路径数据库中模糊检索（最多返回 50 条） |
| `list_scripts` | 无 | `GET /api/scripts` | 列出所有已保存脚本与当前脚本引擎运行状态 |
| `get_script` | `name` (必填) | `GET /api/scripts/file` | 读取指定脚本源代码 |
| `save_script` | `name` (必填), `code` (必填) | `POST /api/scripts/file` | 创建或更新 JavaScript 脚本文件 |
| `run_script` | `name?`, `code?`, `dryRun?` | `POST /api/scripts/run` | 运行已保存脚本或内联代码（`dryRun=true` 经 `DryRunInputGuard` 拦截不发键鼠） |
| `stop_script` | 无 | `POST /api/scripts/stop` | 立即中止运行中脚本并释放所有按住的键鼠 |
| `script_status` | 无 | `GET /api/scripts/status` | 获取脚本会话状态、当前步骤、耗时、错误与实时日志 |
| `validate_script` | `code` (必填) | `POST /api/scripts/validate` | 保存或运行前校验 JavaScript 语法并返回行列错误定位 |
| `eval_expression` | `expression` (必填), `allowInput?` (默认 `false`) | `POST /api/scripts/eval` | 在暂停的栈帧或实时沙箱 REPL 中求值任意 JS 表达式 |
| `set_breakpoints` | `breakpoints` (`int[]`, 必填) | `POST /api/scripts/debug/breakpoints` | 设置 1 基行号断点列表（传 `[]` 清空） |
| `debug_control` | `action` (`"pause"`, `"continue"`, `"step-over"`, `"step-into"`, `"step-out"`) | `POST /api/scripts/debug/{action}` | 控制脚本调试器暂停、继续与单步步进 |
| `script_sessions` | 无 | `GET /api/scripts/sessions` | 获取最近 20 次脚本会话摘要与最近一次 Dry-Run 操作明细 |
| `strategy_status` | 无 | `GET /api/strategy/status` | 获取 `StrategyRunner` 运行状态、当前模式与战斗例程、tick 计数与 `InputArbiterStats` |
| `strategy_traces` | `limit?` (`int`) | `GET /api/strategy/traces` | 获取最近策略决策追踪日志（默认 100 条，最多 300 条） |
| `run_offline_simulation` | `scenario` (必填), `scriptName?`, `code?`, `maxTicks?` | `POST /api/sim/run` | 在离线 2D 物理模拟器中运行脚本或策略并获取指标与追踪结果 |
| `build_list_profiles` | 无 | `GET /api/build/profiles` | 列出所有已注册构筑流派（内嵌 + `config/builds/*.json`）摘要信息（纯本地离线） |
| `build_get_profile` | `id` (必填) | `GET /api/build/profile?id=<id>` | 获取指定构筑流派的完整 JSON 配置（缩放规则、宝石、阶段与天赋树） |
| `build_evaluate` | `profileId?`, `character` (必填), `previousPlan?` | `POST /api/build/evaluate` | 对角色状态执行完整构筑评估，输出 `BuildAdjustmentPlan`（阶段、DPS/EHP、三档宝石、最短天赋路径、换装建议与增量 Diff） |
| `build_simulate_passive` | `profileId?`, `character` (必填), `request` (必填：`addNodeIds?`, `removeNodeIds?`, `attributeChoiceOverrides?`, `ignoreGoldCost?`) | `POST /api/build/passive/simulate` | 离线模拟天赋加点/洗点与属性节点改选，校验断链、点数、金币与装备/宝石需求 |
| `build_compare_equipment` | `profileId?`, `character` (必填), `candidate` (必填) | `POST /api/build/equipment/compare` | 对比候选装备与当前槽位装备，按 `Clear`/`Boss`/`Survival` 权重返回 `Upgrade`/`Sidegrade`/`Downgrade`/`BlockedByRequirements` 结论 |
| `build_import_character` | `json` 或对象载荷 (必填), `profileId?` | `POST /api/build/import` | 导入标准 `CharacterState` JSON 或旧版 `配点助手.html` 的 `deadeye-plan.json`，返回规范化 `CharacterState` |
| `tree_versions` | 无 | `GET /api/tree/versions` | 列出所有可用的内嵌及外部（`config/passive-tree/*`）官方被动天赋树版本与 SHA-256 元信息 |
| `tree_preset` | `name?`（默认 `deadeye_leveling`）, `version?`（默认 `1.0.0`） | `GET /api/tree/preset` | 获取官方 1.0.0 天赋树上的内置构筑预设快照（锐眼闪电箭：53 常规 + 6 升华点） |
| `tree_evaluate` | `build` (必填), `version?` | `POST /api/tree/evaluate` | 校验连通性与预算，返回 Main / Set I / Set II 三层确定性属性、`unimplementedMechanics` 与诚实 DPS 政策 |
| `tree_compare` | `buildA` (必填), `buildB` (必填), `version?` | `POST /api/tree/compare` | 对比两套被动天赋构筑的点数、三层节点增删、属性选择变化与三层属性差值 |
| `tree_plan_candidates` | `build` (必填), `candidateNodeIds` (`string[]`, 必填), `version?` | `POST /api/tree/plan` | 规划多个候选目标节点：输出单目标最短路径与贪心联合加点顺序及总点数开销 |
| `tree_simulate_path` | `build` (必填), `targetNodeId` (必填), `layer?` (`Main`/`WeaponSet1`/`WeaponSet2`), `allocate?`, `defaultAttribute?`, `version?` | `POST /api/tree/path` / `POST /api/tree/allocate` | 离线预览或模拟沿最短 BFS 路径分配目标节点，返回路径节点列表、点数开销与校验结果 |

---

## 3. 本地 HTTP REST API 参考

服务由 `POE2Radar.Overlay.Web.ApiServer` 提供，默认监听 `http://localhost:7777`。

### 3.1 通用约定与并发模型
- **异步并发处理**：`ApiServer.Loop()` 接收 `HttpListenerContext` 后通过 `Task.Run(() => HandleSafe(ctx))` 并发派发，不会因脚本调试求值或文件读写阻塞 `/state`、`/health` 等轮询接口。
- **编码与命名**：UTF-8 JSON，属性名采用 `camelCase`。
- **跨域**：所有响应均携带 `Access-Control-Allow-Origin: *`。
- **错误响应**：状态码 `400` / `404` / `405` / `500` / `503`，返回 `{ "error": "<原因>" }`。

### 3.2 端点总览

| 方法 | 路径 | 说明 |
|---|---|---|
| `GET` | `/` | 返回内置单页 Web Dashboard HTML |
| `GET` | `/combat` | 返回战斗引擎自动化配置与零剪贴板内存事务控制页 |
| `GET` | `/passive-tree` | 返回独立离线 PixiJS v8 被动天赋树模拟器单页 HTML（`PassiveTreeHtml`） |
| `GET` | `/modes` | 返回独立离线模式、赛季玩法与运行方案工作台单页 HTML（`ModesHtml`，含主控制台快捷链接） |
| `GET` | `/assets/pixi.min.js` | 返回本地打包的 MIT 许可 PixiJS v8.6.6 脚本（100% 离线，零 CDN 依赖） |
| `GET` | `/health` | 健康检查与在局状态 |
| `GET` | `/state` | 当前游戏快照（区域、HP/Mana/ES、探索计数、NPC 对话框、任务列表、实体统计） |
| `GET` | `/entities` | 当前区域实体列表（支持过滤与排序） |
| `GET` | `/landmarks` | 当前区域空间聚类后的地形地标列表（按距离升序） |
| `GET` | `/api/floor-graph` | 当前区域多层楼层连通分量、跨层传送边与返程落点拓扑图 |
| `GET` | `/api/memory/snapshot` | 汇总持久背包、角色属性与技能、世界地图任务图钉的只读内存快照（另提供 `/api/memory/inventory`、`/api/memory/character`、`/api/memory/worldmap`） |
| `GET` / `POST` | `/api/ops/*` | 零剪贴板内存校验 UI 事务状态（`/api/ops/state`）及换装、换技能槽、装宝石、嵌辅助与铭刻操作 |
| `GET` / `POST` | `/api/combat/automation` | 读取或热更新战斗引擎 6 组自动化开关与拾取白名单黑名单 |
| `GET` / `POST` / `PUT` / `DELETE` | `/api/watched` | 关注实体增删改查 |
| `GET` | `/api/watched/export` | 导出 `watched_entities.json` 下载文件 |
| `POST` | `/api/watched/import` | 批量导入合并关注实体 JSON 数组 |
| `GET` / `POST` | `/api/settings` | 读取 / 局部热更新 `RadarSettings` |
| `POST` | `/api/settings/reset` | 将全部 `RadarSettings` 重置为默认值、落盘并返回完整 JSON 快照（非 POST 返回 `405`） |
| `GET` / `POST` / `PUT` / `DELETE` | `/api/pathing` | 寻路目标增删改查 |
| `GET` / `POST` | `/api/pathing/cycle` | 切换到下一个已启用的寻路目标 |
| `GET` / `POST` / `PUT` / `DELETE` | `/api/rules` | 自动化规则增删改查 |
| `GET` / `POST` | `/api/rules/toggle` | 切换自动化规则引擎总开关 |
| `GET` | `/api/database` | 获取完整 GGPK 实体元数据路径数组（6,692 条） |
| `GET` | `/api/scripts` | 列出 `config/scripts/*.js` 脚本文件与当前脚本引擎状态 |
| `GET` / `POST` / `DELETE` | `/api/scripts/file` | 读取 / 创建更新 / 删除脚本文件 |
| `POST` | `/api/scripts/run` | 启动指定脚本或内联 JS 代码（支持 `dryRun`、`debugMode`、`breakpoints`、`pauseOnEntry`） |
| `POST` | `/api/scripts/stop` | 强制中止当前运行中的脚本并释放所有按键 |
| `POST` | `/api/scripts/debug/breakpoints` | 实时更新行号断点列表 `{ breakpoints: [4, 12] }` |
| `POST` | `/api/scripts/debug/pause` / `continue` / `step-over` / `step-into` / `step-out` | 交互式调试步进控制 |
| `POST` | `/api/scripts/validate` | 仅校验 JS 语法 `{ code }`，返回 `{ ok, line, column, error }` |
| `POST` | `/api/scripts/eval` | 在暂停的栈帧内或实时游戏沙箱中求值任意 JS 表达式 `{ expression, allowInput? }` |
| `GET` | `/api/scripts/status` | 获取 `ScriptStatus`（含 `sessionId`、`state`、`dryRunActionCount`、当前行、断点、变量、调用栈与最近 250 条日志） |
| `GET` | `/api/scripts/sessions` | 获取最近 20 条已完成脚本会话摘要（`sessions`）与最近一次 Dry-Run 操作明细（`dryRunActions`） |
| `POST` | `/api/scripts/logs/clear` | 清空脚本运行日志 |
| `GET` | `/api/strategy/status` | 获取 `StrategyRunner` 当前状态、`ModeName`/`CombatName`、tick 数、活跃插件数与 `InputArbiterStats`（未装配返回 `503`） |
| `GET` | `/api/strategy/traces` | 获取最近决策追踪记录，支持 `?limit=N`（裁剪 `1..300`，默认 `100`） |
| `POST` | `/api/strategy/start` | 启动后台 `StrategyRunner` 循环 `{ tickIntervalMs? }`（裁剪 `10..5000`，默认 `100`；非 POST 返回 `405`） |
| `POST` | `/api/strategy/stop` | 停止后台 `StrategyRunner` 循环并释放非生存按键（非 POST 返回 `405`） |
| `POST` | `/api/sim/run` | 在隔离临时目录运行离线 2D 仿真场景 `{ scenario?, scriptName?, code?, maxTicks? }`，支持 `script` 与 `strategy` 双模式（非 POST 返回 `405`） |
| `GET` | `/api/build/profiles` | 列出所有已加载的构筑流派摘要（纯本地离线，不读写游戏内存/不发输入） |
| `GET` | `/api/build/profile` | 按 `?id=<id>` 获取完整 `BuildProfile` JSON |
| `POST` | `/api/build/profile` | 校验并热注册自定义 `BuildProfile` JSON；支持 `?persist=true\|false` 决定是否写入 `config/builds/<id>.json` |
| `GET` | `/api/build/demo-character` | 按 `?profileId=<id>&scenario=<name>&level=<n>&goal=<Clear\|Boss\|Survival>` 生成离线演示 `CharacterState` |
| `POST` | `/api/build/import` | 导入 `CharacterState` JSON 或旧版 `配点助手.html`（`deadeye-plan.json`）并规范化为 `CharacterState` |
| `POST` | `/api/build/evaluate` | 对角色执行完整构筑评估并返回 `BuildAdjustmentPlan`（支持传入 `previousPlan` 计算增量 Diff） |
| `POST` | `/api/build/passive/simulate` | 离线推演天赋加点、洗点与属性选择覆盖，返回连通性、金币与需求冲突报告 `PassiveSimulationResult` |
| `POST` | `/api/build/equipment/compare` | 对比当前槽位装备与候选装备，返回目标加权 `EquipmentSwapComparison` 结论 |
| `GET` | `/api/tree/versions` | 列出所有内嵌及 `config/passive-tree/*` 外部官方天赋树版本（纯本地离线） |
| `GET` | `/api/tree/data` | 按 `?version=1.0.0` 返回完整解析后的官方树数据（节点、分组、直/弧连线、职业、升华、轨道常数） |
| `GET` | `/api/tree/preset` | 按 `?name=deadeye_leveling&version=1.0.0` 返回官方树内置预设构筑快照 |
| `POST` | `/api/tree/path` | 计算从当前已分配前沿到 `targetNodeId` 在指定图层（`Main`/`WeaponSet1`/`WeaponSet2`）的最短 BFS 路径预览 |
| `POST` | `/api/tree/allocate` | 沿最短路径分配 `targetNodeId` 并校验点数与武器套规则，返回 `TreeMutationResult` |
| `POST` | `/api/tree/deallocate` | 撤回指定 `nodeId`（`cascade=false` 保护断链并返回孤立节点；`cascade=true` 级联撤回下游分支） |
| `POST` | `/api/tree/evaluate` | 校验连通性并输出 Main / Set I / Set II 三层确定性属性、`unimplementedMechanics` 与诚实 DPS 声明 |
| `POST` | `/api/tree/compare` | 对比两套 `TreeBuildSnapshot` 的点数、三层节点增删、属性选择与属性差值 |
| `POST` | `/api/tree/plan` | 多目标候选节点规划（单目标最短路径 + 贪心联合分配顺序与总开销） |
| `POST` | `/api/tree/import` | 解析 `POE2TREE1:...` 分享码或原始 `TreeBuildSnapshot` JSON 并返回规范化快照 |
| `POST` | `/api/tree/export` | 将 `TreeBuildSnapshot` 序列化为格式化 JSON 与紧凑 `POE2TREE1:...` 分享码 |
| `GET` | `/api/modes/catalog` | 获取只读离线目录：`modes`（4 种）、`mechanics`（8 种）、`campaignProfiles`（2 条显式路线）、`buildProfiles` 与 `scenarios`（10 个离线场景） |
| `GET` | `/api/modes/profiles` | 列出所有已加载运行方案、当前激活方案 ID（`activeProfileId`）及保留未改写的磁盘损坏文件列表（`corruptedFiles`） |
| `POST` | `/api/modes/profile` | 校验并原子创建/更新 `RunProfile`（支持 `?create=true` 强制防重 ID 检查）；校验失败返回 `400` 与双语 `FieldValidationError[]` |
| `DELETE` | `/api/modes/profile` | 按 `?id=<safeId>` 删除指定运行方案（删除内置预设时记录至 `deleted_presets.json` 防复活） |
| `POST` | `/api/modes/profile/duplicate` | 深度克隆指定方案 `{ id, newName? }`，生成唯一 `_copy_N` ID（`isPreset=false`）并原子落盘 |
| `POST` | `/api/modes/profile/rename` | 按 `{ id, name }` 修改方案展示名称（保持安全 ID 与文件名不变） |
| `GET` | `/api/modes/profile/export` | 按 `?id=<safeId>` 导出格式化 `RunProfile` JSON |
| `POST` | `/api/modes/profile/import` | 校验 `schemaVersion` 与全部字段后导入原始 `RunProfile` JSON；ID 冲突时自动另存为 `_copy_N` 副本（返回 `savedAsCopy`, `originalId`） |
| `POST` | `/api/modes/active` | 按 `{ id }` 切换并持久化当前激活方案至 `active_selection.json`，若存在其他方案的运行中会话则自动停止 |
| `GET` | `/api/modes/session` | 获取当前 `ModeSessionManager` 会话状态（`session`）与最近运行历史（`history`，最多 20 条） |
| `POST` | `/api/modes/run` | 按 `{ profileId, scenarioId, seed?, stepDelayMs? }` 执行确定性离线模拟（`RealBackendAccessCount == 0`），返回 `ModeRunResult` 与 `session` |
| `POST` | `/api/modes/stop` | 取消当前运行中的离线模拟会话并返回最新 `RunSessionInfo` |
| `POST` | `/api/modes/compare` | 对比两次离线运行 `{ runA, runB, labelA?, labelB? }`，返回玩法执行顺序、首个分歧 Tick 与双语差异明细 `ModeRunComparison` |

### 3.3 核心接口详情

#### `GET /health`
```json
{ "ok": true, "inGame": true }
```

#### `GET /state`
返回当前帧实时状态（出于隐私保护，`charName` 不在接口中输出）：
```json
{
  "inGame": true,
  "areaCode": "G1_town",
  "areaHash": 2604652517,
  "areaLevel": 15,
  "mapVisible": false,
  "zoom": 0.55,
  "hpPct": 100.0,
  "manaPct": 100.0,
  "esPct": 0.0,
  "autoFlask": true,
  "flask": "armed",
  "player": { "x": 737.5, "y": 613.5 },
  "entityCount": 22,
  "counts": { "Npc": 9, "Other": 6, "Object": 6, "Player": 1 },
  "exploredCount": 512,
  "npcDialog": {
    "isOpen": true,
    "title": "Una",
    "options": [
      { "address": 24577, "text": "Buy or Sell items", "x": 1965.8, "y": 871.0, "width": 214.0, "height": 33.0, "visible": true, "depth": 4 }
    ],
    "canvasWidth": 2560.0,
    "canvasHeight": 1600.0
  },
  "quests": [
    { "id": "ui_quest_0", "title": "Treacherous Ground", "detail": "", "state": 1, "completed": false }
  ]
}
```

#### `GET /entities`
Query 参数：
- `category`（可选）：`Player` | `Monster` | `Npc` | `Chest` | `Transition` | `Object` | `Other`（不区分大小写）
- `alive`（可选）：`true` 时仅返回 `hpCur > 0` 的实体
- `radius`（可选，float）：仅返回距玩家网格距离 `<= radius` 的实体
- `limit`（可选，int）：最大返回条数，默认 `500`

结果按距玩家距离升序排列：
```json
[
  {
    "id": 176,
    "category": "Npc",
    "metadata": "Metadata/NPC/Four_Endgame/Oswald/OswaldEndgameZigguratTown",
    "poi": true,
    "friendly": true,
    "rarity": "NonMonster",
    "x": 742.1,
    "y": 608.4,
    "hpCur": 0,
    "hpMax": 0,
    "alive": true,
    "dist": 6,
    "watched": false
  }
]
```

#### `GET /landmarks`
按距玩家距离升序返回地形特征地标：
```json
[
  {
    "name": "Arena_01",
    "path": "Metadata/Terrain/.../Arena_01.tdt",
    "tiles": 4,
    "x": 1120.0,
    "y": 480.0,
    "dist": 405
  }
]
```

#### `GET /api/scripts/status` 与 `GET /api/scripts/sessions`
`GET /api/scripts/status` 返回 `ScriptStatus`，新增三个会话观测字段：
- `sessionId`（`long`）：自增会话编号（空闲且未运行过时为 `0`）。
- `state`（`string`）：`ScriptSessionState` 枚举名，取值为 `Idle`、`Starting`、`Running`、`Paused`、`Stopping`、`Completed`、`Cancelled`、`Faulted`。
- `dryRunActionCount`（`int`）：当前或最近会话通过 `DryRunInputGuard` 拦截记录的动作总数。

`GET /api/scripts/sessions` 返回历史记录与 Dry-Run 动作明细：
```json
{
  "sessions": [
    {
      "sessionId": 3,
      "scriptName": "04_verify_underlying_apis.js",
      "dryRun": true,
      "debugMode": false,
      "finalState": 5,
      "startedAtUtc": "2026-12-18T15:50:00Z",
      "endedAtUtc": "2026-12-18T15:50:00.21Z",
      "durationSec": 0.21,
      "lastStep": "已完成",
      "lastError": null,
      "errorLine": 0,
      "dryRunActionCount": 2
    }
  ],
  "dryRunActions": [
    { "timestampUtc": "2026-12-18T15:50:00.12Z", "kind": "MouseClick", "detail": "Left (1381, 521) holdMs=40" }
  ]
}
```

#### `/api/watched`（关注实体）
数据模型 `WatchedEntry`：
```json
{ "pattern": "Waypoint", "label": "传送点", "color": "#00ffcc", "enabled": true, "size": 7.0 }
```
- `GET /api/watched`：返回 `WatchedEntry[]`。
- `POST /api/watched`：Body 传 `WatchedEntry`，新增或覆盖 `pattern`（默认 `enabled=true`）。
- `PUT /api/watched`：Body 传 `WatchedEntry`，按 `pattern` 更新 `label` / `color` / `enabled` / `size`。
- `DELETE /api/watched?pattern=<pattern>`：按 `pattern` 删除。
- `GET /api/watched/export`：返回 `Content-Disposition: attachment; filename=watched_entities.json`。
- `POST /api/watched/import`：Body 传 `WatchedEntry[]`，合并导入并返回 `{ "ok": true, "imported": N, "total": M }`。

#### `/api/settings` 与 `/api/settings/reset`（雷达配置）
- `GET /api/settings`：返回完整 `RadarSettings` JSON 快照（线程安全 `ToJsonSnapshot()`）。
- `POST /api/settings`：Body 传任意键值的局部补丁对象（属性名不区分大小写，支持 `bool` / `int` / `float` / `string`），在 `WithLock` 锁内原子应用并写入 `config/radar_settings.json`，返回更新后的完整 `RadarSettings`。
- `POST /api/settings/reset`：调用 `ResetToDefaults()` 恢复所有默认配置、写盘并返回完整 `RadarSettings` JSON。
- 常用分组字段：
  - 语言：`language`（`"zh"` 中文 / `"en"` English，默认 `"zh"`，同步生效于 Web 控制台、覆盖层 HUD 与 F9 设置窗口）
  - 显示开关：`showMonsters`, `showRareMonsters`, `showUniqueMonsters`, `showNpcs`, `showChests`, `showTransitions`, `showPlayers`, `showLandmarks`, `showNameplates`, `showTerrain`, `showStatusBar`, `showWatchedLabels`, `persistEntities`
  - 分类标签开关：`showMonsterLabels`, `showChestLabels`, `showTransitionLabels`, `showNpcLabels`, `showLandmarkLabels`, `showPoiLabels`
  - 圆点与字体：`monsterDotSize`, `rareDotSize`, `uniqueDotSize`, `fontFamily`, `landmarkFontSize`, `statusFontSize`
  - 颜色（Hex）：`monsterColor`, `magicColor`, `rareColor`, `uniqueColor`, `npcColor`, `chestColor`, `transitionColor`, `terrainEdgeColor`
  - 小地图与迷雾：`showMinimap`, `minimapSize`, `minimapScale`, `minimapPosition`, `showExplorationFog`, `fogOpacity`
  - 寻路与校准：`showPath`, `pathColor`, `pathWidth`, `offsetX`, `offsetY`, `scaleMul`
  - 自动药剂：`hpThreshold`, `manaThreshold`, `flaskLifeKey`, `flaskManaKey`, `flaskLifeCooldownMs`, `flaskManaCooldownMs`

#### `/api/pathing` 与 `/api/pathing/cycle`
数据模型 `PathingEntry`：`{ "pattern": "AreaTransition", "label": "Area Exit", "enabled": true }`
- `GET /api/pathing`：返回 `{ "targets": PathingEntry[], "current": 0 }`。
- `POST /api/pathing`：新增目标（Body 为 `PathingEntry`）。
- `PUT /api/pathing`：按 `pattern` 更新 `label` / `enabled`。
- `DELETE /api/pathing?pattern=<pattern>`：删除目标。
- `GET /api/pathing/cycle`：切换到下一个启用的目标，返回 `{ "ok": true, "current": "...", "label": "..." }`。

#### `/api/rules` 与 `/api/rules/toggle`
数据模型 `AutoRule`：
```json
{
  "name": "Life Flask",
  "key": 49,
  "enabled": true,
  "cooldownSec": 2.5,
  "hpBelow": 50.0,
  "hpAbove": null,
  "manaBelow": null,
  "manaAbove": null,
  "enemiesNearby": null,
  "enemiesNearbyRadius": null
}
```
> `key` 为 Windows 虚拟键码（如 `'1'=0x31(49)`, `'2'=0x32(50)`, `'Q'=0x51(81)`, `'R'=0x52(82)`）。所有非 `null` 条件为 **AND** 关系，全部满足且冷却结束时触发按键。

- `GET /api/rules`：返回 `{ "enabled": true, "rules": AutoRule[] }`。
- `POST /api/rules`：Body 传 `AutoRule`，追加新规则。
- `PUT /api/rules`：Body 传 `{ "index": 0, "enabled": true, "rule": AutoRule }`，按索引更新规则或引擎开关。
- `DELETE /api/rules?index=0`：按索引删除规则。
- `GET /api/rules/toggle`：翻转规则引擎总开关，返回 `{ "enabled": true|false }`。

#### `/api/strategy/*`（策略运行时控制与追踪）
- `GET /api/strategy/status`：返回 `StrategyStatus` JSON：
```json
{
  "running": true,
  "modeName": "Act1-Clearfell",
  "combatName": "DefaultArpgCombat",
  "ticks": 42,
  "lastBand": "Combat",
  "lastAction": "evaluate_combat",
  "areaCode": "G1_2",
  "activePlugins": 1,
  "traceCount": 42,
  "inputStats": {
    "totalDispatched": 28,
    "survivalDispatched": 2,
    "rejectedByPriority": 0,
    "rejectedByRateLimit": 0,
    "lastPriority": 40
  }
}
```
- `GET /api/strategy/traces?limit=100`：返回 `{ "traces": DecisionTrace[] }`，每条记录包含 `tick`、`timestampUtc`、`areaCode`、`band`、`actor`、`action`、`outcome`、`durationMs`。`limit` 裁剪范围 `1..300`。
- `POST /api/strategy/start`：可选 Body `{ "tickIntervalMs": 100 }`（裁剪 `10..5000`），启动后台策略循环并返回 `{ "ok": true, "status": StrategyStatus }`。
- `POST /api/strategy/stop`：停止后台策略循环并返回 `{ "ok": true, "status": StrategyStatus }`。

#### `POST /api/sim/run`（离线场景一键仿真）
请求 Body：
```json
{
  "scenario": "ClearfellCampaign",
  "scriptName": "01_campaign_auto.js",
  "code": null,
  "maxTicks": 120
}
```
- `scenario` 支持 `"ClearfellCampaign"`（默认）、`"MultiPhaseBoss"`、`"NarrowCorridorMaze"`、`"HighDpiTownDialog"`（不区分大小写）。
- `maxTicks` 裁剪范围 `1..500`，默认 `120`。
- 传入 `code` 或 `scriptName` 时进入 `mode: "script"`，在临时目录实例化 `OfflineSimulatorRuntime` 与 `ScriptEngine` 执行脚本（超时 5000ms），返回 `{ "ok", "mode": "script", "scenario", "metrics", "status" }`；找不到 `scriptName` 返回 `404`。
- 均未传入时进入 `mode: "strategy"`，运行 `StrategyRunner`（`CampaignProfileMode(CampaignProfile.CreateDefaultClearfell())` 配合 `DefaultArpgCombatRoutine`）执行 `maxTicks` 步，返回 `{ "ok": true, "mode": "strategy", "scenario", "metrics", "status", "traces" }`（附带最近最多 50 条决策追踪）。

#### `/api/build/*`（离线构筑引擎，零内存/零键鼠交互）
全部 `/api/build/*` 端点使用 `camelCase` JSON 与**字符串枚举**（如 `"Clear"`, `"Boss"`, `"Survival"`, `"MainHand"`, `"Dexterity"`, `"Upgrade"`, `"BlockedByRequirements"`），严格本地离线执行，绝不读写 PoE2 游戏进程内存或发送键鼠输入。完整数据结构与新增 JSON 流派指南见 [BUILD_ENGINE.md](BUILD_ENGINE.md)。

- **`GET /api/build/profiles`**：返回所有已注册流派摘要列表（内嵌 `deadeye_leveling`、`witch_infernalist_sample` 以及 `config/builds/*.json` 中加载的流派）。
- **`GET /api/build/profile?id=<id>`**：返回完整 `BuildProfile` JSON；找不到返回 `404`。
- **`POST /api/build/profile?persist=true|false`**：Body 传 `BuildProfile` JSON，经 `BuildProfileRegistry.ValidateProfile` 校验通过后热注册到内存；`persist=true` 时同步保存至 `config/builds/<id>.json`（校验失败返回 `400`）。
- **`GET /api/build/demo-character?profileId=<id>&scenario=<name>&level=<n>&goal=<Clear|Boss|Survival>`**：生成离线演示 `CharacterState`。当 `scenario` 为 `act1_starter`、`act2_midgame`、`act5_endgame_prep` 时返回锐眼里程碑预设；未指定 `scenario` 时按任意 `profileId` + `level` + `goal` 通用生成。
- **`POST /api/build/import`**：导入角色快照（自动兼容标准 `CharacterState` JSON 与旧版 `配点助手.html` 的 `deadeye-plan.json`，可通过 `?profileId=<id>` 或 Body 包装字段指定回退流派），返回规范化 `CharacterState`。
- **`POST /api/build/evaluate`**：执行完整构筑评估，返回 `BuildAdjustmentPlan`：
  ```json
  {
    "profileId": "deadeye_leveling",
    "character": { "name": "Demo", "level": 24, "act": 2, "goal": "Boss", "...": "..." },
    "previousPlan": null
  }
  ```
- **`POST /api/build/passive/simulate`**：事务式推演天赋变动，返回 `PassiveSimulationResult`（含 `allowed`, `verified`, `errors`, `warnings`, `normalPointsDelta`, `ascendancyPointsDelta`, `goldCost`, `orphanedNodeIds`, `brokenRequirements`, `beforeStats`, `afterStats`, `simulatedCharacter`）：
  ```json
  {
    "profileId": "deadeye_leveling",
    "character": { "...": "..." },
    "request": {
      "addNodeIds": ["attr_choice_3", "accel_small_1", "acceleration"],
      "removeNodeIds": ["early_proj_leaf"],
      "attributeChoiceOverrides": { "attr_choice_3": "Intelligence" },
      "ignoreGoldCost": false
    }
  }
  ```
- **`POST /api/build/equipment/compare`**：对比候选装备与当前对应槽位装备，返回 `EquipmentSwapComparison`（含 `verdict`, `dpsDelta`, `dpsDeltaPct`, `ehpDelta`, `ehpDeltaPct`, `fireResDelta`, `coldResDelta`, `lightningResDelta`, `movementSpeedDelta`, `newlyBrokenRequirements`, `newlySatisfiedRequirements`, `reasons`）：
  ```json
  {
    "profileId": "deadeye_leveling",
    "character": { "...": "..." },
    "candidate": {
      "id": "candidate_bow",
      "name": "Upgraded Gale Bow",
      "slot": "MainHand",
      "itemType": "Bow",
      "itemLevel": 33,
      "requiredLevel": 33,
      "requiredAttributes": { "strength": 0, "dexterity": 68, "intelligence": 0 },
      "weapon": { "physMin": 50, "physMax": 96, "elemMin": 18, "elemMax": 42, "attacksPerSecond": 1.4, "critChancePct": 6.0 },
      "stats": { "flatAddedAttackDamage": 18, "attackSpeedPct": 12, "dexterity": 18 },
      "runes": []
    }
  }
  ```

#### `/passive-tree` 与 `/api/tree/*`（离线官方被动天赋树模拟器，零内存/零键鼠交互）
基于 GGG 官方 PoE2 `1.0.0` 导出数据（5,593 节点、2,046 分组、6,585 连线，SHA-256 `765bcfa6f95d7361d8f0dbd820a38b32fe0a02ecf616bfbac75eba4b8e0f5966`）提供 100% 本地离线交互式模拟与 REST 接口，同时支持 `--tree-server <port>` 独立运行。完整交互特性、坐标/弧线数学、武器套规则与诚实属性核算政策见 [PASSIVE_TREE_SIMULATOR.md](PASSIVE_TREE_SIMULATOR.md)。

- **`GET /passive-tree`** & **`GET /assets/pixi.min.js`**：返回单页 PixiJS v8 WebGL 天赋树模拟器及本地内嵌 PixiJS v8.6.6 脚本（零外网/零 GGG 美术资源再分发）。
- **`GET /api/tree/versions`** / **`GET /api/tree/data?version=1.0.0`** / **`GET /api/tree/preset?name=deadeye_leveling&version=1.0.0`**：查询已注册版本（内嵌 + `config/passive-tree/*`）、拉取完整解析树几何数据或获取锐眼闪电箭官方 1.0.0 预设（53 常规 + 6 升华点）。
- **`POST /api/tree/path`** / **`POST /api/tree/allocate`** / **`POST /api/tree/deallocate`**：在 `Main` / `WeaponSet1` / `WeaponSet2` 图层上预览最短 BFS 路径、分配目标节点（含武器套限制与无缝提升）或单点/级联撤回（`cascade: true`）。
- **`POST /api/tree/evaluate`** / **`POST /api/tree/compare`** / **`POST /api/tree/plan`**：输出三层确定性属性汇总、`unimplementedMechanics` 与诚实 DPS 政策声明（拒绝伪造 DPS），对比两套构筑差异，或规划多候选大点的贪心联合最短路线。
- **`POST /api/tree/import`** / **`POST /api/tree/export`**：双向转换 `TreeBuildSnapshot` JSON 与 `POE2TREE1:`（GZip + Base64Url）紧凑分享码。

#### `/modes` 与 `/api/modes/*`（离线模式、赛季玩法与运行方案，零内存/零键鼠交互）
基于 `POE2Radar.Core.Modes` 提供 4 种运行模式（`campaign`、`endgame`、`ascendancy`、`boss`）、8 种赛季玩法（`expedition`、`breach`、`ritual`、`delirium`、`abyss` 与本地模拟规则 `essence`、`strongbox`、`vaal`）、4 个内置锐眼预设与 10 个确定性离线场景；严格离线运行（`StrictOfflineGuard` 断言 `RealBackendAccessCount == 0`），支持 `--modes-server <port> [--data-dir <dir>]` 回环独立启动。完整 Schema、仲裁规则与已知限制见 [MODES_AND_RUN_PROFILES.md](MODES_AND_RUN_PROFILES.md)。

- **`GET /modes`**：返回中英双语运行方案管理、确定性仿真与双运行对比单页工作台（`ModesHtml`）；主控制台 `http://localhost:7777/` 亦提供入口链接。
- **`GET /api/modes/catalog`** / **`GET /api/modes/profiles`**：拉取模式/玩法/剧情路线/构筑/场景只读目录，以及当前所有方案、`activeProfileId` 与 `corruptedFiles`。
- **`POST /api/modes/profile[?create=true]`** / **`DELETE /api/modes/profile?id=<id>`**：创建、更新或删除运行方案（安全 ID 正则 `^[a-z0-9][a-z0-9_-]{1,63}$`、`schemaVersion == 1`、原子落盘）。
- **`POST /api/modes/profile/duplicate`** / **`POST /api/modes/profile/rename`**：克隆生成 `_copy_N` 副本或仅修改展示名称。
- **`GET /api/modes/profile/export?id=<id>`** / **`POST /api/modes/profile/import`**：导出或校验导入 `RunProfile` JSON（冲突 ID 自动存为副本，拒绝高版本与可执行代码片段）。
- **`POST /api/modes/active`**：切换激活方案并写入 `active_selection.json`（自动中止前序不同方案的活跃模拟会话）。
- **`GET /api/modes/session`** / **`POST /api/modes/run`** / **`POST /api/modes/stop`** / **`POST /api/modes/compare`**：查询会话与最近历史、运行离线场景（`{ profileId, scenarioId, seed? }`）、中止会话或对比两次 `ModeRunResult` 的执行顺序与首个分歧 Tick。

---

## 4. `POE2Radar.Core` C# 核心库接口

若需基于核心库进行二次开发，可引用 `src/POE2Radar.Core/POE2Radar.Core.csproj`（`net10.0-windows`, `x64`）。

### 4.1 进程附加与内存读取

#### `ProcessHandle`（`POE2Radar.Core`）
| 成员 | 签名 | 说明 |
|---|---|---|
| `AttachToPoE` | `static ProcessHandle? AttachToPoE(IReadOnlyList<string>? candidateNames = null)` | 按默认客户端进程名列表（`PathOfExile`, `PathOfExileSteam`, `PathOfExile_x64`, `PathOfExile_KG`, `PathOfExileEGS`）查找并附加 |
| `AttachToProcess` | `static ProcessHandle AttachToProcess(int processId, string? expectedProcessName = null)` | 按 PID 附加并解析主模块基址与映像大小 |
| `EnumerateReadableRegions` | `IEnumerable<(nint Address, long Size)> EnumerateReadableRegions(bool privateOnly = true, bool excludeImage = false)` | 通过 `VirtualQueryEx` 枚举可安全扫描的已提交内存区 |
| 属性 | `ProcessId`, `ProcessName`, `ModulePath`, `MainModuleBase`, `MainModuleSize` | 进程与主模块元信息（实现 `IDisposable`） |

#### `MemoryReader`（`POE2Radar.Core`）
底层通过 `NtReadVirtualMemory` 提供读取接口：
- `T ReadStruct<T>(nint address)` / `bool TryReadStruct<T>(nint address, out T value)`（`where T : unmanaged`）
- `nint ReadPointer(nint address)` / `nint ReadPointerChain(nint baseAddress, params int[] offsets)`
- `int ReadBytes(nint address, Span<byte> destination)` / `int TryReadBytes(nint address, Span<byte> destination)`
- `T[] ReadArray<T>(nint address, int count)`
- `string ReadStringUtf16(nint address, int maxChars = 256)` / `string ReadStringUtf8(nint address, int maxBytes = 256)`
- 统计属性：`ReadCount`, `BytesRead`, `FailedReads`

### 4.2 AOB 扫描与偏移表

- **`AobPatterns`**（`POE2Radar.Core.Game`）：存放 `GameStateRefs`（用于定位全局 `GameState` 指针槽位）与 `FieldPatterns`。
- **`AobScanner`**（`POE2Radar.Core.Game`）：
  - `ScanForResolvedAddresses(ProcessHandle, MemoryReader, AobPatterns.Pattern)`：扫描 `.text` 并解析 RIP 相对寻址目标地址。
  - `ReadExecutableSections` / `ReadDataSections`：读取主模块代码段与数据段字节。
  - `FindPattern(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte?> pattern)`：支持 `null` 通配符的字节模式匹配。
  - `FindGlobalPointerTo` / `FindReferencesTo` / `FindFieldAccessHits`：逆向辅助方法。
- **`Poe2`**（`src/POE2Radar.Core/Game/Poe2Offsets.cs`）：所有 PoE2 结构体偏移量的唯一定义（含 `GameState`、`InGameState`、`AreaInstance`、`Entity`、`Life`、`Render`、`PlayerComponent`、`Camera`、`MinimapIcon`、`ObjectMagicProperties`、`ChestComponent`、`Positioned`、`MonsterComponent`、`Targetable`、`NpcComponent`、`Terrain`、`MapUiElement`、`UiElement`、`UiElementTextAndRect`、`QuestStateOffsets`）。

### 4.3 实时游戏状态读取：`Poe2Live`

构造函数：`new Poe2Live(MemoryReader reader, nint gameStateSlot)`

| 方法 | 返回值 | 说明 |
|---|---|---|
| `TryResolve(out nint inGameState, out nint areaInstance, out nint localPlayer)` | `bool` | 每帧解析顶层链；切图、加载或选人界面时返回 `false` |
| `AreaCode(nint areaInstance)` | `string` | 区域内部代码（如 `G_Endgame_Town`，按区域缓存） |
| `AreaLevel(nint areaInstance)` | `int` | 当前区域怪物等级 |
| `AreaHash(nint areaInstance)` | `uint` | 当前区域实例随机哈希 |
| `PlayerName(nint localPlayer)` / `PlayerLevel(nint localPlayer)` | `string` / `int` | 本地角色名称与等级 |
| `PlayerGrid(nint localPlayer)` | `Vector2?` | 玩家当前网格坐标（`World / (250/23)`） |
| `PlayerVitals(nint localPlayer)` | `Vitals?` | 生命、法力、能量护盾当前值与未保留上限（内置 `Health` 偏移自愈扫描） |
| `Entities(nint areaInstance)` | `List<EntityDot>` | 遍历 `AwakeEntities` 红黑树，按区域缓存组件地址并支持 NPC/传送门/宝箱离屏持久化 |
| `Terrain(nint areaInstance)` | `TerrainData?` | 解包半字节压缩的可通行地形网格（`Walkable` 为 0/1 扁平数组） |
| `Landmarks(nint areaInstance)` | `IReadOnlyList<Landmark>` | 按瓦片 `.tdt` 路径聚合并结合线程安全的 `CustomLandmarkData` 匹配地标 |
| `TilePaths(nint areaInstance)` | `IReadOnlyList<TilePathEntry>` | 未过滤的全部唯一瓦片路径及质心坐标 |
| `ReadMap(nint inGameState, nint areaInstance)` | `MapUi` | 读取大地图可见状态、偏移与缩放（同时更新 `GameMinimap` 属性） |
| `CameraMatrix(nint inGameState)` | `float[]?` | 读取 16 浮点行主序 `WorldToScreen` 矩阵 |
| `ReadNpcDialog(nint inGameState)` | `NpcDialogInfo` | 读取 NPC 对话框开关状态、标题、选项矩形列表与 UI 画布尺寸 |
| `ReadQuests(nint inGameState, nint areaInstance)` | `IReadOnlyList<QuestEntry>` | 读取右侧任务追踪栏（`QuestTrackerPanelIndex = 7`）中的任务条目 |
| `ResolveComponentAddress(nint entity, string name)` | `nint` | 按组件名解析任意实体组件地址 |

### 4.4 寻路、探索、投影、时间与领域模型

- **`POE2Radar.Core.Pathfinding`**：
  - `AStarPathfinder`：使用 `ArrayPool<T>.Shared` 复用搜索缓冲区的 8 方向防穿角 A* 寻路，起终点不可通行时按 `NearestWalkable`（半径 20）自动吸附。提供两个重载：`FindPath(walkable, width, height, startX, startY, endX, endY, maxNodes = 100_000)` 与带危险权重重载 `FindPath(walkable, width, height, startX, startY, goalX, goalY, byte[]? dangerCost, float dangerWeight = 2.0f, int maxNodes = 300_000)`（每步代价为 `cost + dangerCost[ni] * dangerWeight`）。同时提供 `HasLineOfSight(...)`、`SimplifyLos(walkable, width, height, points, int maxSegmentGrid = 28)` 视线拉直简化，以及 `Simplify(path, every = 4)` 固定步长抽稀。
  - `FrontierExplorer.FindBestFrontier(walkable, width, height, startX, startY, Func<int, int, bool> isExplored, int minDist = 18, int maxDist = 260, int maxVisited = 60_000, Func<int, int, bool>? isBlocked = null)`：步长 2 粗网格 4 方向 BFS 配合二维前缀和集群密度评分 `(cluster + 4f) / (dist + 12f)`，返回 `FrontierTarget(X, Y, Distance, ClusterSize)`。
  - `MapProjection.GridDeltaToMapDelta` / `GridToMapPoint`：基于 38.7 度等距视角将网格坐标投影到覆盖层屏幕像素。
  - `ExplorationTracker`：线程安全探索网格记录器（半径 12 格），支持 `Update(x, y, nint)`、`Update(x, y, AreaIdentity)`、`IsExplored(x, y)`、`SnapshotVisited()` 与 `Reset()`。
- **`POE2Radar.Core.Geometry.CameraProjection`**：
  - `WorldToScreen(...)` / `GridToScreen(...)` 返回 `ProjectedPoint(ClientX, ClientY, ScreenX, ScreenY, OnScreen)`。
  - `ScreenToGridApprox(...)` 将屏幕坐标反投影至玩家高度平面网格坐标（解析 2x2 线性求逆 + Jacobian 数值回退）。
- **`POE2Radar.Core.Time`**：
  - `IClock`（`UtcNow`, `Sleep(ms, ct)`）、`SystemClock.Instance` 与确定性 `VirtualClock`（`Advance`, `AdvanceMs`, `TotalSleepMs`, `SleepCalls`, `OnSleep`）。
- **`POE2Radar.Core.Domain`**：
  - `AreaIdentity(string Code, uint Hash)`：不可变值类型区域标识，用于非指针场景下的区域切换判定。
  - `WorldModel(IClock? clock = null)`：线程安全领域状态模型。调用 `Update(WorldFrameInput)` 追踪实体速度（`EntityTrack`）并发出 7 类 `WorldEventKind` 事件（`ZoneChanged`, `EntitySpawned`, `EntityDied`, `BossWokeUp`, `DialogOpened`, `DialogClosed`, `QuestCompleted`，队列上限 `MaxEvents = 200`）；内置基于 `IClock` 的 TTL 黑名单（`Blacklist`, `IsBlacklisted`, `ClearBlacklist`, `GetBlacklist`）与空间查询（`GetTrack`, `FindHostileMonsters`, `FindBosses`, `FindQuestNpcs`, `ComputeMonsterCentroid`, `ComputeKiteDirection`）。

### 4.5 内存补丁与视觉微调（`POE2Radar.Core.Cheats`）

- **`CheatManager`**：
  - `ScanAndResolve()`：扫描 `CheatDefinition.All()` 中 5 项补丁特征码并解析常量地址。
  - `Toggle(string name)`：开关指定补丁（`"NoAtlasFog"`, `"RevealMap"`, `"InfiniteZoom"`, `"EnemyHealthBars"`, `"PlayerLightRadius"`）。
  - `SetConstantValue(string name, float value)`：修改浮点常量型补丁（如光照半径 `100..50000`）。
  - `GetStatus()` 返回 `IReadOnlyDictionary<string, CheatInfo>`。
  - `RestoreAll()`：恢复所有已修改的原始字节（程序退出时务必调用）。
- **`GameVisualTweaks`**：按实体组件写入客户端渲染/物理/目标属性开关，由 `Tick(areaInstance, entities)` 驱动。

### 4.6 离线构筑引擎（`POE2Radar.Core.BuildEngine`）

`POE2Radar.Core.BuildEngine` 提供完全离线、数据驱动的构筑规划库，不依赖游戏进程或输入系统（详见 [BUILD_ENGINE.md](BUILD_ENGINE.md)）：

- **`BuildProfileRegistry`**：加载程序集内嵌流派（`deadeye_leveling.json`, `witch_infernalist_sample.json`）及外部 `config/builds/*.json`，提供 `ListProfiles()`、`GetProfile(id)`、`RegisterOrSaveProfile(profile, persistToDisk)`、`RegisterFromJson(json, persistToDisk)` 与 `ValidateProfile(profile)`。
- **`StageResolver.Resolve(profile, character)`**：按等级、章节与区域前缀匹配 `(Active, Next)` 阶段。
- **`StatCalculator.Compute(profile, character)`**：根据 `StatScalingRules` 与 `ConditionalScalingBonuses` 计算三围、抗性、精魂、`EstimatedDps` 与 `EstimatedEhp`。
- **`RequirementChecker`**：提供 `CheckEquippedItems`、`CheckOwnedGems` 与 `EvaluateStageGems`（输出 `AvailableNow` / `NextToAcquire` / `Deferred`）。
- **`PassiveTreeEngine`**：提供 `ValidateAllocation`、`FindShortestPathToTarget`、`FindSafeRespecLeafCandidates`、`EstimateRespecGoldCost` 与 `Simulate`。
- **`EquipmentEvaluator.CompareSwap(profile, character, candidate)`**：按 `Clear` / `Boss` / `Survival` 权重返回 `EquipmentSwapComparison` 及 `SwapVerdict`。
- **`BuildAdvisor.Evaluate(profile, character, previousPlan?)`**：汇总生成带版本与增量 `BuildDiff` 的 `BuildAdjustmentPlan`。
- **`BuildSerialization` & `SimulatedCharacterFactory`**：负责 `CharacterState` / `BuildAdjustmentPlan` / 旧版 `deadeye-plan.json` 序列化，以及任意流派演示角色生成。

### 4.7 离线官方被动天赋树引擎（`POE2Radar.Core.PassiveTree`）

`POE2Radar.Core.PassiveTree` 封装官方 GGG PoE2 `1.0.0` 天赋树解析、多版本管理、BFS 路径模拟与诚实属性核算，完全离线无游戏进程依赖（详见 [PASSIVE_TREE_SIMULATOR.md](PASSIVE_TREE_SIMULATOR.md)）：

- **`PassiveTreeRepository`**：线程安全多版本仓库，自动加载程序集内嵌 `1.0.0`（`data.json.gz` + `manifest.json`）及外部 `config/passive-tree/<ver>/` 补丁覆盖；提供 `ListVersions()`、`GetTree(version?)` 与 `RegisterExternalVersion(version, dataJson, manifest?, persistToDisk)`。
- **`OfficialTreeParser` & `PassiveTreeLocalization`**：解析原始/GZip JSON，构建排序无向邻接表、`< 0.1px` 精度轨道坐标校验与曲线弧段几何，并完成中英双语词缀清理与翻译。
- **`PassiveTreeSimulator`**：提供 `CreateDefaultBuild`、`CreateDeadeyeLevelingPreset`、`ComputePointUsage`、`FindShortestPath`、`Allocate`、`Deallocate`（含 `cascade`）、`SetAscendancy`、`SetAttributeChoice`、`SetVariantChoice`、`ValidateConnectivity`、`CompareBuilds` 与 `PlanCandidateNodes`。
- **`PassiveTreeStatAggregator` & `PassiveTreeSerializer`**：输出 Main / WeaponSet1 / WeaponSet2 三层 52 桶确定性属性与 `UnimplementedMechanics` 透明报告（附 `DefaultDpsPolicyEn`/`Zh`）；支持标准 JSON 与 `POE2TREE1:`（GZip + Base64Url）分享码双向序列化。

### 4.8 离线模式、赛季玩法与运行方案引擎（`POE2Radar.Core.Modes`）

`POE2Radar.Core.Modes` 提供完全离线的运行方案管理、确定性单候选仲裁仿真与运行对比库，严禁访问游戏进程内存或 Win32 输入（详见 [MODES_AND_RUN_PROFILES.md](MODES_AND_RUN_PROFILES.md)）：

- **`ModeRegistry` & `MechanicRegistry`**：注册 4 种模式（`campaign` 含 `act1_clearfell`/`act1_act2_route` 显式区域覆盖、`endgame`、`ascendancy`、`boss`）与 8 种玩法（含 `MappedLeagueMechanic` vs `IsSimulatedLocalRule` 区分与 `SettingSchema` 校验）。
- **`RunProfileStore`**：线程安全读写 `config/run-profiles/`（`<safeId>.json`、`active_selection.json`、`deleted_presets.json`），提供 4 个内置锐眼预设、`WriteFileAtomic` 原子写入、损坏文件保留及 `CreateOrUpdate` / `Duplicate` / `Rename` / `Delete` / `ExportJson` / `ImportJson`。
- **`IOfflineMechanicHandler` & `MechanicHandlerRegistry`**：`OfflineMechanicHandlerBase` 与 8 个玩法状态机实现（`Expedition` / `Breach` / `Ritual` / `Delirium` / `Abyss` / `Essence` / `Strongbox` / `Vaal`）。
- **`OfflineModeRunner`、`ModeSessionManager`、`OfflineScenarioCatalog` & `StrictOfflineGuard`**：`VirtualClock` 驱动的确定性单候选仲裁执行（`Priority DESC`, `Id ASC`、`EventId` 去重、切图清理并保留剧情目标、SHA-256 `NormalizedDigest`）、`CompareRuns` 差异分析、10 个内置离线场景以及 `RealBackendAccessCount == 0` 运行时隔离断言。

### 4.9 Core 二次开发最小示例

```csharp
using POE2Radar.Core;
using POE2Radar.Core.Game;

using var proc = ProcessHandle.AttachToPoE()
    ?? throw new InvalidOperationException("PoE2 未运行");
var reader = new MemoryReader(proc);

nint slot = AobPatterns.GameStateRefs
    .SelectMany(p => AobScanner.ScanForResolvedAddresses(proc, reader, p))
    .Distinct()
    .FirstOrDefault(s => new Poe2Live(reader, s).TryResolve(out _, out _, out _));

if (slot == 0) throw new InvalidOperationException("未进入游戏场景或特征码需更新");

var live = new Poe2Live(reader, slot);
if (live.TryResolve(out var igs, out var ai, out var lp))
{
    var area = live.AreaCode(ai);
    var grid = live.PlayerGrid(lp);
    var vitals = live.PlayerVitals(lp);
    var entities = live.Entities(ai);
    Console.WriteLine($"Area={area}, Grid={grid}, HP={vitals?.HpCur}/{vitals?.HpUnreserved}, Entities={entities.Count}");
}
```

---

## 5. 脚本模式、离线仿真与自动化测试

脚本模式内置纯托管 **Jint 4 (ES2023)** JavaScript 引擎，每次运行绑定独立 `ScriptSession` 并在可取消后台线程执行。用户可在 Web 控制台「脚本模式」标签页编辑、模拟测试（Dry-Run）、断点调试与查看会话历史，也可通过游戏内 `F6` 键或 HTTP/MCP 接口控制。

### 5.1 内置模板脚本（自动生成于 `config/scripts/`）
- **`01_campaign_auto.js`**：自动过剧情主流程模板，按 `areaCode` 映射剧情目标表，依次清怪、前往地标、交互任务目标或传送门，未匹配区域自动探索。
- **`02_combat_farm.js`**：自动清图战斗示例，持续索敌、走位贴近、轮换技能与探索全图。
- **`03_self_test.js`**：安全诊断脚本，校验 `game`/`player`/`world`/`nav`/`script` 基础 API 与坐标投影。
- **`04_verify_underlying_apis.js`**：实机与离线底层接口综合校验脚本（7 阶段覆盖 `game`、`player`、`world.findQuestNpcs/findBosses`、`quest`、`ui` 高 DPI 坐标、`nav` A* 寻路与 `script` 状态持久化）。默认 `RUN_LIVE_DIALOG_CLICK = false` 不发送实机点击。

### 5.2 脚本 Host API 完整参考

底层由 `src/POE2Radar.Overlay/Scripting/Api/` 下的 7 个模块实现，所有时间与休眠操作均走 `IScriptRuntime.Clock`，所有键鼠操作均走 `ScriptHostContext.EffectiveInput`（Dry-Run 下结构替换为 `DryRunInputGuard`）。

| 命名空间 | 方法与签名 | 说明 |
|---|---|---|
| **全局** | `log(msg)`, `sleep(ms)`, `waitUntil(predicate, timeoutMs=15000, pollMs=100)`, `isRunning()` | 日志输出、可取消虚拟/真实休眠、条件轮询（`pollMs` 裁剪在 `20..1000ms`）、运行态检测 |
| **`game`** | `inGame()`, `isFocused()`, `areaCode()`, `areaLevel()`, `areaHash()`, `isMapOpen()`, `windowRect()`, `waitInGame(timeoutMs=30000)`, `waitForZoneChange(fromAreaHash, timeoutMs=20000)`, `waitForArea(areaPattern, timeoutMs=20000)` | 区域与窗口信息、等待进图与切图 |
| **`player`** | `grid()`, `world()`, `hpPct()`, `manaPct()`, `esPct()`, `vitals()`, `name()`, `level()`, `distanceTo(x, y)` | 角色坐标、生命/法力/能量护盾三围、网格距离计算 |
| **`world`** | `entities(filter?)`, `findNearest(patternOrFilter?)`, `findMonsters(maxDist=80)`, `findTransitions(pattern?)`, `findNpcs(pattern?)`, `findQuestNpcs(pattern?)`, `findBosses(maxDist=250)`, `findChests(onlyClosed=true)`, `landmarks(pattern?)`, `nearestLandmark(pattern?)`, `terrainInfo()`, `worldToScreen(wx, wy, wz=0)`, `gridToScreen(gx, gy, wz?)`, `entityToScreen(entity)` | 实体、任务 NPC、Boss（含休眠无敌态）、传送门、宝箱与地标检索，以及基于 `CameraProjection` 的坐标投影 |
| **`nav`** | `findPath(destX, destY, maxNodes=400000)`, `setHighlight(destX, destY, label?)`, `clearHighlight()`, `stepToward(destX, destY, opts?)`, `moveTo(destX, destY, opts?)`, `moveToEntity(patternOrFilter, opts?)`, `moveToLandmark(pattern, opts?)`, `findUnexploredPoint(minDist=25, maxDist=280)`, `exploreNext(opts?)`, `interact(patternOrFilter, opts?)` | 带路径缓存与 `SimplifyLos` 视线拉直的 A* 寻路、基于 `FrontierExplorer` 的前沿探索、卡位翻滚脱困、沿途清怪与目标交互过图 |
| **`combat`** | `aimAt(entity)`, `attack(entity, skillKey="RMB", holdMs=80)`, `clearNearby(opts?)`, `setAutoRules(enabled)`, `isAutoRulesEnabled()` | 瞄准攻击、按 Boss > Unique > Rare > 距离优先清怪与低血翻滚、联动 `AutoRuleEngine` |
| **`input`** | `tap(key, holdMs=35)`, `keyDown(key)`, `keyUp(key)`, `moveMouse(screenX, screenY)`, `moveMouseClient(clientX, clientY)`, `click(screenX, screenY, button="LMB", holdMs=40)`, `clickClient(clientX, clientY, button="LMB", holdMs=40)`, `releaseAll()` | 前台门控的键鼠操作；`dryRun=true` 时全部写入 `DryRunInputGuard` 而不触发真实 OS 输入 |
| **`ui`** | `isDialogOpen()`, `dialogTitle()`, `dialogOptions()`, `selectDialog(patternOrIndex, waitAfterMs=250)`, `closeDialog(force=false, waitAfterMs=200)` | 读取 NPC 对话框标题与选项（自动按 `Window / Canvas` 缩放高 DPI 坐标），按索引或通配符点击选项或按 `Escape` 关闭 |
| **`quest`** | `isAvailable()`, `list()`, `active()`, `find(pattern)`, `has(pattern)`, `isCompleted(pattern)` | 查询右侧任务追踪栏任务列表、活跃任务、按 ID/标题/详情匹配与完成状态判定 |
| **`script`** | `setStep(step)`, `get(key, defaultValue?)`, `set(key, value)`, `clearState()`, `isDryRun()` | 更新 HUD/控制台步骤文本、读写跨图持久化状态（`_state.json`）、判断当前是否处于 Dry-Run 模式 |

#### `world.entities(filter)` 与新增查询要点
- `filter` 支持字符串通配符（匹配 `metadata` 或 `shortName`）或过滤对象，支持字段：`category`, `pattern`, `alive`, `hostile`, `targetable`, `isBoss`, `opened`, `hasQuestMarker`, `poi`, `iconComplete`, `rarity`, `maxDist`。
- `world.findQuestNpcs(pattern?)` 仅返回 `category == Npc` 且 `targetable == true` 且满足 `hasQuestMarker || (poi && !iconComplete)` 的 NPC，并按 `hasQuestMarker` 降序、距离升序排序。
- `world.findBosses(maxDist = 250)` 返回敌对存活的 `isBoss || rarity == "Unique"` 怪物（不要求 `targetable == true`，便于脚本先接近休眠 Boss 触发唤醒）。
- `nav.stepToward` 内置路径缓存：当 `AreaHash` 未变、目标点偏移 `<= 6` 格、缓存时间 `< 1500ms` 且玩家距缓存路径最近点 `<= 15` 格时直接复用现有 A* 路径，卡位或换图时自动失效重算；路径简化使用 `AStarPathfinder.SimplifyLos(..., maxSegmentGrid: 24)`，`nav.findUnexploredPoint` 优先调用 `FrontierExplorer.FindBestFrontier` 并在无前沿时回退至步长 12 扫描。

### 5.3 会话状态与交互式调试器

Web 控制台（`http://localhost:7777`）的「脚本模式」标签页内置代码编辑器与 Jint 4 交互式调试器：
- **会话状态机**：每次运行分配独立 `sessionId`，`ScriptStatus.state` 严格在 `Idle` -> `Starting` -> `Running` / `Paused` -> `Stopping` -> `Completed` / `Cancelled` / `Faulted` 间流转；Dry-Run 模式下实时累计 `dryRunActionCount`，结束后可经 `GET /api/scripts/sessions` 回溯最近 20 次会话摘要与动作明细。
- **循环断点与步进调试**：点击左侧行号设置断点（或在代码中写 `debugger;`）。调试器按 `(LastPausedLine, LastPausedColumn)` 去重并在 `Continue()` 时复位，确保 `for` / `while` 循环体内的行断点在每一轮迭代都能再次命中；支持继续（`F5`）、单步跳过（`F10`）、单步进入与步出。
- **防死锁暂停态 REPL**：断点暂停时，`POST /api/scripts/eval` 将表达式投递至暂停中的 Jint 线程执行 `engine.Debugger.Evaluate`，可读取当前栈帧局部变量与闭包；若在求值期间调用 `Stop()`，引擎先取消令牌并唤醒挂起求值，避免线程死锁。未运行脚本时，`eval` 在默认 `dryRun=true` 的短生命周期沙箱中直接执行查询表达式。
- **语法检查与拾取**：支持 `POST /api/scripts/validate` 纯语法校验（返回精确行号和列号），左侧栏实时显示当前 `areaCode`、玩家坐标及附近出口/NPC。

### 5.4 离线物理仿真与快照回放

不依赖实机 PoE2 客户端即可运行完整脚本闭环验证。

#### 运行内置离线仿真场景（`SimScenarios` + `OfflineSimulatorRuntime`）

内置四个确定性场景：`SimScenarios.ClearfellCampaign()`、`SimScenarios.MultiPhaseBoss()`、`SimScenarios.NarrowCorridorMaze()`、`SimScenarios.HighDpiTownDialog()`。

```csharp
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

var scenario = SimScenarios.ClearfellCampaign();
var sim = new OfflineSimulatorRuntime(scenario);
var storage = new ScriptStorage(Path.Combine(Path.GetTempPath(), "poe2_sim_scripts"));
using var engine = new ScriptEngine(sim, storage);

var js = """
    nav.interact("Una");
    ui.selectDialog("Secrets in the Dark");
    nav.interact("Clearfell", { expectZoneChange: true });
    const boss = world.findBosses(250)[0];
    nav.moveTo(boss.x, boss.y, { arriveDist: 20, combatRadius: 45 });
    waitUntil(() => world.findMonsters(50).length > 0, 2000, 100);
    combat.clearNearby({ radius: 60, skills: ["Q", "RMB"] });
    """;

engine.RunCode(js, "sim_clearfell.js", dryRun: false);
engine.WaitForExit(10_000);

var metrics = sim.GetMetrics();
Console.WriteLine($"Area={metrics.FinalAreaCode}, Kills={metrics.Kills}, QuestsCompleted={metrics.QuestsCompleted}, VirtualMs={metrics.VirtualElapsedMs}");
```

#### 录制与离线回放快照（`SnapshotRecorder` + `SessionReplayRuntime`）

`SnapshotRecorder` 将任意 `ScriptGameSnapshot` 序列按 JSONL 格式落盘，并对相同 `AreaHash` 的地形网格执行 `TerrainRle` 游程编码去重。`SessionReplayRuntime` 加载该文件并在内部绑定 `VirtualClock` 与 `DryRunInputGuard`，确保回放绝不触发真实输入。

```csharp
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

// 1. 录制会话快照（数据可来自实机 RadarApp 或 OfflineSimulatorRuntime）
var tracePath = Path.Combine(Path.GetTempPath(), "session_trace.jsonl");
using (var recorder = new SnapshotRecorder(tracePath, sessionName: "clearfell_run"))
{
    recorder.Record(sim.GetSnapshot(), virtualTimeMs: 0);
    sim.StepTime(500);
    recorder.Record(sim.GetSnapshot(), virtualTimeMs: 500);
}

// 2. 离线加载并驱动脚本回放（纯 Dry-Run 安全隔离）
var replay = SessionReplayRuntime.LoadFromFile(tracePath);
using var replayEngine = new ScriptEngine(replay, storage);
replayEngine.RunCode("""
    const startArea = game.areaCode();
    sleep(500);
    log("Replayed from " + startArea + " to " + game.areaCode());
    """, "replay_check.js", dryRun: true);
replayEngine.WaitForExit(5000);

var summary = replay.GetSummary();
Console.WriteLine($"Frames={summary.FramesPlayed}/{summary.TotalFrames}, Areas={string.Join(",", summary.AreasSeen)}, Actions={summary.AttemptedActions.Count}");
```

### 5.5 策略运行时、输入仲裁与扩展模块

除 Jint JS 脚本外，Overlay 提供强类型 C# 策略运行时，与脚本引擎共享 `IScriptRuntime`、`IClock` 和 `InputArbiter`，可直接接入实机 `RadarApp` 或离线 `OfflineSimulatorRuntime`。

| 组件 | 命名空间与路径 | 核心接口与行为 |
|---|---|---|
| `InputArbiter` | `POE2Radar.Overlay.Input` (`Input/InputArbiter.cs`) | 实现 `IScriptInput`，按 7 级 `InputPriority`（`Low=0`, `Explore=10`, `Navigation=20`, `Objective=30`, `Combat=40`, `Dialog=50`, `Survival=100`）串行分发输入；`Survival` 抢占低优先级请求且绕过 1 秒滑动窗口限流（默认 `60/s`）；`ReleaseAll()` 默认不打断生存按键；提供 `CreateScopedInput` 与 `GetStats()` |
| `NavigatorService` | `POE2Radar.Overlay.Modules` (`Modules/NavigatorService.cs`) | 提供 `StepToward`、`ExploreFrontier`、`ClearCache`；结合 `AStarPathfinder.FindPath`（`300_000` 节点）、`SimplifyLos` 与 `FrontierExplorer`；内置 4 级卡死恢复（Tier 1 侧移 -> Tier 2 标记阻塞格重算 -> Tier 3 翻滚 -> Tier 4 30 秒 `WorldModel.Blacklist` 并返回 `NavStepStatus.Unreachable`） |
| `ICombatRoutine` / `DefaultArpgCombatRoutine` | `POE2Radar.Overlay.Modules` (`Modules/CombatRoutine.cs`) | 由 `CombatConfig` 配置技能（默认 `["Q", "RMB"]`）、索敌半径（`48`）、射程（`10..36`）与低血风筝阈值（`35%`）；优先按 `Boss > Unique > Rare > 距离` 攻击，低血沿 `WorldModel.ComputeKiteDirection(25f)` 翻滚，休眠 Boss 自动靠近唤醒 |
| `IBotMode` / `CampaignProfileMode` | `POE2Radar.Overlay.Modules` (`Modules/BotModesAndProfiles.cs`) | 消费声明式 `CampaignProfile` / `ZoneProfile` / `ProfileGoal`（支持 `talkNpc`, `killBoss`, `landmark`, `interact`, `portal`），内置 `CampaignProfile.CreateDefaultClearfell()`；一次性目标持久化到 `ScriptStorage`（`profile:{areaHash}:{goalId}`） |
| `IPlugin` / `AutoFlaskPlugin` / `SessionRecorderPlugin` | `POE2Radar.Overlay.Runtime` (`Runtime/Plugins.cs`) | `AutoFlaskPlugin`（`Band = Survival`）将 `AutoRuleEngine` 接入策略周期并以 `InputPriority.Survival` 发键；`SessionRecorderPlugin`（`Band = Idle`）以被动观察者模式录制 JSONL+RLE 快照 |
| `StrategyRunner` / `DecisionTraceLog` | `POE2Radar.Overlay.Runtime` (`Runtime/StrategyRunner.cs`, `DecisionTrace.cs`) | 固定周期抢占式调度（`Survival` -> `HazardDodge` -> `Interrupt` -> `Combat` -> `Objective` -> `Navigation`），支持 `StepOnce`、`RunTicks`、`Start`/`Stop` 与 `GetStatus()`；最近 300 条决策写入 `DecisionTraceLog` |

#### 使用 `StrategyRunner` 运行离线策略与录制示例

```csharp
using POE2Radar.Overlay.Automation;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Runtime;
using POE2Radar.Overlay.Scripting;
using POE2Radar.Overlay.Simulation;

var sim = new OfflineSimulatorRuntime(SimScenarios.ClearfellCampaign());
var storage = new ScriptStorage(Path.Combine(Path.GetTempPath(), "poe2_strategy_demo"));
var rules = new AutoRuleEngine(Path.Combine(Path.GetTempPath(), "poe2_strategy_rules.json"));
using var recorder = new SessionRecorderPlugin(sim.Clock);
recorder.StartRecording(Path.Combine(Path.GetTempPath(), "strategy_trace.jsonl"), "clearfell_strategy");

using var runner = new StrategyRunner(
    sim,
    storage,
    new CampaignProfileMode(CampaignProfile.CreateDefaultClearfell()),
    new DefaultArpgCombatRoutine(),
    plugins: [new AutoFlaskPlugin(rules, sim.Clock), recorder]);

runner.RunTicks(maxTicks: 200, tickIntervalMs: 100, stopWhen: _ => sim.GetMetrics().QuestsCompleted > 0);
recorder.StopRecording();

var status = runner.GetStatus();
Console.WriteLine($"Ticks={status.Ticks}, Area={status.AreaCode}, Kills={sim.GetMetrics().Kills}, Traces={status.TraceCount}");
```

### 5.6 自动化测试套件（`--selftest` 与 `--selftest-offline`）

`Overlay.dll` 提供两套自动化自测入口：

```powershell
dotnet build POE2Radar.slnx

# 1. 纯离线自动化测试（零进程枚举/内存读取/键鼠输入，重点覆盖 Modes / Mechanics / RunProfile 与离线 HTTP 接口）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest-offline

# 2. 完整自测套件（涵盖规则/脚本/仿真/策略 30 项回归、BuildEngine、PassiveTree 及离线 Modes 校验）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest
```

- **`--selftest-offline`（纯离线模式）**：无需 PoE2 客户端与管理员权限，跳过任何实机进程探查，专注验证 `POE2Radar.Core.Modes`（4 模式 × 8 玩法、安全 ID 与前向版本拒绝、原子落盘与损坏文件保留、10 场景确定性回放与优先级翻转、`StrictOfflineGuard` 断言 `RealBackendAccessCount == 0`）以及 `/modes` 与全部 13 个 `/api/modes/*` 端点的隔离回环端到端行为。
- **`--selftest`（完整套件）**测试覆盖范围：
- **Tests 01-16（核心规则、脚本引擎、API 与实机 Dry-Run）**：`AutoRuleEngine` 条件/冷却/WaitSec、`ScriptStorage` 路径穿越防护、活动剧情闭环、Dry-Run 零输入安全、死循环强制中止、JS 异常行号捕获、`waitUntil`/`sleep`、`ApiServer` 端到端 HTTP 接口、`SendInputNative` 键码解析、多区域探索与 Boss 战、交互式单步调试器、语法校验与 REPL、实机 PoE2 内存 Dry-Run（游戏未运行时跳过或自动处理）、任务 NPC/休眠 Boss/对话与任务 API、高 DPI 画布缩放与 `04_verify_underlying_apis.js`。
- **Tests 17-24（重构回归、离线物理仿真与快照回放）**：`ScriptSession` 状态机与循环断点/暂停求值防死锁、`DryRunInputGuard` 动作记录与计数、`VirtualClock` 确定性推进与 `CameraProjection` 正反投影精度、`OfflineSimulatorRuntime` 全部 4 个场景（`ClearfellCampaign`, `MultiPhaseBoss`, `NarrowCorridorMaze`, `HighDpiTownDialog`）、`SnapshotRecorder` / `SessionReplayRuntime` JSONL+RLE 往返压缩与回放、异步 `ApiServer` 并发请求及线程安全配置存储。
- **Tests 25-30（领域模型、寻路升级、输入仲裁与策略运行时）**：
  - Test 25：`WorldModel` 速度追踪、生命周期事件、休眠 Boss 唤醒与 TTL 黑名单。
  - Test 26：扁平池化 `AStarPathfinder`、危险代价避障、`HasLineOfSight` / `SimplifyLos` 防穿角与 `FrontierExplorer`。
  - Test 27：`InputArbiter` 优先级串行化、生存级抢占与滑动窗口限流。
  - Test 28：`StrategyRunner` 六段抢占调度（`AutoFlaskPlugin` 生存 > `Combat` > `CampaignProfileMode`）。
  - Test 29：`StrategyRunner` 搭配 `SessionRecorderPlugin` 录制并经 `SessionReplayRuntime` 离线回放端到端校验。
  - Test 30：`ApiServer` 端点 `/api/strategy/status`、`/api/strategy/traces` 与 `/api/sim/run` 端到端校验。
- **`BuildEngine` 离线构筑引擎与 `/api/build/*` 测试**：校验 `deadeye_leveling` 与 `witch_infernalist_sample` 双流派加载与 `ValidateProfile` 规则、`StageResolver`、`StatCalculator`（含 `ConditionalScalingBonuses`）、`RequirementChecker`、`PassiveTreeEngine`（BFS 最短路径、互斥升华、安全叶节点与洗点推演）、`EquipmentEvaluator`、`BuildSerialization` 旧版 `deadeye-plan.json` 导入以及全部 `/api/build/*` HTTP 端点。

仅能在真实 PoE2 客户端内完成的核验项见仓库根目录 [MANUAL_TEST_REQUIRED.md](../MANUAL_TEST_REQUIRED.md)。
