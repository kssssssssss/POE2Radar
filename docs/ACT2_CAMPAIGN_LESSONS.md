# Path of Exile 2 第二章自动化通关脚本规范与工程经验总结

本文面向维护 `POE2Radar` 剧情脚本、导航寻路、战斗引擎与只读内存层的开发者。文中说明第二章正式版（v2.0.0）脚本的单一数据源结构、阿杜拉商队交互、窄走廊导航重构、首领根因修复、丝克玛试炼升华模式、只读会话遥测、发布打包流程与实机核验方式。

关联文档如下。

- [ACT1_CAMPAIGN_LESSONS.md](ACT1_CAMPAIGN_LESSONS.md) 说明第一章正式版架构与狼王迷雾排障复盘。
- [ACT2_TO_ACT3_HANDOFF.md](ACT2_TO_ACT3_HANDOFF.md) 记录第二章交付基线与第三章交接启动步骤。
- [ARCHITECTURE.md](ARCHITECTURE.md) 说明三项目分层边界、运行时数据流与只读内存架构。
- [DEVELOPER_GUIDE.md](DEVELOPER_GUIDE.md) 说明编译打包、HTTP REST API、MCP 工具与离线模式用法。

## 1. 正式版 Act 2 脚本结构与单一数据源

旧版流程式脚本 `src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act2.js` 体积为 43 KB（1016 行），将区域分支、导航循环、战斗判断与回城逻辑混合写入 JavaScript。第二章正式版入口收敛为声明式脚本 `00_act2_mission.js`（v2.0.0），由 `src/POE2Radar.Core/Agent/Act2MissionCatalog.cs` 中的 `Act2MissionCatalog.DefaultSteps` 单一数据源生成，消除 C# 规划目录与脚本模板的配置漂移。

`src/POE2Radar.Overlay/Scripting/BuiltInScripts.cs` 通过 `Act2MissionCatalog.RenderDeclarativeScript()` 注册 `00_act2_mission.js`，脚本正文只保留 `ACT2_MISSION` 声明数组、`EnsureLoggedIn(150000)` 与 `RunMission(ACT2_MISSION, { autoPassivesInTown: true })`，同时在 `src/POE2Radar.Core/Modes/ModeAndMechanicRegistries.cs` 注册覆盖全部 19 个实机区域的 `act2_formal_route`。区域移动、沙漠地图选图、首领战、拾取、跨章节回城清包与任务对账全部下沉到底层 C# 服务（`MissionApi`、`NavigationApi`、`UnifiedCombatService`、`CampaignProgressReconciler`）。旧版 `campaign_act2.js` 仅作为离线基准与兼容性回归测试目标保留，不作为实机开荒入口。

下表列出第二章正式版覆盖的全部区域、目标动作、里程碑与实机校准要点。

| 区域代码 | 区域名称 | 关键动作与目标 | 里程碑 | 实机校准要点 |
| --- | --- | --- | --- | --- |
| `G2_1` | 瓦斯提里郊区 | `TalkTo` 札卡（`MarakethVastiriOutskirts`），`KillBoss` 撕裂者（`RathbreakerBoss`，地标 `Raiders Cliffs`），回交札卡后进 `G2_town` | `a2_outskirts_zarka`、`a2_rathbreaker`、`a2_outskirts_zarka_turnin` | 对话札卡后 `AreaTransition_Animate@G2_town` 才变为 `targetable=true` |
| `G2_town` | 阿杜拉车队 | `Passives`，可选对话黑衣幽魂、阿萨拉与芮苏，经 `MapTable` 驱动沙漠地图切换停靠点；终幕经 `HoodedMentorReveal` 与阿萨拉进入 `G3_1` | `a2_town_hooded_intro`、`a2_town_asala_walk`、`a2_town_asala_intro`、`a2_town_risu_intro`、`a2_hooded_reveal`、`a2_travel_act3` | 击败贾曼拉后经 `MissionApi.TownNpcFallbackWaypoints` 沿北侧坡道 `(386, 369)` 步行至西北沙漠祭坛 `(379, 801)` 触发 `HoodedMentorReveal`，再返回商队前段 `(578, 264)` 对话 `MarakethMatriarchCouncil` 选择 `"Travel to the Sandswept Marsh"` 与精确 `"Continue"` 进入 `G3_1` |
| `G2_10_1` | 莫顿挖石场 | 沿地标 `Mawdun Mine`（`MiningShaftCrane.tdt`）交互 `QuarryCrane_ExitPortal` 进入矿坑 | 无 | 出口实体类别为 `Object`，依赖 `UiRoot[8]` 地面标签「莫頓礦坑」识别 |
| `G2_10_2` | 莫顿矿坑 | `KillBoss` 鲁贾（`RudjaDreadEngineer`，地标 `Munitions Bunker`），开牢笼 `RisuCage`，对话 `Risu` 后经 `FoundryCrane_ExitPortal` 返回 | `a2_rudja`、`a2_risu_cage`、`a2_risu_freed` | 击杀鲁贾后必须先交互 `RisuCage` 再对话 `Risu`，任务才会推进至哈拉妮关口 |
| `G2_2` | 叛徒之路 | 主线直通哈拉妮关口（`G2_3`）；可选解封 3 处 `BossChainAnchor`（`interactAll: true`）后击杀叛徒芭芭拉（`Balbala`） | `a2_balbala_seals`、`a2_balbala`（均为可选） | 芭芭拉步骤排在 `G2_3` 出口之后避免阻塞主线，战斗排除 `BalbalaFog`，掉落「芭芭拉的巨靈之幣」（`SanctumKeyQuest`） |
| `G2_3` | 哈拉妮关口（含 `G2_3a` 与 `G2_3s`） | 初次在 `Infested Tower` 击退复活之王贾曼拉（`PerennialKingHumanBoss`）；集齐三圣物（`a2_azarian,a2_bone_pits_boss,a2_zalmarath`）后交互号角与阿萨拉开启戴斯哈路线 | `a2_halani_intro`、`a2_horn_blown` | 首次停靠 `G2_3a` 触发关口事件后回商队解锁 `G2_2`；贾曼拉压至 33% 血量时清甲虫逼退；号角步骤要求三圣物全部完成 |
| `G2_4_1` | 凯斯城 | 经 `KethEntrance_01` 进入 `G2_4_2`；可选击杀蟒蛇女王卡巴拉（`SerpentClanCasterBoss`） | `a2_kabala`（可选） | `KethEntrance_01` 是无 `@dest` 后缀的 `AreaTransition_Animate`（地面标签「樓梯」），点击后同图跨层至下层走廊；卡巴拉掉落「專精之書」加 2 点天赋 |
| `G2_4_2` | 失落之城 | 沿地标 `Buried Shrines` 与 `StairsDown` 推进至掩埋神殿（`G2_4_3`） | 无 | 同图无后缀跨层上限为 7 次，配合 `ZoneFloorGraph` 避免侧室走回头 |
| `G2_4_3` | 掩埋神殿 | `KillBoss` 阿扎里安（`ForsakenSon`，地标 `The Heart of Keth`），可选交互水之精华祭坛后返回 | `a2_azarian`、`a2_water_essence`（可选） | 战前跳过 `WaterGoddess_Fire`，战斗启用 `AzarianArenaFixture` 中轴夹具与 V54 抗过量喝药策略 |
| `G2_5_1` | 乳齿象恶地 | 沿地标 `The Bone Pits` 推进至骨坑（`G2_5_2`） | 无 | 野外直通 `G2_5_2` |
| `G2_5_2` | 骨坑 | `KillBoss` 埃克巴勃与伊克塔双首领（`Mastodon` 与 `BoneCultist_NecromancerBoss`，地标 `Blackrib Pit`），可选拾取象牙后返回 | `a2_bone_pits_boss`、`a2_mastodon_tusks`（可选） | 双首领循环在任一匹配首领血量大于 0 时保持运转，剔除普通 `SoulOrb` 防抢占 Boss 优先级 |
| `G2_6` | 泰坦之谷 | 可选交互远古誓言祭坛（`MedallionUI`），依次激活全部 3 处 `TitanValley_Switch`（`interactAll: true`），进入泰坦石窟（`G2_7`） | `a2_ancient_vows`（可选）、`a2_titan_seals` | 祭坛镶嵌卡巴拉与太阳氏族遗物可完成 `wm_quest_2` |
| `G2_7` | 泰坦石窟 | `KillBoss` 扎尔马拉特（`TitanBoss`，地标 `Dais of Reckoning`），可选交互烈焰红宝石（`FlameRuby`）后返回 | `a2_zalmarath`、`a2_flame_ruby`（可选） | 首领悬停于不可行走崖边，启用 `isOpenLedgeBoss` 跳过地形直线视线误判 |
| `G2_8` | 戴斯哈 | 可选交互遗书尸体（地标 `Forgotten Corpses`），推进至悼念之路（`G2_9_1`） | `a2_final_letter`（可选） | 吹响哈拉妮号角后在沙漠地图解锁 |
| `G2_9_1` | 悼念之路 | 沿地标 `The Spires of Deshar` 推进至戴斯哈尖塔（`G2_9_2`） | 无 | 窄桥与室外阶梯走新窄走廊导航 |
| `G2_9_2` | 戴斯哈尖塔 | 可选激活卡洛翰的姐妹祭坛（`KinarhaActivationPoint`），`KillBoss` 托古尔（`GiantSkeletonSnakeBoss`，地标 `PillarArena`）后返回 | `a2_garukhan_shrine`（可选）、`a2_tor_gul` | 祭坛提供永久 +10% 闪电抗性；零血量 `KinarhaSpawner` 按非战斗实体过滤；深坑首领启用 `isOpenLedgeBoss` |
| `G2_12`、`G2_12_1` 与 `G2_12_2` | 无畏号与无畏号先锋 | `G2_12_1` 经 `cart_walkway` 进 `G2_12_2` 或 `G2_12`；在 `G2_12|G2_12_2` 击杀憎恶贾曼拉（`PerennialKing@32`），可选拾取后执行 `SellInTown`（`returnToField: false`）或传送门回 `G2_town` | `a2_jamanra`、`a2_jamanra_loot`（可选） | 二阶段压至 1% 血量（1170 HP）时输出 `ScriptedExecutionReady`，交由 `MissionApi.killBoss` 交互 `MarakethMatriarchDreadnought` 处决击杀；不在无畏号提前置位 `a2_travel_act3` |
| `G2_13` | 丝克玛试炼大厅 | 顾问芭芭拉（`BalbalaReleased`）、圣物祭坛（`SanctumEntranceAltar`）、试炼入口（`SanctumEntranceTransition` 进入 `Sanctum_1_Foyer_1`） | 由 `00_sekhema_trial.js` 独立管理 | 于沙漠地图点击未解锁的 `G2_13` 金轮即可解锁永久传送点，荣誉耗尽后可无限重领巨灵之币 |
| `G3_1` | 风沙沼泽 | 第三章起始区域，抵达即验证第二章主线闭环 | 进图后自动回填全部 Act 2 主线里程碑 | 实机已核验场内存在 `HoodedMentorSandsweptMarsh` 与 `HealingWellG3_1` |

## 2. 阿杜拉商队、沙漠地图、动态出口与任务对账

第二章主城 `G2_town` 是移动商队，出城机制、NPC 对话与回城卖装逻辑均与第一章固定营地不同。底层修复集中在以下六个方面。

1. **沙漠地图交互与金轮停靠点识别**。在 `G2_town` 交互 `MapTable` 会打开标题为「快速移動」的 `UiRoot[23]` 界面。普通 `U` 键世界地图的 `DesertDockPins` 最多暴露 1 个停靠点，因此 `MissionApi.TryTravelViaDesertMap` 检测到普通世界地图开启时会先按 `Esc` 关闭，再前往交互 `MapTable`。点击目标区域时，算法按 340 虚拟像素半径匹配最近的可见商队金轮（`WorldMapDesertDockPin`，区域码 `G2_town`），不再回退到 `pin.SubIcon`（第二章部分图钉的 `SubIcon` 是支线首领徽记，例如 `G2_4_1` 上的卡巴拉图标）。点击前悬停 320 ms 激活提示框，点击后等待地图关闭并确认车队就位。
2. **基于 `UiRoot[8]` 的实时地面标签切图**。`G2_town` 的 `ExitTransition` 实体常保持 `targetable=false` 且静态元数据滞后为旧区域（如 `@G2_1` 或 `@G3_1`），而 `G2_10_1` 与 `G2_10_2` 的矿井起重机（`QuarryCrane_ExitPortal`、`FoundryCrane_ExitPortal`）属于 `Object` 类别。`Poe2Live.ReadGroundLabels` 从 `UiRoot[8]` 读取实时地面文字与矩形，`MissionApi.TryClickDynamicGroundLabelTransition` 过滤 `ExitTransition`、`AreaTransition` 与 `ExitPortal` 标签，并校验点击点落在客户区安全边界 `[24, width - 24]` 与 `[24, height - 24]` 内再执行点击。
3. **商队后门优先探测**。车队停靠后，`G2_town` 会同时暴露靠近 `MapTable` 的假前门 `ExitTransition`（约 `(563, 297)`）和真实后门出口（约 `(386, 344)`）。`TryTravelViaDesertMap` 将所有非远征 `ExitTransition` 按 40 格去重聚类后按 `x` 升序排列，始终优先走向 `x=386` 一侧的真实后门，消除在假前门死等标签的卡死问题。
4. **`InputAndUiApi.selectDialog` 精确匹配优先**。当 NPC 对话列表中同时存在短按钮（例如 `"Continue"`）和包含相同子串的长剧情选项时，纯子串匹配会误点长句。`selectDialog` 改为优先执行可见选项精确匹配，未命中时再回退至可见子串匹配，保证终幕向阿萨拉依次点选 `"Travel to the Sandswept Marsh"` 与 `"Continue"` 进入 `G3_1` 稳定无误。
5. **跨章节第一章主城售卖回退**。角色刚进入 `G2_1` 时 `G2_town` 尚未解锁，早期抵达 `G2_town` 时商队商人夏布林（`MarakethTrader`）与札卡（`MarakethMystic`）也可能暂不可用。`MissionApi.ResolveFallbackSellTown` 扫描 `WorldMapSnapshot.Pins` 中所有已解锁且 `pinAct <= currentAct` 的 `*_town` 节点（排除当前城镇），在当前章无可用商人时自动回退至 `G1_town` 清包出售后再返回，离线测试 82 已覆盖该路径。
6. **繁英双源进度对账扩展**。`src/POE2Radar.Core/Agent/CampaignProgressReconciler.cs` 结合 `WorldMapSnapshot`（已完成任务、活跃任务状态、已解锁传送点）、右侧实时任务追踪 `snap.Quests` 与当前区域码执行双源对账。`CampaignZoneAdjacency` 补齐 `G2_town` 星型辐射拓扑与全章区域，并覆盖第二章后半程任务直至 `G3_1`（进入 `G3_*` 自动回填 `a2_tor_gul`、`a2_jamanra` 与 `a2_travel_act3` 等全部第二章主线里程碑）。`PlanWaypointTeleport` 在城镇与野外传送点跳数相同时优先选择已解锁野外传送点（例如从 `G2_town` 前往 `G2_3` 时直传 `G2_2`）。

## 3. 窄走廊导航重构与零翻滚结构约束

第二章存在大量 5 格宽窄通道，包括 `G2_town` 商队木板坡道、`G2_10_1` 与 `G2_10_2` 矿区木桥、`G2_4_2` 与 `G2_4_3` 神殿门洞及 `G2_12_1` 车厢栈道。旧导航在窄道上出现贴墙寻路、纯追踪切内角、碰撞盒偏转把鼠标点进桥外虚空、`_dynamicBlocked` 封死唯一桥梁，以及卡死恢复乱按 `Space` 翻滚五类故障。

团队在 `src/POE2Radar.Core/Pathfinding/CorridorNavigation.cs` 重构了窄走廊导航管线，并接入 `src/POE2Radar.Overlay/Modules/NavigatorService.cs` 与 `src/POE2Radar.Overlay/Scripting/Api/NavigationApi.cs`。核心机制如下。

1. **中轴居中与二维漏斗对齐（`PathCorridor.Build`）**。`MeasureLocalHalfWidth` 沿路径切线法向测量走廊半宽（窄通道默认阈值 `DefaultNarrowHalfWidth = 3.5f`），`RecenterOnMedialAxis` 将窄道内部采样点拉回两侧墙壁中点，再由 `FunnelSmoothCorridor` 在通道门户间执行二维漏斗平滑。输出的 `CorridorNode` 列表保留可行走直线、不切桥角并附带局部半宽与累计弧长 `ArcLength`。
2. **宽度与曲率调制纯追踪（`CorridorPurePursuit.SelectLookahead`）**。前瞻距离随局部半宽和转角曲率自动缩放。5 格窄桥自动将前瞻压缩至 `<= 10.5` 格并在急弯处止步，开阔厅堂维持 `>= 20` 格推进。在 `G2_town` 与窄喉道关闭连续拖拽微抖，改用 `>= 320 ms` 稳定离散左键按住跨越坡道接缝。
3. **走廊约束碰撞盒偏转（`NavigatorService.ComputeSafeScreenPoint`）**。避开挡路 NPC、检查点或传送点碰撞盒时，系统将候选偏转屏幕坐标反投影回网格，并调用 `PathCorridor.IsPointInsideCorridor` 校验落点仍位于可行走走廊内，杜绝把点击偏转到桥外黑雾。
4. **单通道禁封与可行性过滤器（`WouldBlockSoleCorridor`、`NavigationActionFeasibilityFilter`）**。写入 `_dynamicBlocked` 前校验 `PathCorridor.WouldBlockSoleCorridor`，在窄道或会切断唯一通路的位置禁用 `NavMotionPrimitive.StampDynamicBlock`。`NavigationActionFeasibilityFilter.IsAllowed` 明确规定仅当 `IsCombatEvasion && !IsTownArea && !IsNarrowCorridor` 成立时才允许 `NavMotionPrimitive.DodgeRoll`，从架构层面禁用城镇、窄走廊及一切非战斗导航中的翻滚。
5. **迟滞弧长判定与五级脱困阶梯（`NavRecoveryController`）**。基于单调投影剩余弧长判断推进停滞。恢复态采用迟滞双阈值，进入停滞判定使用 `EnterProgressDisp = 2.0f` 与 `EnterArcGain = 2.5f`，退出恢复态要求 `ExitProgressDisp = 5.0f` 或 `ExitArcGain = 4.5f`，消除 2.2 格微幅抖动反复清零计数。脱困方向锁存 `LatchedSideSign`，按 `Tier 1 MedialRecenter`、`Tier 2 LateralSidestep`、`Tier 3 SoftReplan`、`Tier 4 BacktrackAlongCorridor`、`Tier 5 AbortUnreachable` 五级升级，`NavRecoveryActionKind` 枚举不包含 `DodgeRoll`。上述约束全部由离线测试 83 验证。

## 4. 第二章首领策略与实机根因复盘

第二章各关首领战术配置集中于 `src/POE2Radar.Core/Domain/BossStrategy.cs`，危险识别与躲避逻辑落于 `src/POE2Radar.Core/Domain/WorldModel.cs`、`src/POE2Radar.Core/Combat/BossSafeArenaMap.cs`、`src/POE2Radar.Core/Combat/AzarianArenaFixture.cs` 与 `src/POE2Radar.Overlay/Combat/UnifiedCombatService.cs`。七场关键首领战的实机根因与修复如下。

1. **撕裂者 Rathbreaker（`G2_1`，`RathbreakerBoss`，配置 `a2_rathbreaker`）**。
   - **根因**。上方与东侧不可行走高台上的鬣狗标枪手齐射可秒杀角色，落地后静止达 14.8 秒的 `HyenaCentaurSpearBallistic` 曾被持续当作飞行危险躲避导致输出跌至 `0.24%/s`，同时 36 个同帧血迹贴花触发通用特效膨胀。
   - **修复**。`UnifiedCombatService.ExtractCliffTurretKeepoutZones` 提取不可行走高台射手并按 4 格去重，输入 `BossSafeArenaMap.Build`（硬排除半径 `cliffExcludeRadius = 42f`）与 `TacticalPositioningEngine`（硬半径 `CliffHardRadiusCells = 42f`、软排斥半径 `CliffSoftRadiusCells = 50f`）。`WorldModel` 仅躲避运动中或 450 ms 内新生成标枪并关闭通用特效膨胀。配置保持 30 至 48 格中下部绕圈并启用 `PrioritizeAdds = true` 清鬣狗群。
2. **恐惧工程师鲁贾 Rudja（`G2_10_2`，`RudjaDreadEngineer@18`，配置 `a2_rudja`）**。
   - **根因**。手雷、焦油与闪光弹覆盖广，且旧版在 `HazardMarginBonus >= 7` 时触发 `Math.Clamp` 参数越界异常。击杀后未先开笼子而直接寻找芮苏会导致任务卡住。
   - **修复**。修正 `Math.Clamp` 上下界，`WorldModel` 纳管 `Rudja`、`Grenade`、`Tar` 与 `Flashbang` 危险词条并维持 22 至 44 格远程拉扯。`Act2MissionCatalog` 固化 `a2_rudja`、交互 `RisuCage`（`a2_risu_cage`）、对话 `Risu`（`a2_risu_freed`）严格三步顺序。
3. **被遗弃之子阿扎里安 Azarian（`G2_4_3`，`ForsakenSon@27`，配置 `a2_azarian`）**。
   - **根因**。战区四角 `ForsakenSonCenser` 火盆被首领扇形火浪扫中后永久点燃地面（`ForsakenSonFillGroundFire`），而 PoE2 空格翻滚实际产生约 46 格、800 ms 不可取消位移，误滚会直接落入火海。实机 20 Hz 探测证实阿扎里安重砸与扇形前摇不置位 `Actor.ActionFlags` 的 `0x0080` 位，真实前摇计时位于 `Positioned + 0x280`（`ActionDurationSec`）与 `Positioned + 0x28C`（`ActionElapsedSec`）。此外 V53 实机第 1 轮总计掉血 1032 HP 却耗光 7 口 400 HP 巨型生命药剂，过量治疗浪费 1768 HP。
   - **修复**。在 `AzarianArenaFixture.cs` 建立基于四角火盆的中轴虚拟夹具。实现墙体内缩与四角禁区（未点燃时墙内缩 15 格、角禁区 30 格，点燃后扩至墙内缩 24.5 格、角禁区 36 格，并由 `TargetVelocityTracker.UpdateAndGetAzarianLitBrazierMask` 单调锁存防 AOI 闪烁）、火线阻断检查（`ViolatesBrazierLineOfFire`，半角 `0.30 rad`）、46 格弹道翻滚安全检查（`IsBallisticRollSafe` 与 `IsInsideSafeArenaForRoll`）、纯步行躲避 `ForsakenSonFlameFan` 与 `ForsakenSonMeleeSpin`，以及中轴引怪控制（`PlanCentralRailMove`）。在 `UnifiedCombatService` 上线 V54 抗过量喝药策略（`LifeEmergencyHpPct = 40`、`LifeCombatHpPct = 56`、`LifeBurstDropPct = 35`，同步应用于 `a2_azarian`、`a2_tor_gul` 与 `a2_jamanra`），7 口药剂有效续航由约 1032 HP 提升至 2500 HP 以上。全部规则由离线测试 84 锁定。
4. **埃克巴勃与伊克塔 Ekbab & Iktab（`G2_5_2`，`BoneCultist_NecromancerBoss` 与 `Mastodon`，配置 `a2_bone_pits_boss`）**。
   - **根因**。普通召唤物 `BoneCultist_NecromancerBossSoulOrb` 名称含首领字段，曾抢占 Boss 索敌目标；`SoulOrbLarge` 持续追击并发射 10 球环形 `MastodonNecroBossBall`；双首领战若首只阵亡即结束循环会漏杀另一只；旧版 `StormcallArenaMarker` 17.5 格半径叠加余量后覆盖 95% 场地，打断怒灵召唤。
   - **修复**。`UnifiedCombatService` 从 Boss 优先级剔除普通 `SoulOrb` 并优先集火施法者伊克塔，`MissionApi.killBoss` 在任一匹配首领血量大于 0 时保持战斗。`WorldModel` 将 `SoulOrbLarge` 设为 13.0 格追击危险并以其坐标作为 10 球环状弹幕原点，将 `MeteorMarker` 调为 13.5 格、`StormcallArenaMarker` 收敛至 11.5 格，配置 22 至 36 格、850 ms 高频绕圈。
5. **巨像扎尔马拉特 Zalmarath（`G2_7`，`TitanBoss`，34800 HP，配置 `a2_zalmarath`）**。
   - **根因**。`TitanBoss` 悬停于 `Dais of Reckoning` 半圆高台外的不可行走深渊上方，导致常规 `AStarPathfinder.HasProjectileLineOfSight` 误判墙体遮挡，连续浪费 16 至 25 帧无效侧移且零施法。激光与地裂组合在窄台致死率高（实机 `inc_20261229_033748` 于距离 9.5 格受击 137 HP 阵亡）。
   - **修复**。`UnifiedCombatService` 新增 `isOpenLedgeBoss` 判定跳过跨崖 LOS 误判。`WorldModel` 纳管 `MDTitanBossLaserTarget`、`RotatingLaserShow`（10.5 格）、`TitanBossFlameWalk`（11.0 格）与 `TitanBossFissureLineEnd`（11.5 格）。配置 18 至 36 格、950 ms 紧身横移并顺清 140 HP 火焰浮灵。
6. **亵渎者托古尔 Tor Gul（`G2_9_2`，`GiantSkeletonSnakeBoss_@30`，51591 HP，配置 `a2_tor_gul`）**。
   - **根因**。巨蛇位于 `PillarArena` 不可行走中心深坑（`WALK_AT_BOSS == 0`），触发与扎尔马拉特相同的地形 LOS 误判；大范围吐息池按常规小半径建模不足以避开持续伤害。
   - **修复**。将 `GiantSkeletonSnakeBoss` 与 `GiantSnakeSkeletonBoss` 加入 `isOpenLedgeBoss` 及 `WorldModel.IsLargeGroundDegenBossMetadata`（采用 16.5 格完整大持续伤害地面半径）。`a2_tor_gul` 锁定 34 至 48 格中外交界环道 650 ms 切向绕圈，开启 `PrioritizeAdds = true` 顺清 593 HP 召唤骷髅补充血瓶充能。进场前先激活 `KinarhaActivationPoint`（永久 +10% 闪电抗性），并将零血量 `KinarhaSpawner` 归类为非战斗实体。
7. **憎恶贾曼拉 Jamanra, the Abomination（`G2_12` 与 `G2_12_2`，`PerennialKing@32`，118842 HP，配置 `a2_jamanra`）**。
   - **根因与机制**。战斗分 `DreadnoughtArena_03`（一阶段）与 `DreadnoughtArena`（二阶段）。沙尘暴阶段阿萨拉（`MarakethMatriarchDreadnought`）脚下护盾产生 `ServerResumingEffect`，旧版误将其判为敌方危险把角色滚出安全罩。二阶段包含电柱连线（`CrossLaser`）、剑桩围栏（`ObsidianSwordFencePost`，若按全两两连接构图会形成 K4 假线锁死全场地）、追踪风暴与长矛岩柱（`ObsidianStorm`、`MultiSpearRock`）。二阶段血量压至 1%（1170 HP）后锁血，需由阿萨拉执行剧情处决。
   - **修复**。`WorldModel.IsAsalaProtectiveShieldDome` 排除 `MarakethMatriarchDreadnought` 10 格内的 `ServerResumingEffect`。V73 战术收敛为 18 至 26 格近身绕背（参考半径 21 格，输出 789 DPS）。电柱连线通过翻滚无敌帧穿线；`ObsidianSwordFencePost` 按生成配对连线，消除 K4 假线封场；`ObsidianStorm` 与 `MultiSpearRock`（半径 26 格）纳入优先爆发规避。叠加狱火师一阶段升华「忠诚地狱犬（Loyal Hellhound）」20% 伤害分摊减免与 62% 基础电抗加黄玉护符动态 75% 电抗，实机 216 秒完成击杀且结束时为 100% 生命与 100% 护盾。Boss 血量进入 1% 锁血态后，战斗引擎输出 `ScriptedExecutionReady` 状态交由 `MissionApi.killBoss` 交互 `MarakethMatriarchDreadnought` 触发处决，完成第二章主线。

## 5. 丝克玛试炼升华模式与只读试炼 HUD

为打通一阶段升华闭环并在战斗中持续掌握荣誉值，团队落地了单一数据源试炼脚本与只读 Sanctum HUD 读取层。

1. **单一数据源试炼目录（`src/POE2Radar.Core/Agent/SekhemaTrialCatalog.cs`）**。`SekhemaTrialCatalog`（v1.1.0）由 `BuiltInScripts.cs` 生成内置脚本 `00_sekhema_trial.js`，统一管理以下资产。
   - 全链路实机实体与坐标常量，覆盖 `G2_2` 芭芭拉取币（`BossChainAnchor`、`Balbala`）、`G2_13` 大厅（`BalbalaReleased`、`SanctumEntranceAltar`、`SanctumEntranceTransition`）、`Sanctum_1_Foyer_1` 1920x1080 校准圣物格坐标与第 1 至 7 列试炼地图选图网格 `Floor1Columns`。
   - 六类房间纯函数分类器 `ClassifyRoomKind`（`Escape`、`Ritual`、`Hourglass`、`Chalice`、`Gauntlet`、`Boss` 与 `Unknown`）及非战斗陷阱过滤器 `IsNonCombatSanctumHazard`。后者显式保留位于 `Hazards/` 路径下但实际可击杀的 `PortalRitualCaster`，同时过滤 `HourglassLethal`、`GroundSpike`、`PortalPlatform`、`PortalRitual` 与 `BalbalaFog`。
   - 一层守关首领碎地者拉特尔凯奇（`SaltGolemBoss@22`，22098 HP，`arena_01`，策略 `a2_rattlecage`）因高火抗使纯火输出仅 107 DPS，脚本组合混沌（蔓延与灵魂吸取）、冰霜（寒霜爆）与烈焰之墙怒灵将输出提至 347 DPS，规避 `RattlecageVolcano` 并在击败后交互 `SanctumAscendancyDeviceFloor1`。
   - `ModeRegistry` 的 `ascendancy` 模式新增 `autoPlaceRelics`、`preferHonourRestoreFountains`、`retryOnHonourFailure` 与 `targetAscendancy`（默认 `"Infernalist"`）四项配置。
2. **只读 Sanctum HUD 与试炼模态框索引（`Poe2Offsets.cs`、`Poe2Live.cs`）**。所有读取只调用 `ReadProcessMemory`，实机核验的 `UiRoot` 索引如下。
   - `UiRoot[13]`（`SanctumHudPanelIndex`）由 `Poe2Live.ReadSanctumHud` 与 `ParseSanctumHudTexts` 解析繁体与英文文本，提取 `HonourCur`、`HonourMax`、`HonourPct`、`SacredWater`、`BronzeKeys`、`SilverKeys`、`GoldKeys` 与 `Afflictions`。
   - `UiRoot[46]`（`AchievementToastPanelIndex`）为非阻塞成就提示条，排除出模态框关闭扫描。
   - `UiRoot[54]`（`SanctumRelicAltarPanelIndex`）分类为 `SanctumRelicAltar`，点击调用方不触发自动按 `Esc`，避免打断圣物放入与确认。
   - `UiRoot[64]`（`AscendancySelectPanelIndex`）分类为 `AscendancySelectPanel`（升华职业选择界面）。
   - `UiRoot[67]`（`QuestRewardPanelIndex`）分类为 `QuestReward`（支持「獎勵」、「請選擇一個獎勵」与 `"Select One Reward"`）。
   - `UiRoot[90]`（`SanctumEnterPanelIndex`）分类为 `SanctumEnterPanel`（`"Enter"` 与 `"Test of Strength"`）。
   - `UiRoot[92]`（`SanctumTrialResultPanelIndex`）分类为 `SanctumTrialFailed`（`"絲克瑪試煉失敗"`）。`ScriptHostContext.DismissBlockingModalIfOpen` 对该模态框严格禁按 `Esc`，由脚本调用 `mission.respawnAtCheckpoint()` 干净返回 `G2_13` 向芭芭拉补领巨灵之币重开。
3. **接口暴露与实机结果**。`RadarApp` 在 `G2_13` 与 `Sanctum*` 区域每帧采集 `SanctumHud`，通过 `GET /state` 中的 `sanctum` 对象与 JS 接口 `player.sanctum()`、`ui.modalKind()` 暴露。实机已完成一阶段丝克玛试炼全程通关并升华狱火师（Infernalist），解锁核心天赋「忠诚地狱犬（Loyal Hellhound）」。配套 `UserInputYieldTracker` 75 ms 释放宽限窗与全部试炼逻辑由离线测试 86 覆盖。

## 6. 只读内存会话遥测与合规边界

第二章上线了纯内存驱动的会话遥测模块，不依赖日志解析或屏幕 OCR。

1. **经验表与累计经验读取**。`Poe2.PlayerComponent.Experience`（`+0x1E0`，`uint32`）经 2026-12-30 实机校验，配合 `src/POE2Radar.Core/Domain/ExperienceTable.cs` 内置的官方 1 至 100 级累计经验阈值表，通过 `ComputeProgress` 实时计算当前等级经验进度与距下一级差值。
2. **线程安全遥测追踪器（`src/POE2Radar.Core/Domain/SessionTelemetryTracker.cs`）**。
   - **死亡边沿去重**。使用三态 `PlayerLifePhase`（`Unknown`、`Alive`、`Dead`）。附着时若角色已处于死亡态（`Unknown` 到 `Dead`）不伪造死亡计数；仅在 `Alive` 到 `Dead` 边沿记录一次死亡与 `DeathEventRecord`，直至角色恢复 `Alive` 后重新布防。
   - **经验净增、惩罚与速率**。忽略瞬态零值与 `HasCharacterData=false` 采样，升级前后累计经验无缝衔接；负经验变化记入 `SessionXpLost` 而不扣减 `SessionXpGained`；同步维护会话总速率 `XpPerHour`、300 秒滚动速率 `RecentXpPerHour` 与预计升级耗时 `EtaNextLevelMinutes`。
   - **在线时长与持久化**。单帧时间步长上限钳制在 `5.0` 秒，离局（`InGame=false`）暂停计时，切换 `AreaCode` 或 `AreaHash` 清零 `CurrentAreaSeconds`。支持多角色独立统计、每 30 秒自动落盘、退出时 `SaveNow()` 原子写回以及损坏 JSON 文件容错回退。
3. **对外接口与展示**。`ApiServer` 暴露 `GET /api/telemetry`、`POST /api/telemetry/reset`（支持 `includeTotals` 参数），同时将 `telemetry` 块写入 `GET /state` 与 `GET /api/memory/snapshot`，并在 `GET /api/memory/character` 输出升级经验字段。JS 脚本通过 `player.telemetry()`、`player.experience()`、`player.xpPct()` 与 `player.stats()` 访问。Web 控制台内置中英双语遥测状态栏（`id="telemetryBar"`）与重置按钮，Direct2D 覆盖层同步渲染关键指标。离线测试 85 完成端到端验证。
4. **只读合规声明**。本章新增的全部底层读取（`ReadSanctumHud`、`ReadGroundLabels`、`PlayerComponent.Experience`、`Positioned.ActionDurationSec`、`Positioned.ActionElapsedSec` 与 `SessionTelemetryTracker`）严格遵守 [CLAUDE.md](../CLAUDE.md)，仅调用外部只读 `OpenProcess` 与 `ReadProcessMemory`，零 `WriteProcessMemory`、零内存补丁、零 DLL 注入、零函数挂钩、零封包篡改。

## 7. 固化离线回归测试与复验命令

第二章所有核心机制与实机根因已固化为五组高覆盖离线回归测试（位于 `src/POE2Radar.Overlay/Scripting/ReactiveFrameworkTests.cs` 与 `src/POE2Radar.Overlay/Scripting/ScriptSelfTest.cs`）。

| 测试编号 | 测试入口 | 覆盖范围 |
| --- | --- | --- |
| Test 82 | `ReactiveFrameworkTests.RunAll` | 反应式框架、世界地图对账、`ZoneFloorGraph` 多层拓扑、`ResolveFallbackSellTown` 跨章节主城售卖回退、Act 2 v2.0.0 单源目录与 `act2_formal_route`、Act 2 后半程双语任务对账、`selectDialog` 精确匹配与贾曼拉 1% `ScriptedExecutionReady` 正反用例 |
| Test 83 | `Test83_NarrowCorridorMedialFunnelPursuitAndRecovery` | 5 格 L 形桥中轴居中与二维漏斗平滑、宽度调制纯追踪（窄桥 `<= 10.5` 对开阔地 `>= 20`）、走廊约束碰撞盒偏转、`WouldBlockSoleCorridor`、`NavigationActionFeasibilityFilter` 禁非战斗与窄道翻滚、五级迟滞弧长脱困 |
| Test 84 | `Test84_AzarianCentralAxisFixtureAndBallisticRollFilter` | `AzarianArenaFixture` 四角禁区、火盆火线过滤、46 格弹道翻滚安全闸门、引怪回中轴、前摇横移、点燃火盆单调锁存、V54 40/56/35 抗过量喝药、`a2_tor_gul` 配置、`KinarhaSpawner` 过滤与大持续伤害半径 |
| Test 85 | `Test85_SessionTelemetryEndToEnd` | `ExperienceTable` 1 至 100 级边界、死亡边沿去重、经验惩罚与 300 秒滚动速率、在线时长暂停与 5 秒钳制、角色切换隔离与 JSON 持久化、`/api/telemetry` 与 `/api/telemetry/reset` HTTP 端到端、Web 双语栏与 JS `player.telemetry()` |
| Test 86 | `Test86_SekhemaTrialModeModalClassificationAndYieldGrace` | 试炼六类房间分类、`IsNonCombatSanctumHazard` 保留 `PortalRitualCaster`、`00_sekhema_trial.js` 与 `00_act2_mission.js` 语法校验、`UiRoot[13]` 繁英 HUD 解析、`UiRoot[54]`、`UiRoot[64]`、`UiRoot[67]`、`UiRoot[90]` 与 `UiRoot[92]` 模态框分类与 `Esc` 抑制、`ModeRegistry` 升华配置、`UserInputYieldTracker` 75 ms 宽限窗与 JS `player.sanctum()` |

在 Windows PowerShell 5.1 环境下执行以下离线构建与单项回归命令（不使用 `&&` 或 `||`）。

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

运行全量离线测试套件使用以下命令。

```powershell
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline
```

在提交 `f13adf1` 上，`POE2Radar.Overlay` 与 `POE2Radar.Research` Release 编译均为 0 警告 0 错误，全量离线测试套件 `--selftest-offline` 实测结果为 85 通过、0 失败、1 跳过（`Test 14` 为离线模式排除的实机进程检查项）。

## 8. 正式版发布打包与实机核验清单

1. **构建运行目录与单文件发布包**。先确认无旧 `Overlay` 进程残留，再在 PowerShell 5.1 下执行 Release 编译与单文件发布，确保 `publish/config/scripts/` 不含临时调试脚本，且 `00_act2_mission.js`（v2.0.0）与 `00_sekhema_trial.js`（v1.1.0）与对应 C# 目录输出一致。

```powershell
$dn = 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe'
& $dn build src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -v minimal
& $dn build src/POE2Radar.Research/POE2Radar.Research.csproj -c Release -v minimal
& $dn publish src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

2. **启动正式版程序**。客户端进入游戏场景后，直接运行 `publish\Overlay.exe`，或在 Release 输出目录执行以下命令启动覆盖层。

```powershell
Set-Location 'c:\Users\hpcq4\Desktop\WED3\POE2Radar\src\POE2Radar.Overlay\bin\Release\net10.0-windows'
& 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe' .\Overlay.dll --no-relaunch
```

随后在本地控制台 `http://localhost:7777` 选择 `00_act2_mission.js`（第二章主线）或 `00_sekhema_trial.js`（一阶段丝克玛试炼）运行。

3. **实机健康检查清单**。程序启动后依次核查以下四个本地只读接口。
   - `GET /state` 确认 `inGame=true`、`areaCode`、`areaHash`、角色坐标、`telemetry` 块以及试炼区内的 `sanctum` 对象正常刷新。
   - `GET /api/telemetry` 确认 `ok=true`，且 `characterName`、`level`、`currentXp`、`levelProgressPct`、`sessionDeaths` 与 `sessionOnlineSeconds` 持续更新。
   - `GET /api/floor-graph` 确认多层区域中 `hasFloorPartition=true`，且 `currentFloorId` 与可见传送边方向分类正确。
   - `GET /api/settings` 确认返回 HTTP 200，运行时配置与双语语言设置可读。
