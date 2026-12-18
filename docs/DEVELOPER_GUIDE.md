# POE2Radar 开发文档（工具使用与接口参考）

本文档面向开发者与进阶用户，系统介绍 **POE2Radar** 的整体架构、各工具（`Overlay`、`Research`、`mcp-server`、`publish.ps1`）的使用方法、本地 HTTP REST API、MCP 工具集以及 `POE2Radar.Core` C# 核心库接口。

---

## 1. 项目架构与构建

### 1.1 模块划分

项目采用「三层 .NET 10（Windows x64）+ Node.js MCP Server」结构：

| 模块 | 路径 | 职责 |
|---|---|---|
| **POE2Radar.Core** | `src/POE2Radar.Core/` | 外部进程内存读写、PoE2 偏移表、AOB 特征码扫描、实时游戏状态读取、A* 寻路、坐标投影、作弊补丁引擎 |
| **POE2Radar.Overlay** | `src/POE2Radar.Overlay/` | 144Hz 渲染 / 30Hz 世界刷新主循环、Direct2D 透明覆盖层、WinForms 设置窗、自动化规则引擎、本地 HTTP API 与 Web 控制台 |
| **POE2Radar.Research** | `src/POE2Radar.Research/` | 开发期逆向/偏移发现与版本更新校验 CLI 工具（不参与 Overlay 打包） |
| **poe2radar-mcp** | `mcp-server/` | 基于 stdio 的 MCP Server，将 `localhost:7777` 的 HTTP API 暴露为 AI 可调用的 13 个工具 |

```mermaid
flowchart LR
    PoE2["PathOfExile.exe (游戏进程)"]
    Core["POE2Radar.Core<br/>ProcessHandle / MemoryReader / Poe2Live / CheatManager"]
    Overlay["POE2Radar.Overlay<br/>RadarApp + Direct2D + AutoRuleEngine"]
    API["ApiServer<br/>http://localhost:7777"]
    Web["Web Dashboard (浏览器)"]
    MCP["mcp-server (Node.js stdio)"]
    AI["AI 客户端 (Claude / Antigravity)"]
    Res["POE2Radar.Research (CLI 探针)"]

    PoE2 -->|"NtReadVirtualMemory / WriteProcessMemory"| Core
    Core --> Overlay
    Core --> Res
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

# 直接运行 Overlay（需管理员权限，且 PoE2 已进入地图/主城）
dotnet run --project src/POE2Radar.Overlay -- --launched

# 打包单文件自包含 Release 版并生成 zip（输出到 publish/Overlay.exe 与 POE2Radar-<Version>-win-x64.zip）
powershell -ExecutionPolicy Bypass -File .\publish.ps1
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -Version v1.1.0
```

> **CI 自动发布**：推送 `v*` 格式的 Git Tag（如 `git tag v1.1.0 && git push origin v1.1.0`）将触发 `.github/workflows/release.yml`，自动构建单文件 exe 并发布 GitHub Release。

---

## 2. 工具使用指南

### 2.1 `POE2Radar.Overlay`（主程序）

#### 启动机制
- 默认双击或无参启动 `Overlay.exe` 时，程序会自动在同目录创建一个随机英文名称的硬链接（如 `Tocufe.exe`），并以 `--launched` 参数拉起该进程后退出原进程；退出时自动清理历史硬链接。
- 开发调试时可直接传入 `--launched` 跳过随机名称重拉起。
- 需要**管理员权限**以通过 `OpenProcess` 读取/修补游戏进程内存；且进入游戏场景（非登录/选人界面）后 `Bootstrap.ResolveGameStateSlot` 才会解析成功。

#### 快捷键与鼠标交互

| 按键 / 操作 | 功能说明 |
|---|---|
| `F1` | 开关 **NoAtlasFog**（移除异界迷雾） |
| `F2` | 开关 **RevealMap**（全图高亮显示） |
| `F3` | 开关 **InfiniteZoom**（解除镜头缩放上限） |
| `F4` | 开关 **EnemyHealthBars**（强制显示敌人血条） |
| `F5` | 开关 **PlayerLightRadius**（修改玩家光照半径，数值在 F9 窗口滑动条调节） |
| `F6` | 启动 / 停止当前选中的脚本（默认 `01_campaign_auto.js`） |
| `F7` | 循环切换手动寻路目标（来源 `config/pathing_targets.json` 中已启用项） |
| `Esc` | 清除手动寻路目标，恢复自动寻找最近目标 |
| `F8` | 开关自动药剂 / 自动技能总开关（与 Web 控制台完全同步，仅游戏窗口前台聚焦时触发） |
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
| `config/radar_settings.json` | 雷达外观、分类显隐、圆点/字体大小、颜色、小地图、探索迷雾、地形配色、校准参数、药剂阈值等全部设置 |
| `config/watched_entities.json` | 关注实体规则表（`pattern`, `label`, `color`, `enabled`, `size`），为空时加载内置 `default_watched.json` |
| `config/pathing_targets.json` | 自动寻路优先级目标列表（默认含 `AreaTransition`, `Waypoint`, `Checkpoint`, `QuestChest`, `QuestObject` 等） |
| `config/auto_rules.json` | 自动化按键规则列表（默认含 Life Flask、Mana Flask、Guard Skill） |
| `config/scripts/*.js` | JavaScript 自动过剧情/战斗脚本及持久化状态 `_state.json` |

---

### 2.2 `POE2Radar.Research`（偏移探测与验证 CLI）

用于游戏版本更新后定位漂移的偏移量、验证读取链路及排查结构变化。需在 PoE2 运行且进入场景时，以管理员权限执行：

```powershell
dotnet run --project src/POE2Radar.Research -- <参数>
```

#### 命令行参数一览

| 参数 | 说明 | 使用示例 |
|---|---|---|
| `--verify` | **一键端到端校验**：验证 GameState AOB、主链、区域信息、角色信息、三围、实体列表、地形网格、地标、大小地图 UI、相机矩阵以及全部 5 个作弊 AOB | `... -- --verify` |
| `--chain` | 验证顶层指针链 `GameState → InGameState → AreaInstance → LocalPlayer` | `... -- --chain` |
| `--info` | 输出 `AreaInfo` 代码/名称、`Player` 名称/等级、`Camera` 指针及 Zoom 值与头部浮点转储 | `... -- --info` |
| `--aob` | 扫描 `AobPatterns.IngameStateRefs` 特征码并打印解析的全局槽位 | `... -- --aob` |
| `--entity <hexAddr>` | 解析指定地址的实体：ID、IsValid、Metadata、全部命名组件及坐标/血量 | `... -- --entity 0x3D23A705200` |
| `--hp <N> [--mana <N>]` | 按当前生命值（可选法力值）全局数值扫描，定位 `Life` 组件及其所属实体 | `... -- --hp 1257 --mana 2220` |
| `--find <hexAddr> [--near <hexAddr>] [--window <N>]` | 指针反查：无 `--near` 时扫描全部私有内存区；有 `--near` 时仅扫描 `[near, near+window)` 并输出相对偏移 | `... -- --find 0x3D23A705200 --near 0x3D21F737000 --window 0x2000` |
| `--dump <hexAddr> [--dump-len <N>]` | 以 16 字节/行转储指定地址内存（默认 256 字节） | `... -- --dump 0x3D21F7370A0 --dump-len 160` |
| `--find-entities [--window <N>]` | 扫描 `AreaInstance` 中所有实体红黑树 `std::map`（用于重新定位 `AwakeEntities` / `SleepingEntities`） | `... -- --find-entities --window 0x4000` |
| `--find-terrain [--window <N>]` | 扫描 `AreaInstance` 中大尺寸 `StdVector`（用于重新定位 `TerrainMetadata`、`GridWalkableData`、`BytesPerRow`） | `... -- --find-terrain --window 0x2000` |
| `--find-map` | 自动搜索 `InGameState` 下的 `UiRoot`（自引用节点），BFS 遍历 UI 树定位 `DefaultShift=(0,-20)` 的地图元素与可见标志位 | `... -- --find-map` |
| `--tiles` | 统计当前区域所有地形瓦片 `.tdt` 路径，列出匹配 Boss/Arena/Waypoint 等关键词的候选地标 | `... -- --tiles` |
| `--rarity` | 采样当前活着的怪物 `ObjectMagicProperties`（`0x00..0x180`），找出取值在 `0..3` 且随怪物变化的稀有度偏移（建议在混合怪群中执行） | `... -- --rarity` |
| `--camera` | 扫描 `InGameState` 指向的对象，寻找能将玩家世界坐标投影到屏幕中心且正确展开周围怪物的 4×4 矩阵 | `... -- --camera` |
| `--watch` | 后台持续监听换图事件，每次切换区域打印 `AreaInstance` 前 `0x200` 字节转储，便于对比定位 `CurrentAreaHash` 与 `CurrentAreaLevel` | `... -- --watch` |

#### 版本更新（Patch）标准适配流程
1. **先跑验证**：执行 `dotnet run --project src/POE2Radar.Research -- --verify` 快速定位哪些环节失效。
2. **修复顶层链**：若 `GameState` AOB 失效，检查 `AobPatterns.GameStateRefs`（通常为 `jnz` 目标距离或 `GameState` 内部偏移变动）；再通过 `--hp` + `--find` 定位新的 `AreaInstance.LocalPlayer` 偏移。
3. **修复二级偏移**：分别运行 `--find-entities`、`--find-terrain`、`--find-map`、`--camera`、`--info`、`--rarity`、`--watch` 重新确认 `Poe2Offsets.cs` 内偏移值。
4. **更新作弊特征码**：若 `--verify` 中某项作弊提示 `pattern not found`，在 `CheatDefinition.cs` 中通配漂移的结构体偏移或寄存器编码并确认全 `.text` 唯一命中。
5. **复核并打包**：再次运行 `--verify` 确认全部通过，最后运行 `.\publish.ps1` 重新打包。

---

### 2.3 `mcp-server`（AI / MCP 集成工具）

`mcp-server/index.js` 是一个基于 `@modelcontextprotocol/sdk` 的 stdio MCP 服务，将运行中的 `Overlay` HTTP API（`http://localhost:7777`）包装为标准 MCP 工具供 AI 助手实时读写游戏数据与雷达配置。

#### 安装与配置

```powershell
cd mcp-server
npm install
```

在支持 MCP 的客户端（如 Claude Code、Antigravity 等）配置中添加：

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

> 使用前请确保 `POE2Radar.Overlay` 已启动并在 `http://localhost:7777` 监听。

#### MCP 工具列表（共 13 个）

| 工具名 | 参数 | 对应 HTTP 接口 | 功能说明 |
|---|---|---|---|
| `game_state` | 无 | `GET /state` | 获取当前区域、玩家坐标、HP/Mana 百分比、自动药剂状态、实体分类统计 |
| `get_entities` | `category?`, `alive?`, `search?`, `radius?`, `limit?` (默认 100) | `GET /entities` | 查询当前区域实体，支持按分类、存活状态、关键词（本地二次过滤）、距离半径筛选 |
| `get_landmarks` | 无 | `GET /landmarks` | 列出当前区域地形特征地标及距玩家距离 |
| `get_watched` | 无 | `GET /api/watched` | 获取当前关注实体规则列表 |
| `watch_entity` | `pattern` (必填), `label` (必填), `color?` (`#ff5555`), `size?` (`7`) | `POST /api/watched` | 新增关注实体规则与自定义雷达显示名称 |
| `unwatch_entity` | `pattern` (必填) | `DELETE /api/watched` | 删除指定关注实体规则 |
| `get_settings` | 无 | `GET /api/settings` | 获取全部雷达视觉与功能配置 |
| `update_settings` | `settings` (`Record<string, any>`) | `POST /api/settings` | 局部更新任意雷达配置字段并立即持久化 |
| `get_pathing` | 无 | `GET /api/pathing` | 获取自动寻路目标列表及当前选中索引 |
| `set_path_target` | `pattern` (必填), `label?` | `POST /api/pathing` | 新增寻路目标规则 |
| `get_rules` | 无 | `GET /api/rules` | 获取自动药剂/自动技能规则引擎开关与规则列表 |
| `add_rule` | `name` (必填), `key` (必填，如 `"Q"`, `"1"`), `cooldown?` (`2`), `hpBelow?`, `manaBelow?`, `enemiesNearby?` | `POST /api/rules` | 新增自动化按键规则（单字符自动转为大写 ASCII/VK 码） |
| `search_database` | `query` (必填) | `GET /api/database` | 在内置 6,692 条 GGPK 实体路径数据库中模糊检索（最多返回 50 条） |
| `list_scripts` | 无 | `GET /api/scripts` | 列出所有已保存脚本与当前脚本引擎运行状态 |
| `get_script` | `name` (必填) | `GET /api/scripts/file` | 读取指定脚本源代码 |
| `save_script` | `name` (必填), `code` (必填) | `POST /api/scripts/file` | 创建或更新 JavaScript 脚本文件 |
| `run_script` | `name?`, `code?`, `dryRun?` | `POST /api/scripts/run` | 运行已保存脚本或内联代码（`dryRun=true` 仅模拟日志不发键鼠） |
| `stop_script` | 无 | `POST /api/scripts/stop` | 立即中止运行中脚本并释放所有按住的键鼠 |
| `script_status` | 无 | `GET /api/scripts/status` | 获取脚本引擎状态、当前步骤、耗时、错误与实时日志 |

---

## 3. 本地 HTTP REST API 参考

服务由 `POE2Radar.Overlay.Web.ApiServer` 提供，默认监听 **`http://localhost:7777`**。

### 3.1 通用约定
- **编码与命名**：UTF-8 JSON，属性名采用 `camelCase`。
- **跨域**：所有响应均携带 `Access-Control-Allow-Origin: *`。
- **错误响应**：状态码 `400` / `404` / `500`，返回 `{ "error": "<原因>" }`。

### 3.2 端点总览

| 方法 | 路径 | 说明 |
|---|---|---|
| `GET` | `/` | 返回内置单页 Web Dashboard HTML |
| `GET` | `/health` | 健康检查与在局状态 |
| `GET` | `/state` | 当前游戏快照（区域、三围、玩家坐标、实体统计） |
| `GET` | `/entities` | 当前区域实体列表（支持过滤与排序） |
| `GET` | `/landmarks` | 当前区域地形地标列表（按距离升序） |
| `GET` / `POST` / `PUT` / `DELETE` | `/api/watched` | 关注实体增删改查 |
| `GET` | `/api/watched/export` | 导出 `watched_entities.json` 下载文件 |
| `POST` | `/api/watched/import` | 批量导入合并关注实体 JSON 数组 |
| `GET` / `POST` | `/api/settings` | 读取 / 局部热更新 `RadarSettings` |
| `GET` / `POST` / `PUT` / `DELETE` | `/api/pathing` | 寻路目标增删改查 |
| `GET` / `POST` | `/api/pathing/cycle` | 切换到下一个已启用的寻路目标 |
| `GET` / `POST` / `PUT` / `DELETE` | `/api/rules` | 自动化规则增删改查 |
| `GET` / `POST` | `/api/rules/toggle` | 切换自动化规则引擎总开关 |
| `GET` | `/api/database` | 获取完整 GGPK 实体元数据路径数组（6,692 条） |
| `GET` | `/api/scripts` | 列出 `config/scripts/*.js` 脚本文件与当前脚本引擎状态 |
| `GET` / `POST` / `DELETE` | `/api/scripts/file` | 读取 / 创建更新 / 删除脚本文件 |
| `POST` | `/api/scripts/run` | 启动指定脚本或内联 JS 代码（支持 `dryRun` 模拟模式） |
| `POST` | `/api/scripts/stop` | 强制中止当前运行中的脚本并释放所有按键 |
| `GET` | `/api/scripts/status` | 获取脚本运行状态、步骤、耗时、错误信息与最近 250 条日志 |
| `POST` | `/api/scripts/logs/clear` | 清空脚本运行日志 |

### 3.3 核心接口详情

#### `GET /health`
```json
{ "ok": true, "inGame": true }
```

#### `GET /state`
返回当前帧实时状态（注：为隐私保护，`charName` 不会在接口中输出）：
```json
{
  "inGame": true,
  "areaCode": "G_Endgame_Town",
  "areaHash": 2604652517,
  "areaLevel": 65,
  "mapVisible": false,
  "zoom": 0.55,
  "hpPct": 100.0,
  "manaPct": 100.0,
  "autoFlask": true,
  "flask": "armed",
  "player": { "x": 737.5, "y": 613.5 },
  "entityCount": 22,
  "counts": { "Npc": 9, "Other": 6, "Object": 6, "Player": 1 }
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

#### `/api/settings`（雷达配置）
- `GET /api/settings`：返回完整 `RadarSettings` JSON 对象。
- `POST /api/settings`：Body 传任意键值的局部补丁对象（属性名不区分大小写，支持 `bool` / `int` / `float` / `string`），立即应用并写入 `config/radar_settings.json`，返回更新后的完整 `RadarSettings`。
  - 常用分组字段：
    - 语言：`language`（`"zh"` 中文 / `"en"` English，默认 `"zh"`，同步生效于 Web 控制台、覆盖层 HUD 与 F9 设置窗口）
    - 显示开关：`showMonsters`, `showRareMonsters`, `showUniqueMonsters`, `showNpcs`, `showChests`, `showTransitions`, `showPlayers`, `showLandmarks`, `showNameplates`, `showTerrain`, `showStatusBar`, `showWatchedLabels`, `persistEntities`
    - 分类标签开关：`showMonsterLabels`, `showChestLabels`, `showTransitionLabels`, `showNpcLabels`, `showLandmarkLabels`, `showPoiLabels`
    - 圆点与字体：`monsterDotSize`, `rareDotSize`, `uniqueDotSize`, `fontFamily`, `landmarkFontSize`, `statusFontSize` 等
    - 颜色（Hex）：`monsterColor`, `magicColor`, `rareColor`, `uniqueColor`, `npcColor`, `chestColor`, `transitionColor`, `terrainEdgeColor` 等
    - 小地图与迷雾：`showMinimap`, `minimapSize`, `minimapScale`, `minimapPosition`, `showExplorationFog`, `fogOpacity`
    - 寻路与校准：`showPath`, `pathColor`, `pathWidth`, `offsetX`, `offsetY`, `scaleMul`
    - 自动药剂：`hpThreshold`, `manaThreshold`, `flaskLifeKey`, `flaskManaKey`, `flaskLifeCooldownMs`, `flaskManaCooldownMs`

#### `/api/pathing` & `/api/pathing/cycle`
数据模型 `PathingEntry`：`{ "pattern": "AreaTransition", "label": "Area Exit", "enabled": true }`
- `GET /api/pathing`：返回 `{ "targets": PathingEntry[], "current": 0 }`。
- `POST /api/pathing`：新增目标（Body 为 `PathingEntry`）。
- `PUT /api/pathing`：按 `pattern` 更新 `label` / `enabled`。
- `DELETE /api/pathing?pattern=<pattern>`：删除目标。
- `GET /api/pathing/cycle`：切换到下一个启用的目标，返回 `{ "ok": true, "current": "...", "label": "..." }`。

#### `/api/rules` & `/api/rules/toggle`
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
底层通过 `NtReadVirtualMemory` 执行无异常/抛异常两套读取接口：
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
  - `ReadExecutableSections` / `ReadDataSections`：读取主模块代码段 / 数据段字节。
  - `FindPattern(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte?> pattern)`：支持 `null` 通配符的字节模式匹配。
  - `FindGlobalPointerTo` / `FindReferencesTo` / `FindFieldAccessHits`：逆向辅助方法。
- **`Poe2`**（`src/POE2Radar.Core/Game/Poe2Offsets.cs`）：所有 PoE2 结构体偏移量的唯一事实来源（`GameState`、`InGameState`、`AreaInstance`、`Entity`、`EntityDetails`、`ComponentLookUp`、`Life`、`Render`、`PlayerComponent`、`Camera`、`MinimapIcon`、`ObjectMagicProperties`、`ChestComponent`、`Positioned`、`MonsterComponent`、`Targetable`、`PathfindingComponent`、`Terrain`、`MapUiElement`、`UiElement`）。

### 4.3 实时游戏状态读取：`Poe2Live`

构造函数：`new Poe2Live(MemoryReader reader, nint gameStateSlot)`

| 方法 | 返回值 | 说明 |
|---|---|---|
| `TryResolve(out nint inGameState, out nint areaInstance, out nint localPlayer)` | `bool` | 每帧解析顶层链；切图/加载/选人界面时返回 `false` |
| `AreaCode(nint areaInstance)` | `string` | 区域内部代码（如 `G_Endgame_Town`，按区域缓存） |
| `AreaLevel(nint areaInstance)` | `int` | 当前区域怪物等级 |
| `AreaHash(nint areaInstance)` | `uint` | 当前区域实例随机哈希 |
| `PlayerName(nint localPlayer)` / `PlayerLevel(nint localPlayer)` | `string` / `int` | 本地角色名称与等级 |
| `PlayerGrid(nint localPlayer)` | `Vector2?` | 玩家当前网格坐标（`World / 10.8696`） |
| `PlayerVitals(nint localPlayer)` | `Vitals?` | 生命/法力/能量护盾当前值与未保留上限（内置 `Health` 偏移自愈扫描） |
| `Entities(nint areaInstance)` | `List<EntityDot>` | 遍历 `AwakeEntities` 红黑树，按区域缓存组件地址并支持 NPC/传送门/宝箱离屏持久化 |
| `Terrain(nint areaInstance)` | `TerrainData?` | 解包半字节压缩的可通行地形网格（`Walkable` 为 0/1 扁平数组） |
| `Landmarks(nint areaInstance)` | `IReadOnlyList<Landmark>` | 按瓦片 `.tdt` 路径聚合并结合 `CustomLandmarkData` 匹配地标 |
| `TilePaths(nint areaInstance)` | `IReadOnlyList<TilePathEntry>` | 未过滤的全部唯一瓦片路径及质心坐标 |
| `ReadMap(nint inGameState, nint areaInstance)` | `MapUi` | 读取大地图可见状态、偏移与缩放（同时更新 `GameMinimap` 属性） |
| `CameraMatrix(nint inGameState)` | `float[]?` | 读取 16 浮点行主序 `WorldToScreen` 矩阵 |
| `ResolveComponentAddress(nint entity, string name)` | `nint` | 按组件名解析任意实体组件地址 |

### 4.4 寻路、投影与探索追踪（`POE2Radar.Core.Pathfinding`）

- **`AStarPathfinder`**：
  - `FindPath(byte[] walkable, int width, int height, int startX, int startY, int endX, int endY, int maxNodes = 100_000)` → `PathResult?(Points, GridDistance, NodesVisited)`（8 方向带防穿角校验，起终点不可走时自动吸附最近可通行格）
  - `Simplify(List<(int X, int Y)> path, int every = 4)`：路径抽稀
- **`MapProjection`**：
  - `GridDeltaToMapDelta(Vector2 delta, float mapScale, float deltaWorldZ = 0f)` / `GridToMapPoint(...)`：基于 38.7° 等距视角将网格坐标投影到覆盖层屏幕像素坐标。
- **`ExplorationTracker`**：
  - `Update(float playerGridX, float playerGridY, nint areaInstance)` / `IsExplored(int x, int y)`：记录已探索区域（半径 12 格，切换区域自动重置）。

### 4.5 内存补丁与视觉微调（`POE2Radar.Core.Cheats`）

- **`CheatManager`**：
  - `ScanAndResolve()`：扫描 `CheatDefinition.All()` 中 5 项补丁特征码并解析常量地址。
  - `Toggle(string name)`：开关指定补丁（`"NoAtlasFog"`, `"RevealMap"`, `"InfiniteZoom"`, `"EnemyHealthBars"`, `"PlayerLightRadius"`）。
  - `SetConstantValue(string name, float value)`：修改浮点常量型补丁（如光照半径 `100..50000`）。
  - `GetStatus()` → `IReadOnlyDictionary<string, CheatInfo>`。
  - `RestoreAll()`：恢复所有已修改的原始字节（程序退出时务必调用）。
- **`GameVisualTweaks`**：按实体组件写入客户端渲染/物理/目标属性开关（如隐藏普通怪血条、缩放实体等），由 `Tick(areaInstance, entities)` 驱动。

### 4.6 Core 二次开发最小示例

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

## 5. 脚本模式（JavaScript 自动过剧情引擎）

脚本模式内置纯托管 **Jint (ES2023)** JavaScript 引擎，在独立可取消后台线程执行，支持在 Web 控制台「脚本模式」标签页直接编辑、模拟测试（Dry-Run）与实时查看日志，也可通过游戏内 `F6` 键或 HTTP/MCP 接口控制。

### 5.1 内置模板脚本（自动生成于 `config/scripts/`）
- **`01_campaign_auto.js`**：自动过剧情主流程模板，按 `areaCode` 映射剧情目标表，自动清怪 → 寻路至地标/任务点/传送门 → 交互过图 → 遇未知区域自动探索。
- **`02_combat_farm.js`**：自动清图战斗示例，持续索敌、走位贴近、轮换技能与探索全图。
- **`03_self_test.js`**：安全诊断脚本，校验 `game`/`player`/`world`/`nav`/`script` 全部 API 与坐标投影。

### 5.2 脚本 API 速查

| 命名空间 | 方法 | 说明 |
|---|---|---|
| **全局** | `log(msg)`, `sleep(ms)`, `waitUntil(fn, timeoutMs=15000, pollMs=100)`, `isRunning()` | 日志输出、可取消休眠、条件轮询、运行态检测 |
| **`game`** | `inGame()`, `isFocused()`, `areaCode()`, `areaLevel()`, `areaHash()`, `isMapOpen()`, `windowRect()`, `waitInGame(ms)`, `waitForZoneChange(fromHash, ms)`, `waitForArea(pattern, ms)` | 区域与窗口信息、等待进图与切图 |
| **`player`** | `grid()`, `world()`, `hpPct()`, `manaPct()`, `esPct()`, `vitals()`, `name()`, `level()`, `distanceTo(x, y)` | 角色坐标、血蓝护盾三围、距离计算 |
| **`world`** | `entities(filter?)`, `findNearest(patOrFilter)`, `findMonsters(maxDist=80)`, `findTransitions(pat?)`, `findNpcs(pat?)`, `findChests(onlyClosed=true)`, `landmarks(pat?)`, `nearestLandmark(pat?)`, `terrainInfo()`, `worldToScreen(wx, wy, wz)`, `gridToScreen(gx, gy)`, `entityToScreen(ent)` | 实体/怪物/出口/NPC/宝箱/地标检索与 3D→屏幕坐标投影 |
| **`nav`** | `findPath(x, y)`, `setHighlight(x, y, label?)`, `clearHighlight()`, `stepToward(x, y, opts?)`, `moveTo(x, y, opts?)`, `moveToEntity(pat, opts?)`, `moveToLandmark(pat, opts?)`, `findUnexploredPoint(minD, maxD)`, `exploreNext(opts?)`, `interact(pat, opts?)` | A* 寻路、带卡位脱困与沿途清怪的移动、未知区域探索、点击交互与过图 |
| **`combat`** | `aimAt(ent)`, `attack(ent, skillKey="RMB", holdMs=80)`, `clearNearby(opts?)`, `setAutoRules(bool)`, `isAutoRulesEnabled()` | 瞄准攻击、按 Boss/传奇/稀有优先清怪与低血翻滚走位、联动自动药剂引擎 |
| **`input`** | `tap(key, holdMs=35)`, `keyDown(key)`, `keyUp(key)`, `moveMouse(sx, sy)`, `moveMouseClient(cx, cy)`, `click(sx, sy, btn="LMB", holdMs=40)`, `clickClient(cx, cy, btn, holdMs)`, `releaseAll()` | 前台门控的键鼠操作（`dryRun=true` 时仅记录日志不发送真实输入） |
| **`script`** | `setStep(text)`, `get(key, def?)`, `set(key, val)`, `clearState()`, `isDryRun()` | 在覆盖层与控制台更新当前步骤、持久化跨图剧情进度（`_state.json`） |

### 5.3 自动化测试套件

执行内置自检套件验证自动战斗引擎、脚本引擎、HTTP API 与实时游戏内存（无需启动 UI 窗口，不发送真实键鼠输入）：

```powershell
dotnet build POE2Radar.slnx
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest
```

