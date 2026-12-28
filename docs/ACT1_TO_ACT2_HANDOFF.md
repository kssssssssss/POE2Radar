# Act 1 代码交接与 Act 2 剧情推进启动手册

本文档面向接手 Act 2 剧情自动化的新会话，记录 Act 1 正式版在 `origin/main` 上的已交付基线、可直接复用的底层基础设施、Act 2 既有资产与差异点，以及运行与验证规范。

前置完整上下文可追溯至 [Act 1 研发会话](conversation://6f43f4c2-45d5-4319-915f-748ec4de0792)，Act 1 工程排障与实机教训见 [ACT1_CAMPAIGN_LESSONS.md](ACT1_CAMPAIGN_LESSONS.md)。

## 1. Act 1 交付基线（已同步至 `origin/main`）

远端分支 `https://github.com/kssssssssss/POE2Radar.git`（`main`）已包含全部 Act 1 正式版提交，已追踪代码文件修改数为 `0`。

| 提交 | 交付内容 |
|---|---|
| `5011ef9` | 狼王杰诺尔迷雾冲锋躲避、Act 1 实机击杀通关进入 `G2_1` 瓦斯蒂里郊外、回城清包与过门死胡同修复 |
| `38b68db` | `00_act1_mission.js`（v2.0.0）收口至 `Act1MissionCatalog.DefaultSteps` 单一数据源并沉淀 `ACT1_CAMPAIGN_LESSONS.md` |
| `fd8e8fe` | 新增 `ZoneFloorGraph` 多层楼层连通分量与传送边拓扑图，修复 `Poe2Live.ScanLandmarks` 92 格空间聚类 |
| `40cf0cf` | 加固 `ZoneFloorGraph` 返程配对、地形修订重映射、去重 `MissionApi` 入口分类器 |
| `ba73298` / `fae4d9b` | 收口近距检查点复活保护、死亡/重生清理 `_usedInZoneTransitions`、默认 `F6` 指向 `00_act1_mission.js` 并统一全仓库文档 |
| `c874c74` | 合入首领危险感知与战斗增强（`(0,0)` 帧过滤、`ServerResumingEffect` 21.5 格判定、迷雾之王血池保留、刽子手与狼王策略调优、窗口边界输入保护与回归测试） |

工作区中 `docs/qa_reports/` 下保留了 78 个早期离线基准 JSON/TXT 报告（未追踪），Act 2 开发期间不要将其纳入提交。

## 2. Act 2 可直接复用的底层基础设施

以下能力已完成架构收敛与实机/离线验证，Act 2 直接复用，不要重复造轮子或退回剪贴板与盲等方案。

1. **纯只读内存层（[Poe2Live.cs](../src/POE2Radar.Core/Game/Poe2Live.cs)、[MemoryStateModels.cs](../src/POE2Radar.Core/Game/MemoryStateModels.cs)）**。
   - 严格遵守 [CLAUDE.md](../CLAUDE.md) 约束：只允许外部 `OpenProcess` 与 `ReadProcessMemory`，禁止内存写入、注入、Hook 与封包篡改。
   - 已具备 `PersistentInventorySnapshot`（12x5 背包占位、装备栏、药剂充能）、`CharacterMemorySnapshot`（属性、Buff、`ActorSkills`、`DeployedObjects`、任务与传送点位图）、`WorldMapSnapshot`（`UiRoot[23]` 世界地图任务与传送点图钉），以及 `ClusterLandmarkTiles`（92 格空间聚类，自动拆分多层同名 `.tdt` 地标）。
   - 对外只读接口为 `GET /state`、`/entities`、`/landmarks`、`/api/memory/snapshot`、`/api/memory/inventory`、`/api/memory/character`、`/api/memory/worldmap`。
2. **跨楼层拓扑图（[ZoneFloorGraph.cs](../src/POE2Radar.Core/Agent/ZoneFloorGraph.cs)）**。
   - 由 `RadarApp` 按 `AreaHash` 每帧常驻观测，自动划分同图不连通楼层、配对往返楼梯与电梯、在地形修订时重映射楼层号，并为 `MissionApi` 提供最短路径 BFS 与严格禁回头保护。
   - 对外提供 `GET /api/floor-graph` 与 JS 接口 `world.floorGraph(goalX?, goalY?)`。Act 2 多层室内地图（如 `G2_10_2` 莫顿矿井、`G2_4_3` 埋葬神殿、`G2_9_2` 戴沙尔尖塔、`G2_12_1` 无畏号）可直接受益。
3. **零剪贴板原子界面事务（[MemoryVerifiedUiOps.cs](../src/POE2Radar.Overlay/Runtime/MemoryVerifiedUiOps.cs)）**。
   - 统一封装换装、技能栏换槽、装备技能宝石、嵌入辅助宝石、切割未铭刻宝石（含精魂宝石 `ReservationGemUncut*`）与 1600p 虚拟画布缩放。接口为 `/api/ops/*`。
4. **统一战斗与自动化门禁（[UnifiedCombatService.cs](../src/POE2Radar.Overlay/Combat/UnifiedCombatService.cs)、[WorldModel.cs](../src/POE2Radar.Core/Domain/WorldModel.cs)）**。
   - 支持 6 组可勾选自动化选项（`/api/combat/automation`）：满包自动回城售卖/分解、自动开箱与货箱、自动分配天赋、自动切割并装备技能与辅助宝石、自动食用永久任务奖励、白名单/黑名单拾取。
   - Boss 战具备 `BossStrategyRegistry`、`BossMovePredictor`、`TargetVelocityTracker` 与死亡黑盒录制（`FlightRecorder`）。
5. **声明式剧情引擎与任务对账（[MissionApi.cs](../src/POE2Radar.Overlay/Scripting/Api/MissionApi.cs)、[CampaignProgressReconciler.cs](../src/POE2Radar.Core/Agent/CampaignProgressReconciler.cs)）**。
   - Act 1 正式模板见 [Act1MissionCatalog.cs](../src/POE2Radar.Core/Agent/Act1MissionCatalog.cs) 与 [BuiltInScripts.cs](../src/POE2Radar.Overlay/Scripting/BuiltInScripts.cs)。

## 3. Act 2 起点、既有资产与关键差异

1. **当前角色进度**。Act 1 五个主线任务已全部完成，角色已推进至 Act 2 起点 `G2_1`（瓦斯蒂里郊外）。
2. **既有旧版参考脚本**。仓库内已有流程式旧脚本 [campaign_act2.js](../src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act2.js)（43 KB，1026 行），包含 Act 2 完整区域码与主线路由（依次经过 `G2_1`、`G2_town` 阿杜拉商队、`G2_10_1` 与 `G2_10_2` 莫顿矿井、`G2_2` 叛徒通道、`G2_3` 哈拉尼之门、`G2_4_1` 至 `G2_4_3` 凯斯与埋葬神殿、`G2_5_1` 与 `G2_5_2` 乳齿象荒原与骨坑、`G2_6` 与 `G2_7` 泰坦之谷与洞窟、`G2_8` 与 `G2_9_1` 至 `G2_9_2` 戴沙尔与尖塔、`G2_12_1` 至 `G2_12_2` 无畏号与憎恶贾曼拉）。不要直接堆砌该旧脚本，应按 Act 1 正式版架构新建单一数据源 `Act2MissionCatalog.cs` 并生成声明式 `00_act2_mission.js`。
3. **Act 2 特有机制（实机需重点校准）**。
   - **阿杜拉商队与沙漠地图选图（`G2_town` 与 `DesertMap`）**。Act 2 主城是移动商队，前往野外多通过商队上的沙漠地图交互选定目的地，随后商队停靠再从车队出口出城。需要实机探测 `DesertMap` UI 节点与 `WorldMapSnapshot` 在 Act 2 下的真实内存结构，将其沉淀为底层能力而非硬编码像素点击。
   - **繁体中文客户端文案**。客户端界面为繁体中文，所有 NPC 对话选项（如阿萨拉、札卡、尚布林、莉苏、兜帽人）、任务标题、永久奖励道具与吹响号角触发文案必须从实机内存快照核实后再写入 `Act2MissionCatalog` 与 `CampaignProgressReconciler`。
   - **扩展任务对账与区域邻接图**。[CampaignProgressReconciler.cs](../src/POE2Radar.Core/Agent/CampaignProgressReconciler.cs) 目前仅内置 `Act1ZoneAdjacency` 与 Act 1 任务映射表，需扩展 `G2_*` 邻接图、商队传送点规划与 Act 2 繁中任务标题与状态对账。
   - **Act 2 首领策略与黑盒闭环**。遇到卡关首领（如摧寨魔、鲁贾、巴尔巴拉、阿扎里安、扎尔马拉特、托古尔、憎恶贾曼拉）时，按 Act 1 狼王流程读取 `FlightRecorder` 死亡黑盒与内存特效实体，把确定性躲避规则沉淀到 `WorldModel`、`BossStrategyRegistry` 与 `UnifiedCombatService`，并补齐离线回归测试。

## 4. 环境命令与交接遗留项

### 环境与构建命令（Windows PowerShell 5.1，不使用 `&&` 或 `||`）

```powershell
$dn = 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe'
& $dn build src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -v minimal
& $dn build src/POE2Radar.Research/POE2Radar.Research.csproj -c Release -v minimal
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=82
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=81
```

启动覆盖层（先确认无残留 `Overlay` 进程，游戏客户端已进入场景）：

```powershell
Set-Location 'c:\Users\hpcq4\Desktop\WED3\POE2Radar\src\POE2Radar.Overlay\bin\Release\net10.0-windows'
& 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe' .\Overlay.dll --no-relaunch
```

### 从 Act 1 结转的已知遗留项

1. **多层步行穿越实机验证**。`ZoneFloorGraph` 已在实机 `G1_15` 验证楼层划分与 2 处真实 `Stairs Down` 地标聚类，完整跨层步行学习边（`arrivals` 与 `traversed=true`）及实机 JS 调用 `world.floorGraph()` 可在 Act 2 多层地牢实机跑图中顺带验证。
2. **既有离线测试基线**。离线测试 82、81、80、79、62、58、03 均在最新提交 `c874c74` 上绿灯通过；测试 74、76、78 为历史基线失败项（测试 76、78 因 3 级未铭刻宝石优先级调整，测试 74 因远程风筝距离阈值），如需清理可单独排期。
3. **发布包重打包时机**。`publish/Overlay.exe` 在 `ba73298` 后已重编（`publish/config/scripts/` 无临时脚本），合入 `c874c74` 后尚未再次执行 `dotnet publish`，可在 Act 2 首轮改动稳定后按 [ACT1_CAMPAIGN_LESSONS.md](ACT1_CAMPAIGN_LESSONS.md) 第 8 节命令统一打包。
