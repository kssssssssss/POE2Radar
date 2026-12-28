# Path of Exile 2 第一章自动化通关脚本规范与工程经验总结

本文面向维护 `POE2Radar` 剧情脚本、战斗引擎与只读内存层的开发者，说明第一章正式版脚本的单一数据源结构、发布打包与实机核验方式，并复盘从零实机通关 Act 1 抵达 Act 2（`G2_1` 瓦斯蒂里郊外）过程中定位的根因与结构化修复。

关联文档如下。

- [ACT1_BOSS_MOVES.md](ACT1_BOSS_MOVES.md)：第一章首领招式数据库、预判规则与离线刷库命令。
- [ARCHITECTURE.md](ARCHITECTURE.md)：三项目分层边界、运行时数据流与只读内存架构。
- [DEVELOPER_GUIDE.md](DEVELOPER_GUIDE.md)：编译打包、HTTP REST API、MCP 工具与离线模式用法。

## 1. 正式版 Act 1 脚本结构与单一数据源

旧版流程式脚本 `src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js` 体积超过 80 KB，把区域判定、导航循环、战斗分支、拾取与回城全部硬编码在 JavaScript 中，任何一处底层接口或界面文案变化都需要逐段改脚本。新版第一章正式入口收敛为声明式脚本 `00_act1_mission.js`（v2.0.0），由 `src/POE2Radar.Core/Agent/Act1MissionCatalog.cs` 中的 `Act1MissionCatalog.DefaultSteps` 单一数据源生成，彻底消除 C# 规划目录与 JS 脚本模板之间的配置漂移。

`src/POE2Radar.Overlay/Scripting/BuiltInScripts.cs` 通过 `Act1MissionCatalog.RenderDeclarativeScript()` 注册 `00_act1_mission.js`，脚本正文只保留 `ACT1_MISSION` 声明数组、`EnsureLoggedIn(150000)` 和 `RunMission(ACT1_MISSION, { autoPassivesInTown: true })`。导航、战斗、拾取、背包满回城、传送点直传、天赋分配与宝石铭刻全部下沉到底层 C# 服务（`MissionApi`、`NavigationApi`、`UnifiedCombatService`、`MemoryVerifiedUiOps`）。旧版 `campaign_act1.js` 仅作为离线基准与回归测试套件（`CombatRefactorAcceptanceSuite`、`WitchRetestAcceptanceSuite`）的兼容目标保留，不作为实机开荒入口。

下表列出正式版第一章任务链的关键区域、里程碑与实机校准要点。

| 区域代码 | 区域名称 | 关键动作与目标 | 里程碑 | 实机校准要点 |
| --- | --- | --- | --- | --- |
| `G1_1` | 河岸 | `KillBoss` 米勒后进城 | `a1_miller` | 标记 `oneWay: true`，离图后不回头补做 |
| `G1_town` | 皆伐营地 | `Passives`，对话乌娜、伦利、黑衣幽魂 | `a1_talk_una`、`a1_talk_renly`、`a1_renly_spikes`、`a1_travel_act2` | `a1_travel_act2` 指向 `HoodedMentorAfterIronCount` 并携带繁体选项「追尋巨獸的蹤跡」 |
| `G1_2` | 皆伐 | `KillBoss` 腐烂贝拉后进葛瑞尔林 | `a1_beira` | 冰抗奖励首领，战斗走统一远程风筝策略 |
| `G1_4` | 葛瑞尔林 | 尸树对话、去赤谷、钉桩拔除、进缠缚阴林 | `a1_corpse_tree`、`a1_hooded_freed`、`a1_grelwood_hooded_talk` | `TreeOfSoulsNailStake` 必须开启 `interactAll: true` 逐根拔完 |
| `G1_5` | 赤谷 | `KillBoss` 锈蚀之王后直接回城交任务 | `a1_rust_king` | `SellInTown` 设 `returnToField: false`，避免回城后多传一趟 |
| `G1_6` | 缠缚阴林 | 推进至永恒墓园 | 无 | 无强制首领，按已知地标直达出口 |
| `G1_7` / `G1_8` / `G1_9` | 永恒墓园、执政官陵墓、妃子之墓 | 击杀德雷文与阿西尼亚，开纪念门杀拉克兰 | `a1_draven`、`a1_asinia`、`a1_memorial_gate`、`a1_lachlann` | 两翼各配 `skipIf` 防止重复进图，杀完拉克兰直出猎场 |
| `G1_11` / `G1_12` | 猎场、弗雷索恩 | 支线仪式与迷雾之王（可选），主线直通农田 | `a1_freythorn_rituals`、`a1_king_in_mists` | `G1_12` 仪式需读 `IconComplete` 过滤已完成祭坛，首领匹配需包含 `VoodooKing` |
| `G1_13_1` / `G1_13_2` | 奥格姆农田、奥格姆村 | 击杀刽子手、解救蕾提丝、进宅第壁垒 | `a1_executioner`、`a1_leitis_freed` | 笼子实体元数据为 `TortureDevice` / `ExecutionerFemaleNPC` |
| `G1_14` | 宅第壁垒 | 推进至奥格姆庄园 | 无 | 过门与货箱交互由底层统一处理 |
| `G1_15` | 奥格姆庄园 | 跨层下电梯击杀杰诺尔，拾取后走 `MultiplexPortal` 回城 | `a1_geonor`、`a1_geonor_loot` | 杀完杰诺尔后战区无兜帽人 NPC，`a1_geonor_loot` 必须设 `optional: true` 与 `skipIf: "a1_travel_act2"` |

## 2. 只读内存架构与交互性能收敛

早期版本频繁在画面估算坐标并反复用 `Ctrl+C` 复制剪贴板解析物品，导致拾取漏检、背包满不回城、任务状态脱节且每帧内存读取开销过高。在保持纯只读外挂边界（只调用 `OpenProcess` 与 `ReadProcessMemory`，零内存写入、零进程注入、零封包篡改）的前提下，将上层判断全面迁移到结构化内存快照。

1. **降低每帧读取开销**。在 `src/POE2Radar.Core/Game/Poe2Live.cs` 缓存打开背包时的装备栏几何、HUD `UiNode` 矩形和弹窗关闭控件，并改用单次 `0x380` 批量读取物品控件结构（提交 `0392329`、`81a4143`、`7207499`）。实机进程 PID 9444 上每帧 `ReadProcessMemory` 次数从 7239 降至 734（下降 9.9 倍），单帧读取耗时从 11.64 ms 降至 1.39 ms（提速 8.4 倍）。
2. **用持久背包与角色内存替代剪贴板扫包**。`PersistentInventorySnapshot` 提供主背包占位矩阵与药剂充能，`CharacterMemorySnapshot` 提供 `ActorSkills`、`DeployedObjects`、玩家与首领 Buff 列表（提交 `4a42ab0`、`dba29ee`）。`MissionApi.VerifyBackpackActuallyFullBeforePortal` 优先读取 `PersistentInventory`，零 UI 点击即可准确确认背包已满并触发回城。
3. **建立内存校验的原子 UI 事务**。`src/POE2Radar.Overlay/Runtime/MemoryVerifiedUiOps.cs` 封装装备替换、技能栏换槽、装备技能宝石、嵌入辅助宝石与切割未铭刻宝石等复杂界面操作（提交 `6a68d40`、`dabdab9`）。实机踩出四条关键规律并固化进代码。
   - 每次物品跨容器移动后，PoE2 客户端都会重新分配物品实体的 `EntityAddress`，因此事务校验不能按旧指针追人，必须按容器槽位与元数据比对。
   - `SkillsPanel`（`G` 面板）首次打开第一帧行节点尚未就绪，需轮询等待行布局稳定后再读坐标。
   - 技能面板滚动条滑块位置位于 `UiRoot` 路径 `[50.2.0.1.2]`，必须实读滑块位置翻页，才能点到屏外召唤物的辅助宝石插槽。
   - 1600p 虚拟画布缩放公式统一为 `scale = clientHeight / 1600.0`，每次点击前实时重读窗口客户区偏移，杜绝多屏或 DPI 缩放错位。

## 3. 第一章任务推进、世界地图与繁体本地化教训

实机运行使用繁体中文客户端，暴露出多处仅凭英文经验或硬编码步骤无法覆盖的缺陷。

1. **世界地图与实时任务追踪双源对账**。`Poe2Live` 接入世界地图面板 `UiRoot[23]` 读取全部任务与传送点图钉（提交 `956bc11`），由 `src/POE2Radar.Core/Agent/CampaignProgressReconciler.cs` 根据已完成任务、活跃任务进度和已解锁传送点自动回填里程碑。在 `G1_15` 击败杰诺尔后，世界地图任务列表尚未翻页刷新时，屏幕右侧任务追踪 `ui_quest_7` 已立即变为「返回皆伐營地並和黑衣幽魂交談」。因此 `ReconcileCompletedMilestones` 同步接收实时 `snap.Quests`，在检测到该文本或进入 `G2_*` 区域时自动标记 `a1_geonor` 完成（提交 `5011ef9`）。
2. **用世界地图传送点直传替代长距离步行回跑**。`CampaignProgressReconciler.PlanWaypointTeleport` 沿着 Act 1 邻接图计算当前区域到下一个未完成强制里程碑的跳数，只要已解锁传送点能显著缩短跳数就直接走城镇或野外传送点直传（实机验证 `G1_11` 与 `G1_town` 间单次直传约 4 秒）。
3. **补全繁体客户端专有文案**。实机逐项抓出的关键繁体文本如下。
   - 乌娜分解选项为「祛魔物品」，而非简体「分解」。
   - 第一章终章任务在世界地图中标题为「奧格姆的狂狼」，完成狼王击杀后状态变为「前往東邊」。
   - 皆伐营地中可交互的战后兜帽人实体为 `HoodedMentorAfterIronCount`，进第二章的主线选项为「追尋巨獸的蹤跡」，点击后弹出瓦斯提里平原剧情页并出现「繼續」按钮。该词条在角色抵达 `G2_1` 后已补充至 `MissionApi.DefaultDialogAdvancePattern` 和 `Act1MissionCatalog`，已完成离线语法与断言验证，待新角色从零复跑实机覆盖。
4. **修正 `G1_15` 战后回城链**。旧模板在 `G1_15` 写了 `TalkTo HoodedMentor`，实机击杀杰诺尔后战区并不刷新兜帽人，只刷新掉落物与返回营地的 `MultiplexPortal`。如果把 `G1_15` 拾取写成必做里程碑，`RunMission` 在 `G1_town` 对完话后还会反传回 `G1_15`。正式版已删除不存在的 `G1_15` 兜帽人步骤，将 `a1_geonor_loot` 设为 `optional: true` 且 `skipIf: "a1_travel_act2"`，随后直接走 `MultiplexPortal` 回 `G1_town` 对话进第二章。

## 4. 导航寻路、宝箱过滤与过门防卡死

第一章室内外地图（特别是猎场、奥格姆村和奥格姆庄园三层）集中暴露了交互误识别与导航震荡问题。

1. **宝箱与货箱漏开，路牌与陶罐误点**。
   - 第一个根因是 `Poe2Live.IsBreakableProp` 先按整条路径包含 `Breakable` 或材质关键词过滤，误杀了路径中含 `Chest`、`Crate`、`Cargo`、`Box` 或 `Trunk` 的箱子；同时 `PerceptionProjection` 的城镇长椅过滤放在 `EntityCategory.Chest` 判断之前，误杀了庄园的 `Metadata/Chests/Manor/BenchChest01`。修复后按叶文件名优先放行容器类关键词，并先于装饰过滤判定 `EntityCategory.Chest`。
   - 第二个根因是补给品箱与普通宝箱带有 `/Chests/` 路径前缀，原关键词扫描未剥离前缀，而路牌（`SignpostGlyph`）和装饰陶罐（`Urn2`）又漏进了可交互列表。修复后排除 `SignpostGlyph`，在 `StandaloneContainerObjectKeywords` 中排除 `/Chests`，且所有 `InteractableKind.None` 分支统一置 `isInteractableNow = false`。实机验证一击开启 `ManorChest1`、`SuppliesChestCampaign`、`ManorChest3` 与 `MartialStrongboxLow`，零 `Urn2` 和路牌误点。
2. **门边有箱子来回拉扯、开门后回头与死胡同原地导航**。
   - 第一个根因是 `NavigatorService.IsAccidentalInteractRisk` 把通用 `Door` 当作防误点碰撞盒，同时把宝箱和掉落物的偏转矩形设得过大，角色走近门框时点击坐标被强行弹开。修复后移除通用 `Door`（仅保留任务囚车门类），将箱子与掉落物偏转框缩小至 `48x48`。
   - 第二个根因是 `MoveToInternal` 与 `moveToEntity` 各自维护一套门桥逻辑，开门后没有等待 `Terrain.Revision` 刷新并向前跨过门槛，导致角色站在门框边缘立刻回头，走进卧室墙角死胡同时路径只走到墙尖却持续循环重试。修复后统一抽取 `NavigationApi.TryHandleGateBridgeOrDeadEnd` 供两套移动共用，开门后清除 14 格内动态障碍、轮询最多 900 ms 等门与地形更新并跨过门槛，检测到部分路径停在死胡同墙尖时明确返回 `unreachable_deadend`，同时给 `moveToEntity` 补上前方动态障碍标记与 7 秒 `ANTI-CIRCLE` 看门狗。
3. **多层迷宫地标聚类与跨楼层拓扑图（`ZoneFloorGraph`）**。
   - 第一个根因是 `Poe2Live.ScanLandmarks` 原先按 `.tdt` 路径字符串直接求全局均值。奥格姆庄园一层与二层共用 `ThickWall_StairsDown_Cc_01.tdt`，两层楼梯被平均成一个落在不可通行黑雾中的假坐标 `(954.5, 2254)`，导致每层都找不到真实下层楼梯。修复后新增 `Poe2Live.ClusterLandmarkTiles`（92 格单链空间聚类），按独立空间簇分别输出每层的 `Stairs Down` 与 `Stairs Up` 真实坐标。
   - 第二个根因是缺少常驻跨楼层连接图。原先仅靠 `MissionApi` 内部临时集合 `_usedInZoneTransitions` 排重，脚本重启或由外部切层后立刻失效，实机在三层落地 `(578.5, 494.5)` 附近 `17.5` 格处即出现无方向标注的返程入口 `#734` `(561, 495)`，用户反馈跑图中甚至走回上一层。修复后在 `src/POE2Radar.Core/Agent/ZoneFloorGraph.cs` 建立 `ZoneFloorGraphTracker` 与 `ZoneFloorGraphSnapshot`，构建时按 8 格粗网格做 `O(W*H)` 连通分量划分（跨过常规室内门缝并隔离跨层大块虚空），运行时提供常数时间 `GetFloorId` 查表；由 `RadarApp` 每帧常驻观测同图传送边、自动配对往返入口（含落地后延迟刷出的返程入口并在地形修订重编号时同步重映射），为 `MissionApi` 提供最短路径 BFS、严格禁回头与同层下楼地标筛选，并通过 `world.floorGraph()` 与 `GET /api/floor-graph` 对外暴露拓扑状态。

## 5. 回城整理、构筑成长与战备门禁

1. **单趟商人出售且不顶掉野外传送门**。旧回城清包反复开关商店并再次在城里开传送门，导致野外回城门消失。重构后改为单趟 `Ctrl+Click` 批量出售可卖装备、跳过通货与任务道具，并使用城镇原有回城入口返回野外（实机验证 5 秒清理背包从 47/60 降至 15/60，背包满回城 `51/60` 与 `52/60` 两次实机闭环通过）。
2. **永久任务道具与精魂宝石分类**。实机发现任务奖励 `Gembloom Skull`（永久 +30 精魂）未被自动食用，且 `ReservationGemUncut4` 被误归类为普通 `UncutSkill`（等级 0）导致无法铭刻精魂技能。已在 `MemoryStateModels` 和 `MissionApi` 修正分类与零剪贴板自动使用流程（实机验证使用后精魂从 100 升至 130，1213 ms 铭刻 `Raging Spirits`）。
3. **戒指双槽与辅助宝石铭刻**。修复了背包戒指未识别副槽装备与技能面板滚屏遗漏屏外召唤物辅助槽的问题。
4. **禁止在 Boss 战区内触发战备同步**。`MissionApi.killBoss` 开战前的 `prepareCombat` 曾会在进入 Boss 战区后执行 12 秒面板检查，现增加 `_world.findBosses(120.0).Length == 0` 门禁，只在战区外安全点同步技能与宝石。

## 6. 首领战与狼王杰诺尔迷雾阶段根因复盘

Lv19 女巫角色（最大生命 278、最大护盾 159、冰抗 40%、7 口良质生命药剂）在杰诺尔人形阶段几乎无压力，主要阵亡集中在二阶段狼形态的迷雾阶段。连续分析四份实机死亡黑盒（`inc_20261228_010412_144_playerdeath.json`、`inc_20261228_011103_536_playerdeath.json`、`inc_20261228_011918_660_playerdeath.json`、`inc_20261228_012844_662_playerdeath.json`）后，查清六条结构性根因并全部编码进 `src/POE2Radar.Overlay/Combat/UnifiedCombatService.cs`。

1. **人形空壳实体干扰索敌**。杰诺尔变身 `BaronBossCorruptedWolfForm`（11832 血）后，一阶段 `BaronBossHumanForm` 仍以存活且可选中状态停留在场地边缘。若不剔除，优先清怪与索敌会反复朝无敌空壳施法。修复后一旦检测到活跃狼形态，立即从敌对目标集剥离人形壳并把 Boss 追踪移交至狼形态。
2. **迷雾冲锋的确定性内存预警信号**。黑盒逐帧回放显示，每次迷雾冲锋前 300 至 492 ms，迷雾外缘距圆心 `fogCenter`（`BaronBossCorruptedWolfFogDaemon`）49.3 至 51.0 格处会刷出一个 `Metadata/Effects/SleepableServerEffect`，且冲锋间隔严格服从 4.0 秒节拍（两次刷出间隔约 3966 至 4035 ms）。旧版未追踪该实体，战斗日志记录为 `haz=clear(0)`，角色从不按翻滚。修复后新增 `TrackAndSynthesizeWolfFogLunges`，实时捕捉外缘 `35..68` 格的新 `SleepableServerEffect`，沿 `Normalize(playerAtSpawn - origin)` 合成线形危险并立刻触发垂直翻滚。
3. **翻滚落点外圈截断导致垂直避让不足**。当角色位于安全圈偏外侧时，仅沿纯切线方向计算落点再向圆心截断会把垂直避让距离压缩到 8.4 格（单元测试 82 离线回放 `SleepableServerEffect #2129` 提前抓出该缺陷）。修复后加入斜向内收候选方向 `Normalize(perp + inwardDir * {0.60, 1.00})`，保证落点留在 `r <= 18.5` 安全圈内且垂直脱离冲锋线不少于 9 格。
4. **移动与施法保持期间反应滞后**。`ShouldPreemptForUrgentThreat` 原先只检查常规地面危险，导致移动按住期间要等完点击保持才能感知冲锋。加入外缘新 `SleepableServerEffect` 检查后，配合 `DispatchPreemptibleMoveClick` 的 20 ms 轮询切片，最快 20 ms 内抢占移动并转入翻滚。
5. **翻滚后 124 至 186 ms 被 `walk_escape` 打断并拉回冲锋线**。V18 与 V19 黑盒均抓到角色已按 `Space` 翻出冲锋线，但 124 至 186 ms 后因为位移超过 5 格或出现其他 `BossEffect`，`suppressPostRollWalk` 失效，引擎立刻派发 `LMB walk_escape` 打断翻滚并反向走回冲锋路径吃满伤害。修复后对已翻滚过的 `lunge.Id` 不再重复输出线形危险，并在迷雾阶段对任意 `Space` 翻滚实施 330 ms 后置移动锁（仅放行桶 1 喝药），让翻滚完整位移落地。
6. **绕圈用跑步、躲冲锋才翻滚、冲锋前窗禁施法**。
   - 在 `TryPlanWolfFogPerimeterOrbit` 中，常规绕圈严格设 `UseRoll: false` 纯跑步，仅在雾外被狼群四面卡死（`bodyBlockedOut`）时允许用翻滚脱困。
   - 在 Bucket 3 间距拉扯分支禁用迷雾内的 `emergency_roll_kite`（`useKiteRoll = ... && !wolfFogCenter.HasValue`），杜绝 V19 中被小狼触发翻滚直接滚到距圆心 55.7 格雾外的事故。
   - 利用 4.0 秒冲锋节拍，在上一次冲锋刷出后的 `3350..4450 ms` 前窗内禁止起手施法，保持纯跑状态等待下一次 `SleepableServerEffect`，消除起手 `Chaos Bolt` 动画锁死翻滚反应的问题。

实机对比结果（同一 Lv19 女巫角色，同一 `G1_15` 狼王战区）如下。

| 实机轮次 | 代码状态 | Boss 血量推进 | 耗时 | 存活状态 | `WolfFogLunge` 受击统计 | 备注 |
| --- | --- | --- | --- | --- | --- | --- |
| `geonor_v17_run1` | 09:06 旧版（无 `SleepableServerEffect` 检测） | `100%` 至 `58.6%` | 197.1 s | 阵亡 | 未归类（含于 `BossEffect` 与 `UntrackedEffect`） | 小狼吃伤 `-1021 HP` |
| `geonor_v18_run1` | 初版 `SleepableServerEffect` 检测（无 330 ms 翻滚护栏） | `100%` 至 `66.2%` | 191.1 s | 阵亡 | `x9`（`-606 HP`） | 两次 `Space` 后 124 到 155 ms 被 `walk_escape` 打断，四狼卡位 1.53 s |
| `geonor_v19_run1` | 加入斜向内收与卡位脱困（仍缺 330 ms 护栏与禁拉扯翻滚） | `100%` 至 `12%` | 281.8 s | 阵亡 | `x12`（`-964 HP`） | 撑过两轮迷雾，三轮迷雾因 `emergency_roll_kite` 滚到 `d=55.7` 及翻后 186 ms 被拉回阵亡 |
| `geonor_v20_run1`（接续 `00_act1_mission.js` 人形清场） | 完整补丁（330 ms 护栏 + 3350..4450 ms 禁施法 + 禁拉扯翻滚） | 二阶段 `47.6%` 至 `0%`（人形阶段由前序同版脚本无伤清空，剩 6/7 血瓶） | 197.6 s（二阶段） | 零死击杀 | `x3`（`-166 HP`） | 最低血线 5.4%，总吃伤 `-2584 HP`（46 次受击），结束满血满盾且余 4/7 生命药剂 |

需要客观说明两点边界。第一，`geonor_v20_run1` 接续同版 `00_act1_mission.js` 刚打完的一阶段进入二阶段，属于二阶段实机零死击杀验证，而非与 V19 完全同起点的 100% 全程对照。第二，二阶段总吃伤中狼群近战（`BaronWerewolfProwlerSummon` 与 `BaronWerewolfSummon` 合计 `-1035 HP`）与非冲锋类 `BossEffect`（`-533 HP`）仍是后续压低药瓶消耗的优化空间。

## 7. 固化回归测试与复验命令

上述 Act 1 经验已全部编码进离线测试 82（`src/POE2Radar.Overlay/Scripting/ReactiveFrameworkTests.cs`），包含以下回归断言。

- 宝箱与货箱分类、路牌与陶罐排除、世界地图传送点规划、门对象防偏转与 `PersistentInventory` 满包判定。
- 多层地标 `Poe2Live.ClusterLandmarkTiles` 92 格空间聚类与 `ZoneFloorGraph` 四层庄园拓扑（延迟刷出返程入口 `#734` 拦截、`excludeIds` 尊重、近距检查点复活不覆盖已配对边、双向配对对称守卫、地形修订重编号与缩减至 `-1` 重映射、同区 `@G1_15` Portal 分类、`ExitZone` 始终拦截与备选同层下楼地标回退）。
- 狼王迷雾 `SleepableServerEffect #2129` 实机回放、已翻滚冲锋不再重复派发 `walk_escape` 与 4.0 秒冲锋前窗禁施法。
- 实时 UI 任务「返回皆伐營地並和黑衣幽魂交談」里程碑对账，以及 `Act1MissionCatalog.RenderDeclarativeScript()` 正式脚本语法与关键步骤校验。

使用以下命令在纯离线环境复验构建与回归测试（PowerShell 5.1）。

```powershell
$dn = 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe'
& $dn build src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -v minimal
& $dn build src/POE2Radar.Research/POE2Radar.Research.csproj -c Release -v minimal
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=82
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline --filter=81
```

运行全量离线测试套件使用以下命令。

```powershell
& $dn 'src\POE2Radar.Overlay\bin\Release\net10.0-windows\Overlay.dll' --selftest-offline
```

在提交 `5011ef9` 的独立干净 worktree 上，`POE2Radar.Overlay` 与 `POE2Radar.Research` 均为 0 警告 0 错误，全量离线测试为 75 通过、6 失败、1 跳过（`Test 14` 为离线模式跳过项；`Test 59` 因 `publish/` 未纳入 git 在干净 worktree 缺 `publish/config/scripts/campaign_act1.js`；`Test 76`、`Test 78` 与 `Test 57`、`Test 60`、`Test 74` 属于既有或非迷雾模拟路径失败项，未作为本次全部绿灯宣称）。


## 8. 正式版发布打包与实机核验清单

1. **构建运行目录与单文件发布包**。确认旧 `Overlay` 进程已退出，依次执行 Release 编译与单文件发布，保持 `publish/config/scripts/` 无临时调试脚本，并核对 `00_act1_mission.js` 与 `Act1MissionCatalog.RenderDeclarativeScript()` 一致。

```powershell
$dn = 'C:\Users\hpcq4\AppData\Local\POE2Radar.Build\dotnet-10.0.405\dotnet.exe'
& $dn build src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -v minimal
& $dn build src/POE2Radar.Research/POE2Radar.Research.csproj -c Release -v minimal
& $dn publish src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

2. **启动正式版程序**。进入游戏场景后，运行 `publish/Overlay.exe` 或 `dotnet .\Overlay.dll --no-relaunch`，在 Web 控制台 `http://localhost:7777` 选择或直接按 `F6` 启动 `00_act1_mission.js`（v2.0.0）。
3. **实机健康检查**。启动后按顺序抽检以下本地只读接口，确认内存快照与多层拓扑全部就绪。
   - `GET /state` 确认 `inGame=true` 且当前 `areaCode`、`areaHash` 与角色坐标正常刷新。
   - `GET /landmarks` 确认多层地图下楼地标按空间簇独立输出，未坍缩到黑雾假坐标。
   - `GET /api/floor-graph` 确认 `hasFloorPartition=true` 且当前楼层 `currentFloorId` 与可见传送边方向分类正确。
   - `GET /api/memory/worldmap` 与 `GET /api/ops/state` 确认世界地图任务图钉、持久背包与零剪贴板界面事务状态可读。
