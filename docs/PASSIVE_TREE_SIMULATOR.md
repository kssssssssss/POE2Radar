# POE2Radar 离线被动天赋树模拟器文档（Passive Skill Tree Simulator）

本文档详细介绍 POE2Radar 独立离线 *Path of Exile 2* 被动天赋树模拟器（`POE2Radar.Core.PassiveTree` 与 `/passive-tree`）的数据源与合规策略、模块架构、轨道坐标与弧线几何数学、PixiJS v8 WebGL 交互特性、诚实属性核算政策，以及独立离线服务（`--tree-server`）、`/api/tree/*` REST API 与 6 个 `tree_*` MCP 工具参考。

---

## 1. 数据源、许可协议与资源合规策略（Data Source, License & Asset Policy）

### 1.1 官方 PoE2 1.0.0 天赋树数据源

内置默认版本基于 Grinding Gear Games（GGG）官方发布的 PoE2 `1.0.0` 天赋树导出仓库，元信息记录于 `src/POE2Radar.Core/PassiveTree/Data/1.0.0/manifest.json`，原始数据以 GZip 压缩内嵌于程序集 `src/POE2Radar.Core/PassiveTree/Data/1.0.0/data.json.gz`：

| 属性 | 值 |
|---|---|
| 版本号（`version`） | `1.0.0` |
| 官方仓库（`source`） | `https://github.com/grindinggear/poe2-skilltree-export` |
| 提交哈希（`commit`） | `73854d1d34` |
| 发布时间（`releasedAt`） | `2026-12-11T00:09:41Z` |
| `data.json` SHA-256（`dataSha256`） | `765bcfa6f95d7361d8f0dbd820a38b32fe0a02ecf616bfbac75eba4b8e0f5966` |
| 节点总数（`nodes`） | `5,593` |
| 分组总数（`groups`） | `2,046` |
| 连线总数（`connections`） | `6,585` |

### 1.2 版权归属与 100% 离线原创渲染策略

- **GGG 数据版权归属**：被动天赋树 JSON 拓扑与词缀数据版权归 Grinding Gear Games 所有（`Passive tree JSON data © Grinding Gear Games, officially published at grindinggear/poe2-skilltree-export for community tooling`），仅用于社区工具离线解析与模拟。
- **零官方美术资源再分发**：仓库与运行产物中**不包含、不分发任何 GGG 版权图片、DDS/PNG 贴图或精灵图集**。所有天赋节点形状、外框、发光环、珠宝插槽、核心基石框、职业徽记与背景底纹均由前端以**原创程序化图形**在客户端实时绘制。
- **纯本地离线依赖**：WebGL 渲染引擎采用 MIT 许可的 **PixiJS v8.6.6**，静态打包内嵌于 `src/POE2Radar.Overlay/Web/Assets/pixi.min.js` 并经由本地 `/assets/pixi.min.js` 提供服务，无需访问任何 CDN 或外部网络，确保 **100% 离线可用**。
- **零内存读取与零键鼠输入**：`PassiveTree` 引擎、`/passive-tree`、`/api/tree/*` 及 `--tree-server` 均完全独立于游戏进程，绝不读写 PoE2 进程内存，也不向操作系统发送任何键鼠事件。

### 1.3 零重新编译升级未来游戏版本（Zero-Recompilation Patch Updates）

当未来 PoE2 发布新补丁或新赛季天赋树时，**无需重新编译**任何 C# 代码，只需按以下目录约定放置新版数据文件即可：

```text
config/passive-tree/
└── 1.1.0/
    ├── data.json          # 或 data.json.gz（两者并存时优先读取 .gz）
    └── manifest.json      # 可选；未提供时自动使用目录名作为版本号与默认轨道常数
```

可选 `manifest.json` 示例：

```json
{
  "version": "1.1.0",
  "source": "https://github.com/grindinggear/poe2-skilltree-export",
  "commit": "<commit-sha>",
  "releasedAt": "2027-03-15T00:00:00Z",
  "dataSha256": "<sha256-of-uncompressed-data.json>",
  "licenseNotice": "Passive tree JSON data © Grinding Gear Games...",
  "orbitRadii": [0, 82, 164, 334, 488, 657, 839, 250, 1076, 1320],
  "skillsPerOrbit": [1, 12, 24, 24, 72, 72, 72, 24, 72, 144]
}
```

- `PassiveTreeRepository` 每次调用 `ListVersions()` 或按新版本号调用 `GetTree(version)` 时会自动扫描外部目录 `config/passive-tree/<version>/`；同版本号的外部文件自动覆盖内嵌版本。
- 版本标识符需匹配安全正则 `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$`（防止路径穿越）。
- 代码层也可调用 `PassiveTreeRepository.RegisterExternalVersion(version, dataJson, manifest?, persistToDisk: true)` 在运行时热注册并自动以 `.gz` 持久化到磁盘。

---

## 2. 架构设计与轨道坐标/弧线数学（Architecture & Coordinate/Arc Math）

### 2.1 数据流与模块架构

```mermaid
flowchart LR
    Embedded["Embedded Data (1.0.0 data.json.gz + manifest.json)"]
    External["External Patch Dir (config/passive-tree/version/)"]
    Repo["PassiveTreeRepository (ConcurrentDictionary + Lazy Cache)"]
    Parser["OfficialTreeParser (Graph + Orbit/Arc Geometry)"]
    L10n["PassiveTreeLocalization (Markup Cleanup + ZH/EN L10n)"]
    Data["PassiveTreeData (5,593 Nodes / 2,046 Groups / 6,585 Connections)"]
    Sim["PassiveTreeSimulator (BFS Path / Allocate / Deallocate / Weapon Sets / Plan / Preset)"]
    Agg["PassiveTreeStatAggregator (52 Buckets + Honest Unimplemented Report)"]
    Ser["PassiveTreeSerializer (JSON + POE2TREE1 Share Code)"]
    Api["ApiServer (/api/tree/* + /passive-tree + /assets/pixi.min.js)"]
    Web["PassiveTreeHtml (PixiJS v8 WebGL + Spatial Grid)"]
    Mcp["mcp-server (6 tree_* Tools, 39 Total)"]

    Embedded --> Repo
    External --> Repo
    Repo --> Parser
    L10n --> Parser
    Parser --> Data
    Data --> Sim
    Data --> Agg
    Sim --> Api
    Agg --> Api
    Ser --> Api
    Data --> Api
    Api --> Web
    Api --> Mcp
```

### 2.2 八大核心模块职责

| 模块 / 文件 | 位置 | 核心类型与职责 |
|---|---|---|
| `PassiveTreeModels.cs` | `src/POE2Radar.Core/PassiveTree/` | 定义 `TreeNodeKind`（13 类节点）、`TreeVersionInfo`、`TreeConstants`（轨道半径与角度计算）、`TreeClassInfo`、`TreeAscendancyInfo`、`TreeGroup`、`TreeVariantEffect`、`TreeNode`、`TreeConnection` 与 `PassiveTreeData`（O(1) 节点/SkillId 索引与精确/前缀/包含排序的中英双语 `FindNodesByName`） |
| `PassiveTreeLocalization.cs` | `src/POE2Radar.Core/PassiveTree/` | 清理 GGG `[Glossary|Label]` 与 `<tag>{text}` 标记（`CleanStatText`）；提供职业、升华、节点类型、精选大点/基石名称及常见词缀句式的中文翻译（`TranslateStatLineZh`） |
| `OfficialTreeParser.cs` | `src/POE2Radar.Core/PassiveTree/` | 解析原始或 GZip 压缩的官方 `data.json`；建立规范无向邻接表（排序 `NeighborIds`）；由分组与轨道计算坐标并校验相对导出坐标误差；识别 13 类节点与多选分支效果（`VariantEffects`）；预计算直线/弧线连线几何 |
| `PassiveTreeRepository.cs` | `src/POE2Radar.Core/PassiveTree/` | 线程安全多版本仓库（`ConcurrentDictionary` + `Lazy<PassiveTreeData>` `ExecutionAndPublication`）；自动发现内嵌资源与外部 `config/passive-tree/<ver>/` 目录，支持运行时热注册与 GZip 落盘 |
| `PassiveTreeBuildState.cs` | `src/POE2Radar.Core/PassiveTree/` | 定义 `TreeAllocationLayer`（`Main` / `WeaponSet1` / `WeaponSet2`）、`TreeBuildSnapshot`（默认上限：常规 `123`、升华 `8`、武器套 `24`）、点数统计/路径预览/变更/校验/属性报告/构筑对比/候选规划 DTO，以及 `PassiveTreeSerializer`（JSON 与 `POE2TREE1:` 分享码，解压缩上限 4 MB） |
| `PassiveTreeStatAggregator.cs` | `src/POE2Radar.Core/PassiveTree/` | 对 `Main`、`Main ∪ WeaponSet1`、`Main ∪ WeaponSet2` 三层分别执行 52 个规范线性桶的确定性词缀汇总，解析通用属性选择与多选分支变体，并透明记录 `UnimplementedMechanics` 与拒出伪造 DPS 声明 |
| `PassiveTreeSimulator.cs` | `src/POE2Radar.Core/PassiveTree/` | 多源 BFS 最短路径（`FindShortestPath`）、分配与武器套规则（`Allocate`）、安全撤回与级联撤回（`Deallocate`）、升华/属性/分支切换、`ValidateConnectivity`、`CompareBuilds`、`PlanCandidateNodes`（单目标 + 贪心联合规划），以及官方 1.0.0 树上的 `CreateDeadeyeLevelingPreset` |
| `PassiveTreeHtml.cs` | `src/POE2Radar.Overlay/Web/` | 独立离线单页 Web 模拟器（路由 `/passive-tree`），加载本地 `/assets/pixi.min.js` 实现 PixiJS v8 WebGL 渲染、程序化 GPU 纹理缓存、空间网格视口裁剪与完整构筑编辑面板 |

### 2.3 PoE2 1.0.0 轨道坐标数学与 `< 0.1px` 精度验证

`TreeConstants` 内置针对官方 PoE2 `1.0.0` `data.json` 验证通过的 10 级轨道常数（索引 `0..9`）：

- **轨道半径（`OrbitRadii`）**：`[0, 82, 164, 334, 488, 657, 839, 250, 1076, 1320]`
- **每轨道槽位数（`SkillsPerOrbit`）**：`[1, 12, 24, 24, 72, 72, 72, 24, 72, 144]`

对于归属于分组 `group`（中心 `(group.X, group.Y)`）、轨道 `orbit`、槽位 `orbitIndex` 的节点，其角度与平面坐标按极坐标公式求得：

$$\theta = \frac{2\pi \cdot \left((\text{orbitIndex} \bmod N) + N\right) \bmod N}{N}$$

$$x = \text{group.X} + \sin(\theta) \cdot R(\text{orbit}), \quad y = \text{group.Y} - \cos(\theta) \cdot R(\text{orbit})$$

- 为兼容 PoE 历史数据中的非均匀槽位，当 `N == 16` 或 `N == 40` 时自动切换至精确非均匀角度查表（`NonUniformAngles16Rad` / `NonUniformAngles40Rad`）。
- 解析全部 5,593 个官方 PoE2 1.0.0 节点时，`OfficialTreeParser` 会同步计算 `ComputedX/ComputedY` 并与 GGG 导出的 `ExportedX/ExportedY` 比较欧氏误差（`CoordDeltaPx`）；实测全树最大坐标偏差 **`MaxCoordDeltaPx = 0.095px`（`< 0.1px`）**。存在导出坐标时直接使用 `ExportedX/ExportedY` 作为最终绘制坐标，并保留计算值与误差用于自测校验。

### 2.4 曲线弧段连线几何（Curved Arc Geometry）

`OfficialTreeParser.TryBuildArcConnection` 按三级优先级还原 PoE2 官方弧线连线：

1. **显式圆心弧（`connections[].orbit != 0` 且提供 `orbitX`/`orbitY`）**：以 `(orbitX, orbitY)` 为圆心，取圆心到两节点距离的均值 $r = (r_1 + r_2)/2$ 作为半径生成圆弧。
2. **显式轨道半径弧（`connections[].orbit != 0` 但无 `orbitX`/`orbitY`）**：在 PoE2 1.0.0 数据中，`connection.orbit` 是面向 `OrbitRadii[2..9]` 的 1 基索引（即 `GetConnectionOrbitRadius` 使用 `abs(orbit) + 1` 查表得半径 $R$）；再由两节点弦中点沿法向偏移 $\pm\sqrt{R^2 - (d/2)^2}$（符号由 `orbit > 0 ? +1 : -1` 决定）求得圆心。
3. **同组同轨道 PoB2 弧线**：若两节点满足 `GroupId > 0 && n1.GroupId == n2.GroupId && n1.Orbit == n2.Orbit && n1.Orbit > 0`，自动以 `(group.X, group.Y)` 为圆心、`OrbitRadii[orbit]` 为半径构建圆弧。
4. **最短扫角方向与兜底**：`CreateArcConnection` 计算 `startAngle = atan2(n1.Y - cy, n1.X - cx)`、`endAngle = atan2(n2.Y - cy, n2.X - cx)`，将差角归一化至 $(-\pi, \pi]$，令 `Anticlockwise = delta < 0` 确保始终绘制较短弧段。其余连线以直线段渲染；任一端点含 `HideConnection = true` 时跳过渲染；职业起点与升华起点之间的桥接线单独标记为 `IsClassToAscendancyBridge`。

---

## 3. 交互式 Web 模拟器功能（`/passive-tree`）

在浏览器中打开 `http://localhost:7779/passive-tree`（独立模式）或 `http://localhost:7777/passive-tree`（随 Overlay 运行）即可使用完整的离线被动天赋树模拟器：

### 3.1 高性能 WebGL 渲染管线

- **PixiJS v8 WebGL 引擎**：加载本地 `/assets/pixi.min.js`（PixiJS v8.6.6, MIT），由 GPU 加速绘制 5,593 个节点与 6,585 条直/弧连线。
- **程序化 GPU 纹理缓存**：按节点类型（小点、属性选择、大点、核心基石、珠宝插槽、职业起点、升华起点/小点/大点、多选分支）与分配状态（未分配、主天赋、武器套 I、武器套 II、悬停预览、搜索高亮）预生成并缓存原创程序化 GPU 纹理，避免每帧重绘矢量路径。
- **空间网格视口裁剪（`CELL = 1600`）**：将世界坐标划分为 `1600 × 1600` 空间单元格；缩放和平移时仅激活与当前可见视口相交的单元格节点与连线，保证整树缩放、拖拽与悬停路径高亮保持流畅帧率。

### 3.2 交互操作与编辑特性

| 功能 | 操作方式与行为说明 |
|---|---|
| 缩放与平移 | **鼠标滚轮**以光标为中心缩放；**按住左键拖拽**平移画布 |
| 悬停路径预览 | 鼠标悬停任意未分配节点时，实时高亮从当前已点前沿出发的最短 BFS 路径并显示所需点数 |
| 左键分配 | **左键点击**节点，按当前激活图层自动沿最短路径分配至目标节点（受连通性与点数上限校验） |
| 右键撤回 | **右键点击**已分配节点执行单点撤回；若撤回会导致下游依赖节点断链，则拒绝并提示依赖孤立节点（`DependentOrphanIds`） |
| 级联撤回 | **Shift + 右键点击**已分配节点启用 `cascade: true`，一次性撤回该节点及其全部断链下游分支 |
| 属性选择节点 | 对通用属性节点（`+5 Str / Dex / Int`）切换力量 / 敏捷 / 智慧；新分配时默认选用当前职业最高基础属性 |
| 多选分支变体 | 对 `IsMultipleChoiceVariant` 节点切换可选效果（例如锐眼升华 `42416` **投射物距离专精 / Projectile Proximity Specialisation**：分支 0 **远射 / Far Shot** vs 分支 1 **零点射击 / Point Blank**） |
| 历史与重置 | 支持客户端 **Undo / Redo / Reset** 操作栈 |
| 中英双语显示与检索 | 一键切换 **中文 / English** 界面与词缀显示；支持按中英文节点名与词缀实时搜索、高亮匹配并快速定位 |

### 3.3 武器套 I / II 分裂分配规则（Weapon Set I & II Split Allocation）

模拟器完整实现 PoE2 的主天赋树与双武器套共享/互斥分配规则（由 `PassiveTreeSimulator` 统一校验）：

- **三图层切换**：支持在 `Main`（主天赋）、`WeaponSet1`（武器套 I）、`WeaponSet2`（武器套 II）间切换当前加点图层。
- **受限节点禁入武器套**：升华节点、珠宝插槽（`JewelSocket`）、核心基石（`Keystone`）与职业起点（`ClassStart`）不可分配到武器套 I 或 II，且 BFS 路径搜索也不会借道未分配的上述受限节点。
- **互斥与无缝提升**：同一节点不可同时存在于武器套 I 与武器套 II；若对已分配在武器套 II 且直接邻接 `Main` 的节点执行武器套 I 分配（或反之），引擎自动将其干净地**提升（promote）为 `Main` 主天赋节点**。
- **共享点数预算公式**：
  $$\text{TotalNormalBudgetUsed} = \text{NormalMainUsed} + \max(\text{WeaponSet1Used},\ \text{WeaponSet2Used}) \le \text{NormalBudgetMax}$$
  同时每个武器套独立受 `WeaponSetBudgetMax` 约束（默认 `24` 点，加上已分配节点的 `WeaponPassivePointsGranted` 奖励）。
- **四路独立连通性校验**：`ValidateConnectivity` 分别从职业起点校验 `Main`、`Main ∪ WeaponSet1`、`Main ∪ WeaponSet2` 的连通性，并从升华起点独立校验已分配升华节点的连通性。

### 3.4 内置官方 1.0.0 预设：锐眼闪电箭开荒（Deadeye Lightning Arrow）

`PassiveTreeSimulator.CreateDeadeyeLevelingPreset(tree)` 在官方 PoE2 `1.0.0` 天赋树上自动构建并校验连通性的开荒预设：

- **职业与升华**：游侠（`Ranger`, `classIndex = 2`）→ 锐眼（`Deadeye`, `ascendancyId = "Ranger1"`）。
- **点数规模**：共 **`53` 点常规天赋 + `6` 点升华天赋**（100% 连通且已通过 `ValidateConnectivity` 校验）。
- **9 个核心常规大点**：`50884` 原始裂解（Primal Sundering）、`12611` 驾驭元素（Harness the Elements）、`31433` 催化（Catalysis）、`43082` 加速（Acceleration）、`28044` 灾厄降临（Coming Calamity）、`60764` 羽箭制羽（Feathered Fletching）、`35987` 模糊（Blur）、`44566` 引雷针（Lightning Rod）、`9020` 巨人杀手（Giantslayer）。
- **3 个升华大点**：`42416` 投射物距离专精（Projectile Proximity Specialisation，默认选分支 1 **零点射击 / Point Blank**）、`12033` 无尽弹药（Endless Munitions）、`30` 聚风（Gathering Winds）。

### 3.5 导入与导出（JSON 与 `POE2TREE1:` 分享码）

`PassiveTreeSerializer` 提供双向无损持久化：

- **标准 JSON**：直接序列化/反序列化 `TreeBuildSnapshot`（camelCase，含 `treeVersion`, `name`, `nameZh`, `classIndex`, `ascendancyId`, `maxNormalPoints`, `maxAscendancyPoints`, `maxWeaponSetPoints`, `allocatedNodeIds`, `weaponSet1NodeIds`, `weaponSet2NodeIds`, `attributeChoices`, `variantChoices`）。
- **紧凑分享码（`POE2TREE1:`）**：
  - 编码流程：`compactJson (UTF-8)` → `GZipStream (Optimal)` → `Base64Url`（`-`/`_`，无 `=` 填充）→ 添加前缀 `POE2TREE1:`。
  - 解码容错：`ImportShareCode` 同时兼容 `POE2TREE1:...` 分享码与以 `{` 开头的原始 JSON，并设置 `4 MB`（`4 * 1024 * 1024` 字节）解压缩上限防止恶意压缩炸弹。

---

## 4. 诚实属性核算与未实现机制透明披露（Honest Stat Evaluation & Unimplemented Mechanics Policy）

`PassiveTreeStatAggregator.Evaluate(tree, build)` 奉行**确定性聚合 + 透明披露 + 拒绝伪造 DPS** 原则：

1. **三层独立确定性汇总**：分别计算 `Main`、`WeaponSet1`（`Main ∪ WeaponSet1`）与 `WeaponSet2`（`Main ∪ WeaponSet2`）的：
   - 含职业基础三围与通用属性选择后的总属性（`TotalStrength`、`TotalDexterity`、`TotalIntelligence`）；
   - 覆盖属性、生命/魔力/护盾/精魂/回复、护甲/闪避、四抗、移速/攻速/技能速度/施法速度/投射物速度、各类增伤、暴击/命中/穿透/额外投射物、感电/印记/狂怒球/眩晕与异常门槛的 **52 个规范线性累加桶**（`AggregatedStats`）；
   - 完整保留的原始中英双语词缀列表（`RawStatsEn`、`RawStatsZh`）。
2. **显式 `UnimplementedMechanics` 透明报告**：每条无法可靠折算为简单线性加成的词缀，都会以 `UnimplementedMechanicNote(NodeId, NodeName, NodeNameZh, StatEn, StatZh, ReasonEn, ReasonZh)` 显式上报：
   - **全部核心基石（Keystone）**：因会改变底层战斗或防御公式，全部记录在未实现机制列表中，不纳入简化估算。
   - **双重透明处理的词缀**：抗性穿透（`ele_penetration_pct`）与额外投射物（`extra_projectiles`）在准确累加确定性数值的同时，也会记录至 `UnimplementedMechanics`，说明其实际收益依赖目标抗性或技能重叠机制。
   - **条件/动态/乘算词缀**：在简单线性正则之前优先识别 `lucky`、`tailwind`、`also apply to`、`for each`、`herald`、`against rare` / `against unique`、`metres` / `meters`、`scaling up`、`while `、`on kill` / `on hit` / `on skill use`、`if you`、`recently`、`taken as`、`shrine`、`more `、`less ` 等机制并逐条给出中英文原因。
   - **兜底透明原则**：任何未被确定性线性正则识别的词缀同样自动进入 `UnimplementedMechanics`，绝不静默丢弃。
3. **拒绝输出伪造 DPS 声明**：每份 `TreeStatReport` 强制携带固定策略字段：
   - `dpsPolicyEn`：`"DPS calculation is intentionally omitted for unimplemented conditional/skill/gear mechanics to avoid fabricated numbers."`
   - `dpsPolicyZh`：`"未实现复杂条件触发/技能/装备伤害机制，故意不输出伪造 DPS 数值。"`

---

## 5. 独立离线运行（`--tree-server`）、HTTP API（`/api/tree/*`）与 6 个 MCP 工具

### 5.1 独立离线服务启动方式（`--tree-server`）

无需启动 PoE2 客户端、无需管理员权限、不附加任何游戏进程即可单独启动本地天赋树模拟器服务：

```powershell
# 1. 编译解决方案（首次或更新后）
dotnet build POE2Radar.slnx

# 2. 启动独立离线被动天赋树服务（监听指定端口，如 7779）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --tree-server 7779
```

启动后在任意现代浏览器打开：

```text
http://localhost:7779/passive-tree
```

> 当完整的 `POE2Radar.Overlay` 正常运行时，同一页面与全部 `/api/tree/*` 接口也会同时挂载于默认端口 `http://localhost:7777/passive-tree`。

### 5.2 HTTP 端点总览（`/passive-tree` 与 `/api/tree/*`）

所有 `/api/tree/*` 接口均使用 UTF-8 `camelCase` JSON 与字符串枚举（如 `"Main"`, `"WeaponSet1"`, `"WeaponSet2"`），携带 `Access-Control-Allow-Origin: *`，且严格保持本地离线。

| 方法 | 路径 | 请求参数 / Body | 返回内容与说明 |
|---|---|---|---|
| `GET` | `/passive-tree` | 无 | 返回独立离线 PixiJS v8 被动天赋树模拟器单页 HTML（`PassiveTreeHtml`） |
| `GET` | `/assets/pixi.min.js` | 无 | 返回本地内嵌的 MIT 许可 PixiJS v8.6.6 脚本（零外网依赖） |
| `GET` | `/api/tree/versions` | 无 | 返回所有已发现的内嵌及外部天赋树版本列表（`TreeVersionInfo[]`）与默认版本 |
| `GET` | `/api/tree/data` | `?version=1.0.0`（可选，默认 `1.0.0`） | 返回指定版本的完整解析数据（节点、分组、直/弧连线、职业、升华、轨道常数与版本元信息） |
| `GET` | `/api/tree/preset` | `?name=deadeye_leveling&version=1.0.0`（均可选） | 返回内置预设构筑快照（默认锐眼闪电箭开荒：53 常规 + 6 升华点） |
| `POST` | `/api/tree/path` | `{ build, targetNodeId, layer?, version? }` | 计算从当前已分配前沿到 `targetNodeId` 在指定图层（`Main`/`WeaponSet1`/`WeaponSet2`）的最短 BFS 路径预览（`TreePathPreview`） |
| `POST` | `/api/tree/allocate` | `{ build, targetNodeId, layer?, defaultAttribute?, version? }` | 沿最短路径分配目标节点并校验预算与武器套规则，返回 `TreeMutationResult` |
| `POST` | `/api/tree/deallocate` | `{ build, nodeId, cascade?, version? }` | 撤回指定节点（`cascade=false` 保护断链并返回 `dependentOrphanIds`；`cascade=true` 级联撤回下游分支），返回 `TreeMutationResult` |
| `POST` | `/api/tree/evaluate` | `{ build, version? }` | 执行连通性校验、点数核算、Main / Set I / Set II 三层确定性属性汇总与 `unimplementedMechanics` 透明报告（`TreeStatReport`） |
| `POST` | `/api/tree/compare` | `{ buildA, buildB, version? }` | 对比两套构筑快照的点数变化、三层节点增删差异、属性选择变更与三层属性增减（`TreeBuildComparison`） |
| `POST` | `/api/tree/plan` | `{ build, candidateNodeIds, version? }` | 多目标候选大点规划：输出每个候选节点独立最短路径以及贪心联合分配顺序与总点数开销（`TreeCandidatePlanReport`） |
| `POST` | `/api/tree/import` | `{ code }` 或 `{ json }` 或原始分享码/JSON | 解析 `POE2TREE1:...` 分享码或原始 `TreeBuildSnapshot` JSON，返回规范化构筑快照及连通性校验结果 |
| `POST` | `/api/tree/export` | `{ build }`（或直接传 `TreeBuildSnapshot`） | 导出格式化 `json` 与紧凑 `shareCode`（`POE2TREE1:...`） |

### 5.3 MCP 工具参考（新增 6 个 `tree_*` 工具，总计 39 个 MCP 工具）

`mcp-server/index.js` 在原有 33 个工具（雷达、脚本、策略、离线仿真与 `BuildEngine`）基础上新增 6 个官方被动天赋树工具，使全部 MCP 工具数增至 **39 个**：

| 工具名 | 参数 | 对应 HTTP 接口 | 功能说明 |
|---|---|---|---|
| `tree_versions` | 无 | `GET /api/tree/versions` | 列出所有可用的内嵌与外部（`config/passive-tree/*`）官方天赋树版本及 SHA-256 元信息 |
| `tree_preset` | `name?`（默认 `deadeye_leveling`）, `version?`（默认 `1.0.0`） | `GET /api/tree/preset` | 获取官方 1.0.0 天赋树上的内置构筑预设快照（锐眼闪电箭 53 常规 + 6 升华点） |
| `tree_evaluate` | `build`（必填，`TreeBuildSnapshot` 或分享码）, `version?` | `POST /api/tree/evaluate` | 校验构筑连通性与预算，返回 Main / Set I / Set II 三层确定性属性汇总、`unimplementedMechanics` 与诚实 DPS 声明 |
| `tree_compare` | `buildA`（必填）, `buildB`（必填）, `version?` | `POST /api/tree/compare` | 对比两套构筑在 Main / WeaponSet1 / WeaponSet2 三层上的点数、节点、属性选择与数值差异 |
| `tree_plan_candidates` | `build`（必填）, `candidateNodeIds`（`string[]`，必填）, `version?` | `POST /api/tree/plan` | 评估多个目标节点的独立最短路径，并计算贪心联合加点顺序与总点数消耗 |
| `tree_simulate_path` | `build`（必填）, `targetNodeId`（必填）, `layer?`（`Main`/`WeaponSet1`/`WeaponSet2`）, `allocate?`（可选，默认预览路径或模拟分配）, `defaultAttribute?`, `version?` | `POST /api/tree/path` / `POST /api/tree/allocate` | 离线预览或模拟沿最短 BFS 路径分配目标节点，返回路径节点列表、点数开销与校验结果 |
