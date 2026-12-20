# POE2Radar 战斗系统复审后五项增量修复报告

- **验收批次**: `reaudit-417a03153f444e8f94fa97538683b962`
- **生成时间**: `2026-12-20T06:33:57Z`
- **最终结果**: **ALL 7/7 ACCEPTANCE GATES PASSED（退出码 `0`）**
- **资产保护核对**:
  - `src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js` SHA256: `6DED92A4FCFC2A572C13E54D191AF5C20661BFB690C92629A7B3EDA306CF5D02`（未改动）
  - `publish/config/scripts/campaign_act1.js` SHA256: `6DED92A4FCFC2A572C13E54D191AF5C20661BFB690C92629A7B3EDA306CF5D02`（未改动）
  - `publish/Overlay.exe` SHA256: `BB6BFD44D329A0E444794958EF7F885FAF892E2378486D5E8B4F29D8A1468B42`（未改动）
  - 未启动或控制真实游戏、未连接运行中 Radar、未提交或推送 git 仓库。

---

## 首屏总览（五项修复前后对比）

| 修复项 | 修复前（复现基线） | 修复后（最终验收） | 证据路径 | 剩余风险与边界 |
| --- | --- | --- | --- | --- |
| **1. 统一技能信息与未知守卫** | 隐藏声明栏时把未知技能按固定弹速 `68` 预测，C8 种子 802 瞬发仅命中 `4/37`、`1/37`（均未击杀）；直接依赖 `ISimActionIntentSink` | 抽象运行时无关的 `ISkillBarProvider` 与 `SkillSlotDescriptor`，区分来源/确认状态/施放类别/过期与冲突；未知或过期（`>5s`）不再做投射物提前量（`lead=0.00s`）。隐藏声明瞬发 `8/8`、可信配置瞬发 `8/8`、已知投射物 `8/9`（全击杀）；完全未知投射物单列（`0/33`, `6/32` 不作弊） | [before](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/baseline-pre-fixes/reaudit_failures_before_fixes.json) / [after](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_combat_reaudit_fixes.json) (`F1-SKILL-MATRIX`, `F1-STALE`) | 实机内存尚未接入真实技能栏读取，`RadarScriptRuntime` 暂返回 `null`（走可信配置或保守未知无提前量） |
| **2. 插件与内置共用动作校验** | W 4000ms 冷却在 `0/135/270ms` 均被插件绕过；显式无效 `targetId=982141` 被静默替换打到 `501`；内置 `deadeye_safe_kite.plugin.js` 缺失 `canCastQ` 导致永远只发 `RMB` | 插件与内置共用 `EvaluateSkillBar` 冷却/耗蓝/射程/LOS/目标身份校验；`982141` 明确拒绝（`invalid_plugin_target:982141`）并另记回退来源；首派发被拒不扣冷却；补齐 `canCastQ/W/E/R/RMB/T`、`safeKitePoint`、`suggestedKite`、`skillStates`，真实 `deadeye_safe_kite.plugin.js` 在 Q 可用走 `Q(plugin_boss_rod)`、不可用走 `RMB(plugin_ranged_la)` | [before](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/baseline-pre-fixes/reaudit_failures_before_fixes.json) / [after](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_combat_reaudit_fixes.json) (`F2-PLUGIN-GUARD`, `F2-BUNDLED-CTX`) | 离线验证覆盖已知攻击/走位/翻滚/药剂约束，复杂第三方自定义插件的实机延迟行为尚未在真实客户端实测 |
| **3. 配置持久化、重启与双模式** | `_active.json` 仅存 `activeId`，重建宿主后 `ManualLocked` 退化为 `DefaultFallback` 且丢失插件；损坏 JSON 仅静默回退无诊断；Web UI 未展示模式/来源/版本/生效时机 | `_active.json` 升级 schema v2 持久化 `activeId` / `mode` / `activePluginName` / `pluginDisabled`；冷启动与 Web 重启后保留手动锁定与插件，首条决策完全一致；兼容旧版 v1（保留选择且不擅自启用插件）；损坏文件不覆写原文件并返回 `corrupt_active_file_fallback:JsonException`；`/combat` 中英双语展示当前生效模式/来源/插件/版本/生效时机并支持切换 | [before](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/baseline-pre-fixes/reaudit_failures_before_fixes.json) / [after](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_combat_reaudit_fixes.json) (`F3-RESTART`, `F3-LEGACY-CORRUPT`) | `/combat` 页面的浏览器视觉排版为源码与 HTTP 响应验证，未做真实桌面端人工点测 |
| **4. 闭环结果反馈与按威胁去重** | `SubsequentEvidence` 全空（`0` 条）；`SnapshotAgeMs` 写死为 `0`（延迟 120ms 仍报 `0`）；全局 650ms 窗口把不同威胁 `2002` 及跨区复用 ID 全部吞掉；派发闪避即记躲避 | `ScriptGameSnapshot.CapturedAtUtc` 按同一时钟算出真实 `SnapshotAgeMs`（延迟 120ms 实测 `125ms`，未知报 `-1`）；有界 `PendingActionEvidence` 闭环回填 `SubsequentEvidence`；拆分 `Requested/Dispatched/Displaced/Confirmed/FailedHit/Unconfirmed`，派发位移仍吃伤害场景 `disp=3, displ=3, failHit=1, conf=0` 且绝不输出“成功躲避”；去重改为 `(AreaHash, HazardId)` 并在换区/死亡清理短期状态 | [before](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/baseline-pre-fixes/reaudit_failures_before_fixes.json) / [after](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_combat_reaudit_fixes.json) (`F4-FEEDBACK-CLOSED`, `F4-HAZARD-DEDUP`) | 实机高频多段 DoT 混叠场景下的血量归因仍依赖后续快照差分，尚未做实机录制回放标定 |
| **5. 可致死多区域剧情验收与全章冒烟** | 原 `A3-ACT1` 跑在有血量下限和最近敌自动扣血的 `OfflineSimulatorRuntime` 上，且因 25ms 轮询提前停机导致 `Candlemass` 在 `True/False` 间抖动；2–6 章仅做语法检查 | 新建共享严格物理的 `MultiZoneStrictSimulator`（无血量下限、静止对照在 `G1_2@1450ms` 与 `G1_15@2450ms` 必死、严格线性弹道）；完整未裁剪 `campaign_act1.js` 连续跑通 `G1_town -> G1_2 -> G1_3 -> G1_15`（含阶段无敌、短暂消失、跨区 ID 复用、断点恢复），覆盖无插件 / `deadeye_safe_kite.plugin.js` / Web `/api/scripts/run` 受约束探针（`nav`/`clear`/`boss` 三分支独立断言）均 0 死；Candlemass 三态与 3 次 48 事件序列完全确定；其余 7 个剧情脚本全文件真实战斗冒烟 `7/7` 通过且干净停止 | [baseline](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/baseline-pre-fixes/final_phase4_acceptance.json) / [after](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_combat_reaudit_fixes.json) (`F5-*`) | 第一章多区域可致死切片覆盖 `4/17` 声明区域（其余 13 区域未建严格物理场景），不得宣称全章实机通关 |

---

## 实际执行命令与全量门禁结果

### 执行命令
```powershell
Set-Location -LiteralPath 'C:\Users\hpcq4\Desktop\WED3\POE2Radar'
$runId = 'reaudit-' + [Guid]::NewGuid().ToString('N')
$reportDir = Join-Path 'docs\qa_reports\combat-fixes' $runId
& .\tools\Verify-CombatRefactor.ps1 -ReportDir $reportDir -Label $runId
```
- **实际运行 ID**: `reaudit-417a03153f444e8f94fa97538683b962`
- **最终退出码**: `0`

### 7/7 门禁明细
1. `[1/7] dotnet build POE2Radar.slnx`: **0 警告，0 错误**。
2. `[2/7] --inject-failure 反向门禁`: 退出码 `1`，且解析 `verify_injected_failure_gate.json` 明确命中 `MatrixCases[CaseId=="NEG-GATE"].PassedExpectation == false`。
3. `[3/7] --qa-phase1-diagnostic`: **9/9 通过**（[final_phase1_physics.json](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_phase1_physics.json)）。
4. `[4/7] --qa-combat-bench`: **14/14 矩阵 + 12/12 配对种子通过**（0 死亡，命中率 `100% (96/96)`，可躲危险命中 `0/36`，3x 确定性通过，[final_act1_combat_bench.json](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_act1_combat_bench.json)）。
5. `[5/7] --qa-combat-refactor-acceptance`: **8/8 架构项 + 6/6 盲测种子通过**（盲测 `6/6` 击杀、0 死亡、命中率 `91.3% (42/46)`、危险命中 `0/12`、`tickP50=0.255ms`、`tickP95=0.372ms`、`pluginP95=0.68ms`、`memDelta1000=0.59MB`、`cancel=0.6ms`，[final_phase4_acceptance.json](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_phase4_acceptance.json)）。
6. `[6/7] --qa-combat-reaudit-fixes`: **12/12 通过**（[final_combat_reaudit_fixes.json](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_combat_reaudit_fixes.json)）。
7. `[7/7] --selftest-offline`: **59 通过，0 失败，1 跳过**（仅跳过需真实进程的 Test 14；新增 Test 60 纳入全量回归，[final_selftest_offline.txt](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/docs/qa_reports/combat-fixes/reaudit-417a03153f444e8f94fa97538683b962/final_selftest_offline.txt)）。

---

## 第一章节点覆盖清单与 Candlemass 根因说明

### 覆盖分母（严格按 `campaign_act1.js` 的 `ACT1_ZONES` 声明统计）
- **已覆盖区域 (`4/17`)**: `G1_town`（出城）、`G1_2`（导航遇敌 Wolf#201 + 贝拉 Beira#203 致命冰爆 + 普通清怪 Wolf#204）、`G1_3`（吞噬兽 Devourer#301 追击与致命预警）、`G1_15`（杰诺尔 Geonor#402 阶段无敌/短暂消失/致命预警 + 同区支线 Candlemass#401 + 跨区复用 ID Wolf#201 + 兜帽人交接）。
- **未覆盖区域 (`13/17`)**: `G1_1`, `G1_4`, `G1_5`, `G1_6`, `G1_7`, `G1_8`, `G1_9`, `G1_10`, `G1_11`, `G1_12`, `G1_13_1`, `G1_13_2`, `G1_14`。
- **首领覆盖**: 已覆盖 4 个必验首领（贝拉、吞噬兽、Candlemass、杰诺尔），不以局部 `4/17` 切片宣称全章 `100%` 通关率。

### Candlemass 不稳定根因与验证
- **根因**: 原 `A3-ACT1` 使用真实墙钟 `Thread.Sleep(25)` 轮询 `a1_act1_boss_defeated` 并在看到 `true` 后立刻 `StopVerified`，同时 `OfflineSimulatorRuntime` 会把攻击自动结算到最近敌人，导致有时在杰诺尔死后主循环尚未切入 Candlemass 就被中止（`False`），有时晚一个 25ms 拍已被打死（`True`）。
- **验证**: 在虚拟时钟严格瞄准 `MultiZoneStrictSimulator` 上，`campaign_act1.js` 自然走到兜帽人交接退出，验证三态全部确定：
  1. **出现并击杀 (`Present`)**: 重复 3 次，48 条规范关键事件序列逐条一致（`ZONE:G1_town -> ZONE:G1_2 -> HAZARD_DODGED:G1_2#701 -> MOB_KILLED:G1_2:Wolf#201 -> BOSS_KILLED:G1_2:HagWitch_Beira#203 -> MOB_KILLED:G1_2:Wolf#204 -> ZONE:G1_3 -> HAZARD_DODGED:G1_3#702 -> BOSS_KILLED:G1_3:MudDevourer#301 -> ZONE:G1_15 -> BOSS_PHASE_INVULN:G1_15:CountGeonor#402 -> BOSS_TEMP_MISSING:G1_15:CountGeonor#402 -> HAZARD_DODGED:G1_15#701 -> BOSS_KILLED:G1_15:CountGeonor#402 -> BOSS_KILLED:G1_15:Candlemass_Statue#401 -> MOB_KILLED:G1_15:Wolf#201 -> NPC_INTERACT/DIALOG_SELECT`）。
  2. **跳过 (`SkippedAbsent`)**: 未刷新 Candlemass 时 `a1_candlemass_killed=false`、`act1_completed=true`。
  3. **已完成支线 (`AlreadyDonePreseeded`)**: 预置 `a1_candlemass_killed=true` 时不重复击杀 Candlemass 且顺利通关。

---

## 真实调用到的例程、档案与插件

- **决策服务与例程**: `UnifiedCombatService`（`EvaluateSingleTick` / `RunEncounterLoop`）、`ModularCombatRoutine`、`DefaultArpgCombatRoutine`（兼容适配层）。
- **策略档案**: `deadeye_ranged_kite`、`warrior_melee_slam`、`sorceress_spell_kite`、`legacy_custom_bow`。
- **JS 战斗插件**:
  - 内置真实插件: `deadeye_safe_kite.plugin.js`（已在 `F2-BUNDLED-CTX`、`F3-RESTART`、`F5-ACT1-LETHAL-3MODES` 实测 Q/RMB 双分支）。
  - 受约束/专项验证探针: `f5_constrained_probe.plugin.js`（遵守 `ctx.canCastQ`）、`f2_cd_probe.plugin.js`、`f2_bad_target.plugin.js`、`refactor_probe_7741.plugin.js`。

## 验证边界区分

- **离线可执行验证通过**: 全部 7 个门禁（编译、NEG-GATE 反向失败、Phase 1 9 项物理、Act 1 14 项矩阵 + 12 配对种子、Phase 4 8 项架构 + 6 盲测种子 + 性能、12 项复审修复项、59 项离线自测）。
- **静态/语法检查单列**: 其余 7 个剧情脚本语法校验 `7/7` 与真实模拟战斗冒烟 `7/7`（每脚本均到达 `UnifiedCombatService` 产生 11–14 条 trace 与 10–11 次攻击并干净停止）分别报告。
- **未验证的实机项**: 真实 PoE2 游戏进程客户端（Test 14 跳过）、实机技能栏内存读取、真实桌面端 `/combat` 网页交互、第一章其余 13 个未建模区域。

## 源码增量与回退方法

- **核心修改文件**:
  - [CombatDecisionContracts.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/Combat/CombatDecisionContracts.cs)
  - [CombatModuleModels.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Core/Combat/CombatModuleModels.cs)
  - [IScriptRuntime.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/IScriptRuntime.cs)
  - [CombatProfileStore.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Combat/CombatProfileStore.cs)
  - [CombatConfigHub.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Combat/CombatConfigHub.cs)
  - [UnifiedCombatService.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Combat/UnifiedCombatService.cs)
  - [CombatRoutine.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Modules/CombatRoutine.cs)
  - [CombatApi.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/Api/CombatApi.cs)
  - [NavigationApi.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/Api/NavigationApi.cs)
  - [RadarApp.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/RadarApp.cs)
  - [ApiServer.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Web/ApiServer.cs)
  - [CombatHtml.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Web/CombatHtml.cs)
  - [Program.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Program.cs)
  - [StrictCombatSimulator.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Simulation/StrictCombatSimulator.cs)
  - [MultiZoneStrictSimulator.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Simulation/MultiZoneStrictSimulator.cs)（新增）
  - [CombatReauditFixSuite.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Simulation/CombatReauditFixSuite.cs)（新增）
  - [ScriptSelfTest.cs](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/src/POE2Radar.Overlay/Scripting/ScriptSelfTest.cs)
  - [Verify-CombatRefactor.ps1](file:///C:/Users/hpcq4/Desktop/WED3/POE2Radar/tools/Verify-CombatRefactor.ps1)
- **安全回退方法**（工作区包含既有未提交工作，请勿直接 `git reset --hard`）:
  1. 如需停用新增回归或恢复配置模式：在 `/combat` 页面或 `POST /api/combat/mode` 切回 `AutoRecommend`，或删除临时目录中 schema v2 的 `_active.json`（旧版 `{"activeId":"..."}` 仍完全兼容）。
  2. 如需代码级回退本次增量：基于本次修复前基线逐文件还原上述修改文件并移除 `MultiZoneStrictSimulator.cs` 与 `CombatReauditFixSuite.cs`，再执行 `dotnet build POE2Radar.slnx` 复验。
