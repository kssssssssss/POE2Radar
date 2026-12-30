# Act 2 代码交接与 Act 3 剧情推进启动手册

本文档面向接手 Act 3 剧情自动化的新会话。文中记录 Act 2 正式版在 `main` 分支上的交付基线、可直接复用的底层基础设施、Act 3 角色起点与既有脚本资产，以及构建、测试与发布注意事项。

前置完整上下文可追溯至 [Act 2 研发会话](conversation://c6ca6406-a58c-4a18-a4fc-654f9cced5c9)。第二章工程排障细节、首领根因复盘与离线测试说明见 [ACT2_CAMPAIGN_LESSONS.md](ACT2_CAMPAIGN_LESSONS.md)，第一章交接记录见 [ACT1_TO_ACT2_HANDOFF.md](ACT1_TO_ACT2_HANDOFF.md)。

## 1. Act 2 交付基线（已同步至 `origin/main`）

远端分支 `https://github.com/kssssssssss/POE2Radar.git`（`main`）已包含全部 Act 2 正式版提交（自 `db0143d` 起累计 55 个提交至 `9d8fb7b`），已追踪代码文件修改数为 `0`，完成第二章全部主线、一阶段丝克玛试炼升华、Act 2 v2.0.0 正式版代码与文档收口并抵达第三章 `G3_1`（风沙沼泽）。

下表汇总从 `db0143d` 至 `HEAD` 的关键里程碑提交。

| 提交 | 交付内容 |
| --- | --- |
| `ea0e221`、`a7e3bc7` | 完成 `G2_1` 撕裂者击杀与 `G2_town` 初期阶段，新增跨章节城镇售卖回退（`ResolveFallbackSellTown`）与商队商人适配 |
| `db113ea` 至 `5d6e063` | 窄桥急弯纯追踪止步、`UiRoot[8]` 实时地面标签出口点击、禁用城镇卡死翻滚、窄道 `>= 320 ms` 稳定离散左键移动与非堆叠物品内存拾取校验 |
| `0ef1963` 至 `bfcb5e5` | 莫顿矿坑起重机出口支持、强制 `RisuCage` 到 `Risu` 解救序列、世界地图跨页平移、同跳数优先野外传送点，并将可选 `Balbala` 与 `Kabala` 置于主线出口之后 |
| `640cbb0` 至 `00957a4` | 哈拉妮复活之王 `PerennialKingHumanBoss` 与 `ObsidianStorm` 追击危险识别、第二章札卡与夏布林商人扫描、`MapTable` 沙漠地图金轮停靠点（`DesertDockPins`）匹配 |
| `fc0550e` 至 `2d1ff42` | `KethEntrance_01` 无后缀楼梯同图跨层、跨层上限提至 7 次、高阶精魂宝石自动升级、`BossTransition_Default` 识别、双首领击杀循环与 `G2_4`、`G2_5` 任务对账 |
| `0c5bb34` 至 `c971bc1` | 商队后门 `ExitTransition` 优先探测（`x=386`）、`TitanValley_Switch` 远古封印、扎尔马拉特高台无遮挡 LOS 跳过与激光地裂规避、骨坑双首领 `Ekbab & Iktab`（剔除普通 `SoulOrb`、纳管 `SoulOrbLarge` 追击预警） |
| `aca3219` | 完成第二章全主线与一阶段升华通关；交付 `CorridorNavigation.cs` 窄走廊重构（Test 83）、`AzarianArenaFixture.cs` 与 V54 40/56/35 抗过量喝药（Test 84）、`SessionTelemetryTracker.cs` 与 `ExperienceTable.cs`（Test 85）、`SekhemaTrialCatalog.cs`、`00_sekhema_trial.js` 与只读 `UiRoot[13]` Sanctum HUD（Test 86） |
| `f13adf1` | `Act2MissionCatalog.cs` 升级为 v2.0.0 与 `00_act2_mission.js` 正式化、`ModeAndMechanicRegistries.cs` 新增 `act2_formal_route`、憎恶贾曼拉 1% 锁血 `ScriptedExecutionReady` 处决移交、`InputAndUiApi.selectDialog` 精确匹配优先、`G2_town` 西北祭坛中继导航、Act 2 后半程 `CampaignProgressReconciler` 补全与 Test 82 回归测试（全量 85 通过、0 失败、1 跳过） |

工作区 `docs/qa_reports/` 目录目前包含 85 个未追踪的历史离线基准 JSON 与 TXT 报告。推进 Act 3 开发期间请勿将该目录纳入 git 提交。

## 2. Act 2 新增与加固的可复用基础设施

以下能力已在第二章完成实机与离线回归验证。开发 Act 3 时直接复用，不再退回手写像素点击、剪贴板扫包或临时脚本补丁。

1. **窄走廊导航与零翻滚恢复框架（[CorridorNavigation.cs](../src/POE2Radar.Core/Pathfinding/CorridorNavigation.cs)、[NavigatorService.cs](../src/POE2Radar.Overlay/Modules/NavigatorService.cs)、[NavigationApi.cs](../src/POE2Radar.Overlay/Scripting/Api/NavigationApi.cs)）**。
   - 内置 `PathCorridor.Build`（中轴居中与二维漏斗平滑）、`CorridorPurePursuit`（宽度与曲率调制前瞻）、走廊约束碰撞盒偏转、`WouldBlockSoleCorridor` 单通道防封、`NavigationActionFeasibilityFilter`（城镇、窄道与非战斗全面禁翻滚）及五级迟滞弧长脱困 `NavRecoveryController`。
   - Act 3 丛林遗迹窄道、神殿门洞与运河桥梁直接复用。
2. **只读试炼 HUD 与模态框分类体系（[Poe2Live.cs](../src/POE2Radar.Core/Game/Poe2Live.cs)、[Poe2Offsets.cs](../src/POE2Radar.Core/Game/Poe2Offsets.cs)、[ScriptHostContext.cs](../src/POE2Radar.Overlay/Scripting/Api/ScriptHostContext.cs)）**。
   - 严格只读解析 `UiRoot[13]`（`ReadSanctumHud`）及 `UiRoot[46]`、`UiRoot[54]`、`UiRoot[64]`、`UiRoot[67]`、`UiRoot[90]` 与 `UiRoot[92]` 模态框，暴露 `/state.sanctum`、`player.sanctum()` 与 `ui.modalKind()`。
   - 对 `SanctumTrialFailed` 与 `SanctumRelicAltar` 自动抑制误按 `Esc`，并配套 `UserInputYieldTracker` 75 ms 键鼠释放宽限窗，杜绝脚本自我触发 `[YIELD]`。
3. **只读内存会话遥测（[SessionTelemetryTracker.cs](../src/POE2Radar.Core/Domain/SessionTelemetryTracker.cs)、[ExperienceTable.cs](../src/POE2Radar.Core/Domain/ExperienceTable.cs)）**。
   - 读取 `PlayerComponent.Experience`（`+0x1E0`）并结合官方 1 至 100 级经验表，按角色隔离统计经验、300 秒滚动速率、升级 ETA、死亡边沿与在线时长，提供 `GET /api/telemetry`、`POST /api/telemetry/reset` 与 JS `player.telemetry()`。
4. **首领几何夹具、崖边视线放行与处决移交（[AzarianArenaFixture.cs](../src/POE2Radar.Core/Combat/AzarianArenaFixture.cs)、[BossSafeArenaMap.cs](../src/POE2Radar.Core/Combat/BossSafeArenaMap.cs)、[WorldModel.cs](../src/POE2Radar.Core/Domain/WorldModel.cs)、[UnifiedCombatService.cs](../src/POE2Radar.Overlay/Combat/UnifiedCombatService.cs)）**。
   - 具备四角火盆中轴夹具、46 格弹道翻滚安全闸门、高台射手硬软排斥（42 格与 50 格）、`isOpenLedgeBoss` 悬崖或深坑 LOS 跳过、V54 40/56/35 抗过量喝药策略，以及 1% 锁血 `ScriptedExecutionReady` 移交 `MissionApi.killBoss` 交互处决机制。
5. **精确对话优先与跨章节售卖回退（[InputAndUiApi.cs](../src/POE2Radar.Overlay/Scripting/Api/InputAndUiApi.cs)、[MissionApi.cs](../src/POE2Radar.Overlay/Scripting/Api/MissionApi.cs)、[CampaignProgressReconciler.cs](../src/POE2Radar.Core/Agent/CampaignProgressReconciler.cs)）**。
   - `selectDialog` 优先精确匹配避免误点含子串的长对话项；`ResolveFallbackSellTown` 在主城未解锁或缺少商人时自动回退至已解锁的前置章主城清包；`UiRoot[8]` 动态地面标签与 `ZoneFloorGraph` 多层图继续保障切图与不回头。
6. **单源试炼模式模板（[SekhemaTrialCatalog.cs](../src/POE2Radar.Core/Agent/SekhemaTrialCatalog.cs)、[BuiltInScripts.cs](../src/POE2Radar.Overlay/Scripting/BuiltInScripts.cs)）**。
   - `00_sekhema_trial.js`（v1.1.0）与 `ModeRegistry` 的 `ascendancy` 设定项已跑通一阶段升华，可供第三章混沌试炼直接沿用同类单一数据源结构。

## 3. Act 3 起点状态、既有资产与重点校准方向

1. **当前角色起点**。角色名 `哈狗大帅`，Lv 36 狱火师（Infernalist），已解锁一阶段升华天赋「忠诚地狱犬（Loyal Hellhound）」。角色已击败憎恶贾曼拉并经阿杜拉商队终幕转场进入第三章起点 `G3_1`（风沙沼泽），场内已实机确认存在 `HoodedMentorSandsweptMarsh` 与 `HealingWellG3_1`。
2. **既有旧版参考脚本**。仓库保留流程式旧脚本 [campaign_act3.js](../src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act3.js)（43 KB，906 行），涵盖 22 个第三章区域码（`G3_1`、`G3_town`、`G3_2` 至 `G3_17` 及子层 `G3_2_1`、`G3_2_2`、`G3_6_1`、`G3_6_2`）与灵魂核心、石坛、水闸拉杆关键词。不要在旧脚本上继续累加过程代码，应按 Act 1 与 Act 2 正式版规范新建 `src/POE2Radar.Core/Agent/Act3MissionCatalog.cs`，由 `BuiltInScripts.cs` 渲染注册 `00_act3_mission.js`，同时在 `CampaignProgressReconciler.cs` 补齐 `G3_*` 区域邻接图、传送点跳数规划与繁中任务标题对账。
3. **Act 3 实机重点方向**。
   - **高地神塔营地与时空传送门（`G3_town` 与 `G3_14`）**。`G3_town` 在主线推进前后会切换常规出口、通往过去线乌扎尔（`G3_14`）的时空传送门与第四章入口，营地内艾瓦、瑟维、奥斯瓦德、黑衣幽魂与多里亚尼也存在多阶段同位替换。需在实机读取 `Targetable` 与 `UiRoot[8]` 实时标签后再固化步骤条件。
   - **丛林遗迹多层地牢与机关交互**。第三章包含密集的跨层通道与机关解谜（灵魂核心拾取并嵌入 `StoneAltar` 与 `VaalGenerator`、运河 `WaterwaysLever` 顺序拉杆、浸水之城与熔岩宝库）。重点核验 `ZoneFloorGraph` 多层返程配对与 7 次无后缀跨层上限在深层迷宫中的表现。
   - **混沌试炼（Trial of Chaos，二阶段升华）**。若在第三章同步推进二阶段升华，参考 `SekhemaTrialCatalog.cs` 建立独立只读探测与单源目录，先用 `POE2Radar.Research` 确认混沌词缀选择面板与失败结算面板的 `UiRoot` 索引，再编码防误按 `Esc` 规则。
   - **第三章首领策略实机闭环**。[BossStrategy.cs](../src/POE2Radar.Core/Domain/BossStrategy.cs) 已预置 4 个第三章首领配置（`a3_silverfist` 银拳巨猿、`a3_blackjaw` 残存者黑颚、`a3_viper` 毒蛇纳普阿齐、`a3_doryani` 皇家奇术师多里亚尼）。实机遇到高危机制（例如纳普阿齐长矛方阵缩圈或多里亚尼多阶段旋转激光）时，沿用死亡黑盒取证、特效元数据识别、规则沉淀进 `WorldModel` 与 `UnifiedCombatService` 并新增离线回归测试的标准闭环。

## 4. 环境命令与交接注意事项

### 构建、测试与启动命令（Windows PowerShell 5.1，不使用 `&&` 或 `||`）

编译 Release 并执行第二章核心离线回归测试如下。

```powershell
$dn = 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe'
& $dn build src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -v minimal
& $dn build src/POE2Radar.Research/POE2Radar.Research.csproj -c Release -v minimal
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=82
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=83
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=84
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=85
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=86
```

运行全量离线测试套件如下。

```powershell
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline
```

启动覆盖层（先确认无残留 `Overlay` 进程，游戏客户端已进图）如下。

```powershell
Set-Location 'c:\Users\hpcq4\Desktop\WED3\POE2Radar\src\POE2Radar.Overlay\bin\Release\net10.0-windows'
& 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe' .\Overlay.dll --no-relaunch
```

重新打包单文件发布产物 `publish/Overlay.exe` 如下。

```powershell
$dn = 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe'
& $dn publish src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

### 交接注意事项

1. **保持 `docs/qa_reports/` 为未追踪状态**。该目录存放 85 个历史离线基准报告，提交代码时按路径显式 `git add`，避免将历史报告误提交。
2. **需要单文件发布包时重编 `publish/` 目录**。如需同步更新未纳入 git 的单文件发行目录 `publish/`，先停止旧覆盖层进程并执行上方的 `dotnet publish` 命令，更新 `publish/Overlay.exe` 及 `publish/config/scripts/` 中的 `00_act2_mission.js`（v2.0.0）与 `00_sekhema_trial.js`（v1.1.0），同时确认脚本目录无临时调试脚本。
3. **离线验证基线**。在提交 `f13adf1` 上，`POE2Radar.Overlay` 与 `POE2Radar.Research` 均为 Release 0 警告 0 错误，全量 `--selftest-offline` 为 85 通过、0 失败、1 跳过（仅 `Test 14` 为离线模式跳过项）。
