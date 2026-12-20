# POE2Radar 角色成长与构筑联动体系（Build Progression）开发与离线验收报告

> **运行批次（Run ID）**：`growth-dc04ed211b3a43fe9747a6aa5d6b8c32`  
> **验收命令**：`.\tools\Verify-CombatRefactor.ps1 -ReportDir docs\qa_reports\build-progression\growth-dc04ed211b3a43fe9747a6aa5d6b8c32 -Label growth-dc04ed211b3a43fe9747a6aa5d6b8c32`  
> **最终退出码**：`0`（**8/8 门禁全部通过**；离线自测 **60 通过 / 0 失败 / 1 跳过（实机测试 14 离线隔离）**；成长专项 **11/11 通过**）  
> **范围声明**：本次交付**全部为离线仿真与自动化验收**，**未启动真实 Path of Exile 2 客户端、未连接运行中 Radar、未修改 `publish/`、未执行实机内存读写/自动加点/换装验证**。

---

## 一、首屏验收结论表（5 项核心摘要）

| 验收维度 | 状态与结论 |
| :--- | :--- |
| **1. 五大系统完成度** | **全部完成（5/5 系统 + 跨流派验证）**：动态阶段与门槛规划（A）、技能联动与物理组合模拟（B）、正式 1.0.0 天赋树预算规划与安全应用（C）、装备合法性校验与 2 件互锁组合换装（D）、9 维战力评估 / Boss 战前准备 / 8 类战后根因诊断（E），均已接入现有 `UnifiedCombatService` / `CombatConfigHub` / `BuildApi` / `ApiServer` / `campaign_act1.js` 单一路径，未创建第二套引擎。 |
| **2. 核心入口与改动文件** | `POE2Radar.Core`：`BuildModels.cs`、`StageResolver.cs`、`StatCalculator.cs`、`RequirementChecker.cs`、`PassiveTreeEngine.cs`、`EquipmentEvaluator.cs`、`CombatPowerAndBossEvaluator.cs`、`AutoProgressionPlanner.cs`、`CombatModuleModels.cs`、`deadeye_leveling.json`、`monk_hollow_palm_cold.json`。<br>`POE2Radar.Overlay`：`UnifiedCombatService.cs`、`StrictCombatSimulator.cs`、`CombatConfigHub.cs`、`CombatApi.cs`、`BuildApi.cs`、`ApiServer.cs`、`CombatHtml.cs`、`campaign_act1.js`、`BuildProgressionAcceptanceSuite.cs`、`Program.cs`、`ScriptSelfTest.cs`、`tools/Verify-CombatRefactor.ps1`。 |
| **3. 落盘验证证据** | - 重构前冻结基线：[baseline-pre-growth](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/build-progression/baseline-pre-growth)<br>- 成长专项 11 项 JSON：[final_build_progression.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/build-progression/growth-dc04ed211b3a43fe9747a6aa5d6b8c32/final_build_progression.json)<br>- 第一章连续成长轨迹 JSON：[continuous_act1_growth_log.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/build-progression/growth-dc04ed211b3a43fe9747a6aa5d6b8c32/continuous_act1_growth_log.json)<br>- 全量离线自测日志（Tests 01–61）：[final_selftest_offline.txt](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/build-progression/growth-dc04ed211b3a43fe9747a6aa5d6b8c32/final_selftest_offline.txt)<br>- 既有回归证据：`final_phase1_physics.json`、`final_act1_combat_bench.json`、`final_phase4_acceptance.json`、`final_combat_reaudit_fixes.json`、`verify_injected_failure_gate.json`。 |
| **4. 核心质量指标** | - 编译：`0 个警告, 0 个错误`（`TreatWarningsAsErrors=true`）<br>- 负向门禁 `--inject-failure`：正确返回退出码 `1` 并精准触发 `NEG-GATE`<br>- 既有一致性门禁：Phase 1 物理、Act 1 矩阵+12 配对种子（100% 命中、0 死亡）、Phase 4 盲测、Reaudit 5 项修复（12/12）全部 **0 回归**<br>- 确定性：3× 重复运行逐毫秒/逐触发完全一致（`3885ms / 5 triggers / +110 bonus`）；2 个未调参保留种子 `44001`/`44002` 均 0 死亡通关。 |
| **5. 剩余风险与实机边界** | - **尚未实机验证**：游戏内存暂未暴露角色已装备词缀、宝石孔位与完整已点天赋列表，实机 `host_snapshot` 会诚实标记 `KnownMissingFields`（`EquippedItems`, `OwnedGems`, `CompletedMilestones`）并回退至 `Estimated`/`Unknown`/`InsufficientInfo`，绝不伪造样本数据。<br>- **技能联动物理参数**：离线模拟器中引雷针连锁（12 格 / +22 伤）与冰晶+冰川之刺（`[12..24]` 格 / +55 伤）为实验性离线物理模型，实机伤害倍率与手感仍需联机验证。<br>- **实时游戏写入禁用**：`build.importSimulatedCharacter` / `applySimulatedProgression` / `rollbackSimulatedCharacter` 在非模拟器运行时严格拒绝（`simulation_write_forbidden_in_live_runtime`）。 |

---

## 二、五大系统架构与开发修复记录

### 1. 系统 A：动态角色成长规划（`StageResolver` + `deadeye_leveling.json` + `monk_hollow_palm_cold.json`）
- 新增 `StageResolver.ResolveDetailed`，显式分离 `RecommendedStage`（目标推荐阶段）、`ExecutableStage`（实际可执行阶段）与 `NextStage`（下一阶段）。
- 新增 `StageTransitionGate` 校验：等级、章节（防等级与章节脱节）、任务里程碑、必需宝石、最低孔位、属性缺口、精魂上限、关键天赋点亮状态、以及空手流派克隆测算可行性校验（`RequireUnarmedViabilityCheck`）；附带回退链防抖滞后（`LastExecutableStageId`）与最短前置准备步骤（`ShortestPrepSteps`）。
- 对主机不完全观测（`KnownMissingFields` 包含 `OwnedGems`/`EquippedItems`）采取诚实降级策略：不因缺失观测而误降级已有循环，同时在 `MissingFields` 与奖励推荐状态中明确标记 `UnknownMilestoneStatus`。
- 确定性剧情奖励（`CampaignRewards`）：已获得里程碑自动标为 `SkippedAlreadyObtained`，未获得标为 `Recommended`，状态未知标为 `UnknownMilestoneStatus`。

### 2. 系统 B：技能联动与物理组合模拟（`CombatSkillRule` + `UnifiedCombatService` + `StrictCombatSimulator`）
- 在 `CombatSkillRule` 上新增可选联动字段（`SynergyGroup`、`SynergyRole`、`SynergyMinSetups`、`SynergyMaxSetups`、`SynergyExpiryMs`、`SynergyMinDist`、`SynergyMaxDist`、`RequiresTargetFrozen`、`SynergyFallbackKey`），完全兼容旧配置。
- `CombatSessionState` 新增有界 `ActiveComboAnchor`（切图/死亡/重置自动清空），`UnifiedCombatService` 攻击选择阶段统一支持 `Setup -> Trigger/Consume` 调度，且严格服从生存/危险躲避高优先级抢占，绝不锁死循环；与 JS 插件共享统一会话状态。
- `StrictCombatSimulator` 新增默认关闭（`EnableComboPhysics = false`，确保 C1–C9 与既有门禁零改动）的独立物理组合模型：
  - **锐眼**：`Lightning Rod` 落地生成 6 秒 / 3 次连锁锚点；`Lightning Arrow` 命中 12 格内目标触发物理连锁（`+22` 额外伤害并消耗次数）。
  - **武僧空手冰系**：`Frozen Locus` 生成 5 秒冰晶并叠加冻结值；`Glacial Cascade` 仅在目标位于 `[12..24]` 格末端区间且存在未消耗冰晶或冻结状态时触发碎晶爆发（`+55` 额外伤害），无冰晶或距离不符（`<12` / `>24`）时额外伤害严格为 `0`。

### 3. 系统 C：天赋树预算规划与正式 1.0.0 树映射（`PassiveTreeEngine` + `PassiveTreeRepository`）
- 复用现有 `PassiveTreeEngine` 与正式 `1.0.0` 天赋树数据（`OfficialTreeVersion="1.0.0"`, `OfficialClassIndex=2`），在 `deadeye_leveling.json` 中完成 12 个核心大点与升华节点的精确官方节点 ID 映射（`50884`, `12611`, `31433`, `35987`, `43082`, `28044`, `60764`, `44566`, `9020`, `42416`, `12033`, `30`），严禁按名称模糊猜测。
- 新增 `PlanPassiveStepsWithBudget` 与 `ApplyPassiveStepsToClone`：
  - 严格区分 `ActionableNow`（受真实可用 `unspentNormalPoints` / `unspentAscendancyPoints` 约束，彻底杜绝 `Math.Max(unspent, 5)` 透支加点）与 `FuturePreview`（默认 5 步预览）。
  - 校验职业匹配、树版本一致、环形前置依赖、普通点与升华点池严格隔离、属性选择节点缺口自动补齐（STR/DEX/INT）、重复应用幂等（二次调用 0 扣点 0 重复分配）以及完整 `UndoSnapshot` 回滚。

### 4. 系统 D：装备合法性校验与双件互锁组合换装（`EquipmentEvaluator` + `RequirementChecker`）
- 强化 `RequirementChecker`：支持双手武器副手占用检查、空手基石禁止主副手装备武器、`Unarmed|Quarterstaff` 管道分隔武器匹配，以及 **开发过程中实测发现的关键修复 `NormalizeIssueKey`**（见下方故障分析）。
- 新增 `EquipmentEvaluator.EvaluateBestGearPlan`：
  - **阶段 1（有界 2 件组合搜索）**：自动发现“单换 A 因缺属性非法、单换 B 收益不足阈值，但 A+B 同时更换后合法且大幅净提升”的互锁组合换装。
  - **阶段 2（剩余槽位贪心最优 + 双戒去重）**：确保背包内同一枚戒指 ID 绝不会被重复推荐至 `Ring1` 和 `Ring2`；保护高 DPS 换装不致 EHP 暴跌或元素抗性跌破阶段安全线；保留未知词缀告警（`UnknownAffixes`）；未持有阶段检查点分离至 `AcquisitionTargets`。
  - 规划展示与模拟应用共享同一份规范结果 `SelectedItemIds`，100% 一致。

### 5. 系统 E：9 维战力评估、Boss 战前准备与战后根因归因（`CombatPowerAndBossEvaluator` + `ApiServer` + `BuildApi`）
- 9 维拆解战力模型：`Clear`、`SingleTarget`、`ShortBurst`、`SustainedDps`、`Survivability`、`Recovery`、`ResourceSustain`、`Mobility`、`KeySynergyReadiness`，每项显式标注证据类型（`Measured` / `Simulated` / `Estimated` / `Unknown`），未知目标血量时不伪造精确 TTK。
- `EvaluateBossReadiness` 输出 `Ready` / `Risky` / `MissingPrerequisites` / `InsufficientInfo`，固定 `BlocksCampaign = false`（仅建议不死锁剧情），并基于克隆状态做 what-if 测算输出至多 3 条优先级建议。已无侵入接入 `campaign_act1.js`（在 `combat.fightBoss` 前输出 `[BOSS-PREP]` 日志）。
- `DiagnosePostFight` 精准区分 8 类根因：`Healthy`、`LowHitRate`、`SynergyNotTriggered`、`ResourceStarvation`、`LowDps`、`DefenseGap`、`LateHazardResponse`、`NoEffectiveAction`、`InsufficientEvidence`，附带重复原因去重（`IsDuplicateOfPrevious`），且明确将命中率低、联动未触发、躲避过晚标记为 `ShouldRecomputeGear = false`（绝不把操作/瞄准问题误判为换装问题）。
- **杜绝默认伪造演示数据**：`/api/combat/progression/plan` 在默认非演示路径（`demoMode: false`）下绝不注入示例装备或虚构属性；仅当用户主动勾选 `/combat` 双语界面中的 `演示模式 / Demo Mode`（`demoMode: true`）时才返回显式标注 `dataSource: "demo"` 的预览方案。

---

## 三、开发过程中通过严格离线测试发现并修复的 4 项真实缺陷

1. **推荐技能循环误填弹道速度导致隐藏技能栏回归失败**（Gate 6 `F1-SKILL-MATRIX` 捕获）：
   - *现象*：`AutoProgressionPlanner.PlanSkillsAndRotation` 为推荐技能预填了 `LinearProjectile / 68f`，导致隐藏技能栏场景 `InstHiddenUnknown` 命中率跌至 `4/37`。
   - *修复*：推荐循环统一保持 `DeliveryKind = SkillDeliveryKind.Unknown, ProjectileSpeed = 0f`，严格从观测技能栏证据解析弹道类型，修复后 `InstHiddenUnknown` 恢复 `8/8`（Reaudit 12/12 全通过）。
2. **属性缺口缩短被误判为“新破坏的需求”**（`G3-PASSIVE-TREE-BUDGET` 与 `G4-EQUIPMENT-COMBO-ROI` 联合捕获）：
   - *现象*：当角色已有高等级宝石缺 60 敏捷时，点亮 `+5 DEX` 天赋或装备 `+20 DEX` 戒指会使报错文本从 `"short by Dex +60"` 变为 `"short by Dex +40"`，原精确字符串集合差集 `!beforeIssues.Contains(issue.En)` 将其误判为新破坏的需求，直接拦截合法加点与双件组合换装。
   - *修复*：在 `RequirementChecker.NormalizeIssueKey` 中剥离动态缺口数值后再比对需求键，同时修复 `PassiveTreeEngine.Simulate`、`EquipmentEvaluator.CompareSwap` 与 `EvaluateBestGearPlan`。
3. **超时低输出边界（`BossHpPerSec == 2.0`）被误判为 `Healthy`**（`G5-POWER-BOSS-DIAGNOSIS` 捕获）：
   - *现象*：Boss 未击杀、耗时 20s 且掉血速度为 `2.0%/s` 时，原条件 `< 2.0` 未命中导致归因为 `Healthy`。
   - *修复*：调整阈值为 `<= 2.5`，确保超时低 DPS 准确归因为 `LowDps` 且触发 `ShouldRecomputeGear = true`。
4. **第二章阶段门槛缺少章节约束与一章核心门槛缺少引雷针约束**（`G1-DEADEYE-STAGES` 捕获）：
   - *修复*：补全 `deadeye_leveling.json` 中 `act1_core`（`lightning_arrow + lightning_rod`）、`act1_barrage`（3 孔）、`act2_mark`（`RequiredActs: [2]`）门槛。

---

## 四、量化验收结果对比

### 1. 全量 8 项验收门禁对比（重构前基线 vs 本次最终交付）

| 门禁 | 重构前冻结基线（`baseline-pre-growth`） | 本次最终验收（`growth-dc04ed211b3a43fe9747a6aa5d6b8c32`） |
| :--- | :--- | :--- |
| `[1/8]` `dotnet build POE2Radar.slnx` | 0 警告, 0 错误 | **0 警告, 0 错误** |
| `[2/8]` `--inject-failure` 负向门禁 | 退出码 `1`，精准命中 `NEG-GATE` | **退出码 `1`，精准命中 `NEG-GATE`** |
| `[3/8]` Phase 1 严格物理与弹道套件 | 全部通过 | **全部通过（0 回归）** |
| `[4/8]` Act 1 战斗矩阵 + 12 配对种子 | 0 死亡，12/12 击杀，96/96（100% 命中） | **0 死亡，12/12 击杀，96/96（100% 命中）** |
| `[5/8]` Phase 4 全量验收与盲测 | 全部通过 | **全部通过（0 回归）** |
| `[6/8]` Reaudit 5 项增量修复（12 项） | 12/12 通过 | **12/12 通过（0 回归）** |
| `[7/8]` 5 大成长系统专项验收（11 项） | *(新增)* | **11/11 通过 + 5 步第一章连续成长日志** |
| `[8/8]` 全量离线自测（Tests 01–61） | 59 通过, 0 失败, 1 跳过 | **60 通过, 0 失败, 1 跳过（含新增 Test 61）** |

### 2. 系统 B：技能联动同条件三方案对照（同角色 / 同 Boss 720 HP / 同 Seed `20261` / 同预算）

| 战斗方案 | 击杀耗时 | 等效 DPS | 攻击命中 / 尝试 | 前置释放（避雷针） | 确认触发联动 | 物理联动附加伤害 | 死亡数 |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **1. 单技能基线（仅闪电箭）** | 2530 ms | 284.6 | 16 / 16 | 0 | 0 | **+0** | 0 |
| **2. 旧优先级循环（无联动状态）** | 2390 ms | 301.3 | 15 / 15 | 1 | 3 | **+66** | 0 |
| **3. 新联动循环（`la_rod_chain`）** | **2250 ms (-11.1%)** | **320.0 (+12.4%)** | **14 / 14** | **3** | **7** | **+154** | **0** |

> 边界验证：普通 35 HP 小怪场景下 `SynergySetupCasts = 0`（不浪费布针）；移动目标 + 地面致命技能中断时 0 次吃技能并顺利重锚击杀；缺前置技能槽自动无卡顿回退；3× 确定性运行结果逐字段一致（`3885ms / 5 triggers / +110 bonus`）。

### 3. 系统 E：吉奥诺伯爵战前准备前后量化对照（Seed `20270`，含致命地面技能）

| 指标 | 战前准备前（Lv4 初始弓 / 无冰抗 / 仅单箭） | 采纳建议后（+3 天赋 / +2 换装 / 启用双雷联动） | 变化幅度 |
| :--- | :---: | :---: | :---: |
| 战前准备评级（`Verdict`） | `MissingPrerequisites` | `Risky`（已消除前置缺口，建议持续补抗） | 前置清空 |
| 估算面板 DPS | 61.4 | **150.7** | **+145.4%** |
| 估算有效生命（EHP） | 118.0 | **178.9** | **+51.6%** |
| 冰霜抗性 | 0% | **35%** | **+35%** |
| 实战击杀耗时（含躲技能） | 4585 ms | **4165 ms** | **-420 ms (-9.2%)** |
| 联动触发次数 | 0 | **6** | **+6 次** |
| 死亡数 / 可躲技能吃伤 | 0 / 0 | **0 / 0** | 保持 0 死亡 |

### 4. 跨流派通用性验证：武僧空手道冰系（`monk_hollow_palm_cold.json`，opt-in）

| 验证项 | 实测结果 |
| :--- | :--- |
| 默认配置保护 | 构筑注册表默认首选仍为 `deadeye_leveling`，未将空手道设为默认或写死 13/14/22 级全局规则 |
| Lv 13 **未点亮** `hollow_palm_technique` | 推荐 `monk_act1_hollow_palm_transition`，门槛拦截并**保留法杖过渡阶段** `monk_act1_staff_start`，给出最短前置步骤 `prep_passive_hollow_palm_technique` |
| Lv 13 **已点亮**基石 + 高闪避/护盾胸甲 | 克隆空手测算 DPS = `176.3`，通过可行性校验，合法切换至 `monk_act1_hollow_palm_transition` |
| 转型空手后候选高伤法杖评估 | `EquipmentEvaluator` 明确**拒绝装备** `bait_huge_qstaff`（原因：破坏空手基石主副手空置要求） |
| 冰晶（`Frozen Locus`）+ 冰川之刺（`Glacial Cascade`）联动 | 合法末端距离 `[12..24]` 格触发碎晶 **+110**（2×55）；无冰晶对照组 **+0**；墙盒限制近距 `<12` 格对照组 **+0** |

---

## 五、第一章连续成长轨迹与每次决策收益分析（海滩起步 -> Boss 终战）

> 完整结构化 JSON 落盘路径：[continuous_act1_growth_log.json](file:///c:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/build-progression/growth-dc04ed211b3a43fe9747a6aa5d6b8c32/continuous_act1_growth_log.json)

| 步骤 | 阶段与区域 | 等级 | 状态版本 (`StateVersion`) | 阶段切换 | 实际变更（天赋 / 装备） | 面板与防御收益（前 -> 后） | 实战收益与决策说明 |
| :---: | :--- | :---: | :---: | :--- | :--- | :--- | :--- |
| **1** | 第一章海滩起步 (`G1_1`) | Lv 1 | `1 -> 1` | `act1_beach` | 无（0 点可用天赋、0 候选装备） | DPS `43.9` / EHP `80` / 冰抗 `0%` / 移速 `0%` | 建立干净基线：`ActionableNow=0`、`FuturePreview=5`，绝不透支加点或伪造装备。 |
| **2** | 皆伐荒野解锁双雷 (`G1_2`) | Lv 2 | `1 -> 2` | `act1_beach -> act1_core` | 天赋：`start_proj_1`（1 点） | DPS `43.9 -> 52.3` (+19.1%)<br>EHP `80 -> 92` (+15.0%) | 获取闪电箭+避雷针后门槛全部达标，自动切换至核心联动阶段并按连通路径消耗 1 点天赋。 |
| **3** | 腐烂贝伊拉战前准备与首领战 (`G1_2`) | Lv 4 | `2 -> 3` | `act1_core` | 天赋：`attr_choice_1`, `primal_small_1`（2 点）<br>装备：`a1_shortbow_spark`, `a1_cold_ms_boots` + 奖励(+10%冰抗) | DPS `52.3 -> 123.7` (+136.5%)<br>EHP `92 -> 170.8` (+85.7%)<br>冰抗 `0% -> 40%` / 移速 `0% -> +15%` | 战前评估识别 0% 冰抗与输出缺口；应用准备方案后实战击杀贝伊拉耗时 `3800ms -> 3520ms`，双雷联动 `0 -> 4` 次（`+110` 伤），0 死亡，战后归因 `Healthy`；击杀后奖励标记跳过。 |
| **4** | 吞噬者前双件互锁组合升级 (`G1_3`) | Lv 6 | `3 -> 4` | `act1_core` | 天赋：`primal_sundering`, `attr_choice_2`（2 点）<br>组合装备：`a1_recurve_combo` + `a1_jade_ring_combo` | DPS `123.7 -> 254.8` (+106.0%)<br>EHP `170.8 -> 198.5` (+16.2%) | 雷电反曲弓单换因敏捷不足受阻、翠玉戒指单换收益低于阈值；2 件组合搜索同时装备后属性互锁合法，DPS 翻倍。 |
| **5** | 吉奥诺伯爵终检 + 完整 `campaign_act1.js` 通关 (`G1_15`) | Lv 10 | `4 -> 5` | `act1_core` | 天赋：`harness_small_1`, `harness_the_elements`（2 点）<br>装备：`a1_broadhead_quiver`, `a1_geonor_chest` | DPS `254.8 -> 432.8` (+69.9%)<br>EHP `198.5 -> 590.3` (+197.4%)<br>冰抗 `40% -> 73%` | `StateVersion=5` 在 `CombatConfigHub`、Web `/api/combat/progression/plan`（返回 `stateVersion=5, dataSource="simulated"`）、JS 与 `UnifiedCombatService` 中完全一致；未修改完整版 `campaign_act1.js` 经由 `RunFile` 与隔离 Web `/api/scripts/run` 双通道全程 0 死亡、0 次吃可躲技能通关，且战前 `[BOSS-PREP]` 日志真实触发。 |

---

## 六、兼容性、安全隔离与回滚说明

- **向后兼容**：保留全部既有 `CombatStrategyProfile`、`CombatSkillRule`、`BuildProfile` JSON 字段及所有 JS API（`build.getRecommendedCombat`、`build.applyRecommendedCombat`、`combat.fightBoss`、`combat.getConfigStatus` 等）；旧配置缺失新字段时全部平滑使用安全默认值。
- **手动锁与安全隔离**：
  - `ManualLocked` 模式下 `applySimulatedProgression` 与 `applyRecommendedCombat` 严格尊重用户手动锁定的职业战斗策略（已由 `G6-SECURITY-ISOLATION-LOCK` 验证 `warrior_melee_slam` 未被覆盖）。
  - 非模拟器运行时调用任何模拟写入方法均直接拒绝返回 `simulation_write_forbidden_in_live_runtime`。
- **回滚指南**：本次改动未执行 `git commit` / `git push` 且未改动 `publish/`；如需回退单模块可直接 `git checkout -- <path>`，其中新增文件仅包含 `CombatPowerAndBossEvaluator.cs`、`monk_hollow_palm_cold.json` 与 `BuildProgressionAcceptanceSuite.cs`。
- **明确未完成/待实机验证项**：
  1. 真实 PoE2 游戏进程中的装备词缀、宝石孔位、天赋树实时内存读取（当前保持诚实 `KnownMissingFields` 降级）。
  2. 真实 PoE2 客户端内引雷针与冰晶碎裂的实际手感、冷却节奏与服务器延迟表现。
  3. 需人工确认并打包发布新版本时再执行 `dotnet publish`（本次按任务书要求严禁触碰 `publish/`）。
