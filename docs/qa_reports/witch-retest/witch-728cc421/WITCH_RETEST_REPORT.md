# POE2Radar 新建女巫召唤角色（女巫 → 驱炎使 → 恶魔术士 → 电球狂热者）第一章重新开荒与六章成长验收报告

> **运行批次（Run ID）**：`witch-728cc421`  
> **一键复测命令**：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\Verify-CombatRefactor.ps1 -ReportDir docs\qa_reports\witch-retest\witch-728cc421 -Label witch-728cc421`  
> **最终退出码**：`0`（**9/9 门禁全部通过**；离线自测 Tests 01–62 **61 通过 / 0 失败 / 1 跳过（实机测试 14）**；女巫重测专项 **6/6 通过**；锐眼/空手/物理/复审回归 **0 退化**）  
> **范围与边界声明**：当前无已获准的女巫实机导入快照，本轮使用明确标记 `IsSynthetic = true` 的独立合成角色 **`witch_fresh_01`** 在隔离目录与本机隔离端口完成全链路离线验收；**未启动或控制真实 PoE2 游戏进程，未触碰 `publish/`，未执行实机内存验证，模拟通关不等同于真实角色实机通关**。

---

## 一、首屏五项核心答复

| 核心问题 | 实测结论与落盘证据 |
| :--- | :--- |
| **1. 是否使用了新女巫的数据？** | **是（明确标注为合成角色 `witch_fresh_01`）**。项目中不存在用户新女巫的实机导出快照，因此按任务书规定使用独立合成角色 `witch_fresh_01`（`ClassName="Witch"`, `IsSynthetic=true`, Lv 1 起步、未升华、无预置高阶装备与技能），绝不沿用 `publish/config/combat_profiles/_active.json` 中的 `deadeye_ranged_kite` 或旧样例 `witch_infernalist_sample`（后者原样保留兼容）。 |
| **2. 是否彻底隔离了锐眼与旧状态？** | **是（0 污染）**。在 `W1-CHARACTER-ISOLATION-RESTART` 中：旧角色 A（锐眼 `ManualLocked` + `deadeye_safe_kite.plugin.js` + 装备/天赋/第一章里程碑）与旧版无角色前缀 `_state.json` 共存于磁盘 -> 切换至新女巫 B（`witch_fresh_01`）-> **重启测试宿主** -> B 保持干净起点（0 里程碑、0 锐眼天赋、0 锐眼插件、未读取旧全局键）-> 切回 A 100% 恢复；并额外验证**两名同名同职业女巫**（`witch_fresh_01` vs `witch_fresh_02`）按 `CharacterId` 严格隔离，旧全局 `_state.json` 原样保留未删除。 |
| **3. 第一章走到了哪里？** | **离线模拟下经未裁剪 `campaign_act1.js` 从海滩 Lv 1 完整走到击败狼王杰诺尔并交付兜帽人完成第一章（`act1_completed = true`）**，且同时验证了两条路线：主线+泥穴路线（`G1_1 -> G1_town -> G1_2 贝拉 -> G1_3 吞噬兽 -> G1_15 烛火/杰诺尔 -> 交付`）与**跳过泥穴路线 B**（`a1_mud_burrow_skipped = true`、`a1_devourer_killed = false`，不误领吞噬兽奖励、不死循环回跳）。同时明确标出：离线多区域场景实际模拟覆盖 `G1_1 / G1_town / G1_2 / G1_3 / G1_4 / G1_15`（6/17 区域），其余 11 个第一章过渡/支线区域未在本次离线拓扑中逐一实例化。 |
| **4. 召唤是否真实参与了模拟伤害？** | **是（独立模拟、真实伤害、可阵亡可复活）**。完整版 `campaign_act1.js` 双通道（F6 `RunFile` 与隔离 Web `POST /api/scripts/run`）运行中，召唤物独立造成 **`MinionDamageDealt = 958`** 确认伤害（0 玩家死亡、0 重复常驻召唤、0 无效技能派发）；三场第一章 Boss 对照中召唤伤害实测：贝拉 `0 -> 96`、吞噬兽 `36 -> 176`、狼王杰诺尔 `132 -> 360`，且敌方劈砍/技能真实击杀召唤物产生 `MinionDeaths` 与 `MinionDowntimeMs`（召唤阵亡不等于角色阵亡）。 |
| **5. 还缺什么？** | ① **实机验证缺失**：真实 PoE2 客户端内女巫实时内存读取（当前装备、响骨权杖授予技能、精魂面板、灵体抓取目标识别与实机键鼠节奏）尚未实机联调；② **未覆盖区域**：第一章其余 11 个中间区域及第 2–6 章完整多区域实图跑图尚未在离线多区域拓扑中逐图构建（第 2–6 章已完成全部 8 阶段构筑配置、精魂演算、21 项奖励与转型门槛离线校验）；③ **打包发布**：按任务书禁令未执行 `dotnet publish` 与 `git commit/push`。 |

---

## 二、核心代码改动与落盘证据

| 所属模块 | 改动文件 | 关键变更 |
| :--- | :--- | :--- |
| **角色隔离与状态持久化** | [BuildModels.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/BuildEngine/BuildModels.cs), [ScriptStorage.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/ScriptStorage.cs), [CombatProfileStore.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Combat/CombatProfileStore.cs), [CombatConfigHub.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Combat/CombatConfigHub.cs), [GameAndPlayerApi.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/Api/GameAndPlayerApi.cs), [BuildApi.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/Api/BuildApi.cs) | `CharacterId/League/Mode/IsSynthetic` 稳定身份键；`_state.json` `char:<scope>:<key>` 隔离（保留旧全局键）；`_active.json` SchemaVersion 3 按角色持久化战斗/构筑/插件/手动锁与独立角色快照；`campaign_act1.js` 与 `BuildApi` 自动按角色隔离。 |
| **六章女巫驱炎使构筑与评估** | [witch_minion_leveling.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/BuildEngine/Profiles/witch_minion_leveling.json), [StatCalculator.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/BuildEngine/StatCalculator.cs), [StageResolver.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/BuildEngine/StageResolver.cs), [EquipmentEvaluator.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/BuildEngine/EquipmentEvaluator.cs), [AutoProgressionPlanner.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/Combat/AutoProgressionPlanner.cs), [CombatPowerAndBossEvaluator.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/BuildEngine/CombatPowerAndBossEvaluator.cs) | 完整 6 章 8 阶段（海滩 -> 瘟疫+精华吸取 -> 神射手瓦斯箭+爆破战矛 -> 第二章驱炎使恶魔术士 `13174` -> 第三章束缚电球型混沌狂热者 -> 第四至六章 100 永久精魂 & 24 点武器套装天赋）、22/22 官方 1.0.0 节点 ID 核验；直伤/召唤 DPS 严格分算；拦截“高法术面板但丢短杖骷髅”和“+15 精魂不足扩容”换装反例；战后诊断新增 `MinionLoss` 与 `TargetTemporarilyMissing`。 |
| **统一战斗引擎与 Web API** | [CombatModuleModels.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/Combat/CombatModuleModels.cs), [UnifiedCombatService.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Combat/UnifiedCombatService.cs), [ApiServer.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Web/ApiServer.cs) | 复用单一决策循环：常驻召唤防重复按、苦痛祭献无合法目标拒绝（0 无效派发）、空槽/未持有技能拦截、瘟疫+精华吸取同目标联动、爆破战矛+瓦斯箭落点联动、召唤交战后排安全保持不贴脸；新增 `POST /api/build/switch-character` 并打通 `/api/build/progression/plan`、`/api/build/boss-readiness` 角色隔离与召唤面板输出。 |
| **独立可致死召唤模拟器** | [IScriptRuntime.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/IScriptRuntime.cs), [StrictCombatSimulator.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Simulation/StrictCombatSimulator.cs), [MultiZoneStrictSimulator.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Simulation/MultiZoneStrictSimulator.cs) | 默认关闭（`EnableMinionPhysics = false`）不扰动旧基线；独立模拟常驻/临时召唤攻击、敌方劈砍击杀召唤与复活空窗、非己方友军防误认、零血量下限可致死、瘟疫+精华吸取(+45)与战矛+瓦斯箭(+65)物理组合、切区重建与武器卸下技能失效。 |
| **完整脚本与 9 门禁验证** | [campaign_act1.js](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js), [WitchRetestAcceptanceSuite.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Simulation/WitchRetestAcceptanceSuite.cs), [Program.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Program.cs), [ScriptSelfTest.cs](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/ScriptSelfTest.cs), [Verify-CombatRefactor.ps1](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/tools/Verify-CombatRefactor.ps1) | 零锐眼硬编码、启动日志输出角色/构筑/战斗预设来源、泥穴可跳过路线隔离（不误写 `a1_devourer_killed`）、新增 `--qa-witch-retest` + Test 62 + Gate `[8/9]`。 |

**落盘证据文件（`docs/qa_reports/witch-retest/witch-728cc421/`）**：
- [final_witch_retest.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/witch-retest/witch-728cc421/final_witch_retest.json)（W1–W6 全量结果）
- [continuous_witch_act1_journey.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/witch-retest/witch-728cc421/continuous_witch_act1_journey.json)（第一章 Lv 1 -> Lv 14 连续成长决策轨迹）
- [witch_act1_boss_before_after.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/witch-retest/witch-728cc421/witch_act1_boss_before_after.json)（贝拉 / 吞噬兽 / 狼王三场 Boss 战前后量化对照）
- [final_selftest_offline.txt](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/witch-retest/witch-728cc421/final_selftest_offline.txt)（61/61 离线自测全量日志）

---

## 三、第一章连续成长记录与每次决策收益（`witch_fresh_01`）

| 步骤 | 阶段与区域 | 等级 | `StateVersion` | 阶段切换 | 实际变更（天赋 / 装备） | 直伤 vs 召唤 DPS（前 -> 后） | 防御与决策收益说明 |
| :---: | :--- | :---: | :---: | :--- | :--- | :--- | :--- |
| **1** | 海滩起步 -> 响骨权杖 (`G1_1`) | Lv 1 | `1 -> 2` | `witch_act1_beach` | 装备：`beach_rattling_sceptre`（100 精魂 + 2 免费骷髅战士） | 直伤 `19.9 -> 19.9`<br>召唤 `0.0 -> 43.7`（上限 `0 -> 2`） | 1 级未升华无高阶装备先以开掘起步不空等；装备响骨权杖后立即解锁 2 名常驻骷髅战士。 |
| **2** | 克里费尔 -> 瘟疫+精华吸取与贝拉备战 (`G1_2`) | Lv 5 | `2 -> 3` | `witch_act1_ed_contagion` | 天赋：`witch_minion_small_1`, `witch_attr_1`（2 点）<br>装备：`a1_beira_boots` | 直伤 `33.3 -> 33.3`<br>召唤 `65.1 -> 72.1`（上限 `2`） | 取得瘟疫+精华吸取自动转型；补齐冰抗鞋后冰抗 `0% -> 35%`、EHP `124 -> 180`，战前准备评级 `MissingPrerequisites -> Risky`。 |
| **3** | 泥穴/猎场 -> 魔侍神射手+爆破战矛解锁 (`G1_3`) | Lv 8 | `3 -> 4` | `witch_act1_sniper_spear` | 天赋：`deadly_swarm` (`5777`), `emboldening_lead` (`34553`)（2 点） | 直伤 `41.5 -> 41.5`<br>召唤 `296.7 -> 404.4`（上限 `5`） | 满足敏捷 18、精魂 100 及神射手+爆破战矛门槛后解锁毒爆组合，2 点连通大点带来召唤 DPS +36.3%。 |
| **4** | 奥格姆庄园 -> 狼王杰诺尔战前配装与完整 `campaign_act1.js` 通关 (`G1_15`) | Lv 14 | `4 -> 5` | `witch_act1_sniper_spear` | 天赋：`restless_dead` (`38972`), `witch_attr_2`（2 点）<br>装备：`a1_geonor_sceptre` (+2 召唤等级), `a1_geonor_chest` + 迷雾之王 +30 永久精魂 | 直伤 `58.0 -> 58.0`<br>召唤 `677.5 -> 1172.6`（上限 `6`） | EHP `309.1 -> 629.4`（+103.6%）、冰抗 `35% -> 65%`；`StateVersion=5` 在 Hub/Web/JS/Combat 统一；未裁剪 `campaign_act1.js` 经 `RunFile` 与 Web `/api/scripts/run` 均 0 死亡通关（`MinionDamageDealt = 958`）。 |

---

## 四、第一章三场 Boss 战前后量化对照（同种子 / 同地图 / 同预算）

| Boss（区域 / Seed） | 阶段对比 | 击杀耗时 | 角色直伤 | 召唤真实伤害（攻击次数） | 联动附加伤 | 角色死亡 / 吃可躲技能 / 无效派发 | 诚实列出的未改善项 |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **腐烂贝拉**<br>(`G1_2`, Seed `53101`) | 前：Lv3 海滩法杖 (`witch_act1_beach`)<br>后：Lv5 响骨权杖+瘟疫/吸取 (`witch_act1_ed_contagion`) | `7885 ms`<br>**`4765 ms (-39.6%)`** | `428`<br>`349` | `0 (0)`<br>**`96 (4)`** | `0`<br>**`+45`** | `0 / 0 / 0`<br>`0 / 0 / 0` | `MinionDeaths (0 -> 2)`<br>`MinionDowntimeMs (0 -> 2670)`（召唤物入场承伤） |
| **吞噬兽**<br>(`G1_3`, Seed `53102`) | 前：Lv6 ED+2 战士 (`witch_act1_ed_contagion`)<br>后：Lv8 神射手+战矛+天赋 (`witch_act1_sniper_spear`) | `4620 ms`<br>**`3565 ms (-22.8%)`** | `487`<br>`351` | `36 (2)`<br>**`176 (6)`** | `+45`<br>**`+65`** | `0 / 0 / 0`<br>`0 / 0 / 0` | `MinionDeaths (2 -> 3)`（队伍扩容后受劈砍总阵亡数略增，但空窗从 `2935ms -> 1875ms` 缩短） |
| **狼王杰诺尔**<br>(`G1_15`, Seed `53103`) | 前：Lv10 中段配装 2W+1S<br>后：Lv14 备战 2W+3S+战矛瓦斯+冰抗 | `6570 ms`<br>**`5280 ms (-19.6%)`** | `653`<br>`432` | `132 (6)`<br>**`360 (10)`** | `+135`<br>`+65` | `0 / 0 / 0`<br>`0 / 0 / 0` | `MinionDeaths (3 -> 5)`（总召唤编制更大，空窗从 `4010ms -> 3285ms` 缩短） |

> **可致死与负向对照验证**：无干预静止女巫实测死亡（`HpCur = 0`，无血量下限/免伤）；无解高压 Boss 对照诚实失败并输出根因诊断；3× 重复确定性跑分逐毫秒一致（`3975ms`, `MinionDamageDealt = 248`）；保留种子 `55001` 与 `55002` 全部 0 死亡通关。

---

## 五、全量 9 门禁回归汇总与最小可复现检查清单

| 门禁 | 结果 |
| :--- | :--- |
| `[1/9]` `dotnet build POE2Radar.slnx` | **PASS**（0 警告, 0 错误） |
| `[2/9]` `--inject-failure` 负向门禁 | **PASS**（退出码 `1`，精准命中 `NEG-GATE`） |
| `[3/9]` Phase 1 严格物理与弹道套件 | **PASS** |
| `[4/9]` Act 1 战斗矩阵 + 12 配对种子 | **PASS**（0 死亡，100% 命中） |
| `[5/9]` Phase 4 全量验收与盲测 | **PASS** |
| `[6/9]` Reaudit 5 项增量修复（12/12） | **PASS** |
| `[7/9]` 5 大成长系统专项（11/11，锐眼 + 武僧空手） | **PASS** |
| `[8/9]` 女巫召唤六章成长与第一章重测专项（6/6） | **PASS**（W1–W6 全部通过） |
| `[9/9]` 全量离线自测（Tests 01–62） | **PASS**（**61 通过, 0 失败, 1 跳过**） |
