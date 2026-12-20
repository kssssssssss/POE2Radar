# POE2Radar 战斗系统架构重构总结与离线验收报告

生成时间：2026-12-20（离线验证，未触碰运行中的 PoE2 游戏进程、未修改正式 `publish/`、日志与 JSON 不含账号或凭据）。

---

## 一、四大核心问题根因、修复与量化对比

| 问题 | 根因定位 | 架构级修复 | 修复前指标（修正模拟器上的原策略） | 修复后指标（统一战斗引擎） | 验证边界 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **1. 远程贴脸** | `BuildApi` 曾假定 `T` 固定为零耗蓝普攻；无技能/空槽/位移技能在 `T` 时直接朝怪释放；`campaign_act1.js` 进 Boss 前固定靠近至 30 格；`FindWalkableKitePoint` 与旧 `CombatApi` 存在双份走位逻辑 | `UnifiedCombatService.EvaluateSkillBar` 基于独立声明技能栏校验技能状态（`Confirmed`/`Empty`/`MovementSkill`/`InsufficientMana`）；位移技能与空槽禁止当作攻击释放；无路可走/低蓝禁止盲目前进；`TacticalPositioningEngine` 禁止远程翻滚进怪堆并增加 `PlanLosReposition` 绕柱寻视线；`campaign_act1.js` 仅在休眠（22格）或超距（>44格）时介入 | `P1-MOVE-T`: 误释放位移技能冲向怪 `closeIn=2`；`P1-OCCLUDED`: 柱后卡死 `0/0` 击杀失败；旧计时 C8 飞行曾贴脸至 `0.6` 格 | `P1-MOVE-T`: `closeIn=0`, 误释放 `0` 次；`P1-OCCLUDED`: 绕柱击杀 `5/5` (100%)；12 配对种子 `closeIn=0`；6 盲测种子 `closeIn=0` | 离线严格模拟已验证；实机真实地图碰撞待 LiveQA 复核 |
| **2. 射偏** | 仅对瞬发瞄准做测试，开启线性弹道飞行后无速度观测与提前量；`StrictCombatSimulator` 曾忽略负横移速度且通过最近敌人倒推预期目标 | 新增纯因果 `TargetVelocityTracker`（仅使用历史快照，严禁读取未来状态），对线性投射物执行解析拦截提前量 + 急停即时归零 + 观测包络折返反射；决策层显式传入 `StrictActionIntent(ActionId, IntendedTargetId, Delivery)` | `P1-C8-FLIGHT`（种子 802, 弹速 68, 横移 15/-14 交叉）: `0/30` (0%, 未击杀, 9.126s 超时)；`P1-REVERSE`: `7/29` (24.1%)；`P1-DELAYED-SNAP`: `0/36` (0%) | `P1-C8-FLIGHT`: **`8/9` (88.9%, 0 误中, 1.830s 击杀, 确认双向交叉)**；`P1-REVERSE`: **`7/12` (58.3%, 2.250s)**；`P1-DELAYED-SNAP`: **`6/7` (85.7%, 1.550s)**；原 12 配对种子 `96/96` (100%)；6 盲测种子 `42/46` (**91.3%**) | 离线线性弹道与瞬发对照已验证；实机特定技能弹速待实机校准 |
| **3. 停顿** | `StrictSimInput` 按住耗时与虚拟时钟分离导致 9s 预算跑出 20.128s；柱后遮挡反复触发 `stepToward` 返回已到达造成空转；`InputArbiter` 拒绝返回值被 void 包装丢弃导致误烧冷却空等 | 统一单虚拟时间轴（按键/等待/冷却/截止时间共用 `VirtualClock`）；`InputArbiter.ExecuteDetailed` 返回精确拒绝原因，被拒绝不消耗技能冷却（仅短退避）；`PlanLosReposition` 解决柱后空转 | `P1-OCCLUDED`: 12.1s 全程 0 攻击超时；原审计旧计时 9s 超时跑到 `20.128s`；`InputArbiter` 被拒仍消耗冷却 | `P1-C8-FLIGHT` 超时超出量 `0ms`（1.830s 击杀）；C9 可行动空档 `225ms <= 300ms`；12 配对种子最大空档 `300ms`；6 盲测种子最大空档 `300ms`；单次决策 P50 `0.284ms` / P95 `0.537ms`；取消耗时 `3.7ms` | 离线确定性与性能已验证；实机窗口卡顿/网络延迟待 LiveQA |
| **4. Boss 战先阵亡与误判胜负** | `CombatApi`、插件宿主、网页配置三处分裂，剧情未真正调用 `onDecide`；`dodgeHazard` 失败仍递增闪避数；Boss 暂时消失 1 帧即误判 `boss_defeated`；`clearNearby` 用 `seenIds.Count` 冒充击杀数 | 全部入口（F6/Web/Nav/StrategyRunner）统一委托 `UnifiedCombatService` + `CombatConfigHub`；双运行器互斥锁；`TickCombatSafety` 避免重复消费同一危险；Boss 需显式观测死亡（`HpCur==0`）且暂失进入 1200ms 宽限观察；`clearNearby` 仅统计确认死亡数；失败/被拒零误记 | `P1-TEMP-MISSING`: 0.4s 误报 `boss_defeated`（Boss 存活）；`campaign_act1.js` 从未执行自定义插件 `onDecide`；拒绝输入仍计入成功/闪避 | `P1-TEMP-MISSING`: 等待重捕并 `8/8` 确认击杀；拒绝误记成功=`0`、误报闪避=`0`、误报击杀=`0`、重复里程碑=`0`；12 配对+6 盲测首次死亡=`0/18`；真实整份 `campaign_act1.js`（源码版 & 发布版）插件在清怪和 Boss 分支均实测触发，完成率 `100%` | 离线致死矩阵与全链路已验证；实机多阶段 Boss 词缀/不可见机制待 LiveQA |

---

## 二、重构前后架构调用图

### 重构前（决策分裂 + 静默丢弃反馈）

```mermaid
flowchart TD
    F6["F6 / Web RunFile (campaign_act1.js)"] --> CombatApi["CombatApi (独立静态 Lazy 配置 + 独立循环)"]
    Nav["NavApi.moveTo 遇敌"] --> CombatApi
    Web["Web /api/combat/*"] --> RadarProfiles["RadarApp._combatProfiles"]
    RadarProfiles --> SR["StrategyRunner -> ModularCombatRoutine"]
    RadarTick["RadarApp.TickCombatSafety"] --> HazPlug["HazardDodgePlugin (独立冷却)"]
    CombatApi --> RawInput["EffectiveInput (void 丢弃拒绝 + 拆分 Move/Tap)"]
    CombatApi -.未调用 onDecide.-> PlugSplit["静态 CombatPluginHost (写向 dotnet SDK 目录)"]
```

### 重构后（参考 Trinity 的统一战斗决策管线）

```mermaid
flowchart TD
    F6["F6 / Web RunFile (campaign_act1.js)"] --> Engine["ScriptEngine (驱动互斥锁)"]
    Web["Web /combat & /api/combat/*"] --> Hub["CombatConfigHub (唯一配置/插件/构筑源 + 版本号)"]
    Engine --> CombatApi["CombatApi (薄门面, 兼容原 JS 签名)"]
    Nav["NavApi 遇敌"] --> CombatApi
    SR["StrategyRunner (驱动互斥锁)"] --> ModRoutine["ModularCombatRoutine (薄适配器)"]
    Legacy["DefaultArpgCombatRoutine (兼容适配器)"] --> Unified
    CombatApi --> Unified["UnifiedCombatService (唯一帧决策引擎)"]
    ModRoutine --> Unified
    Hub --> Unified

    subgraph UnifiedPipeline ["UnifiedCombatService 单帧裁决"]
        P1["1. 感知与目标 (WorldModel + 显式死亡观测 + 暂失宽限 + TargetVelocityTracker)"]
        P2["2. 生存与智能喝药 (onFlask -> SmartFlaskManager)"]
        P3["3. 危险躲避 (TacticalPositioningEngine + 单一归属协调)"]
        P4["4. 自定义插件提议 (CombatPluginHost onDecide 沙箱校验)"]
        P5["5. 走位/风筝/绕柱寻视线 (PlanRangedKite / PlanLosReposition / PlanSafeOrbitStrafe)"]
        P6["6. 技能栏校验与原子瞄准释放 (EvaluateSkillBar + LeadAim + StrictActionIntent)"]
        P1 --> P2 --> P3 --> P4 --> P5 --> P6
    end

    Unified --> Arbiter["InputArbiter.ExecuteDetailed (原子 Aim+Cast, 返回精确拒绝原因)"]
    Arbiter --> Trace["CombatDecisionTrace (完整决策/候选/拒绝/位移归因回放)"]
    RadarTick["RadarApp.TickCombatSafety"] -.检查 Hub 危险已处理标志.-> Hub
```

---

## 三、配置优先级、迁移与回退说明

### 配置生效优先级（高 → 低）

1. **`ManualOverride`（手动指定）**：Web `/api/combat/profiles/active`、`/api/combat/profiles/save` 或 JS `combat.useStrategy(...)` / `combat.usePlugin(...)` / `combat.configure(...)`。升级自动检查（`build.checkLevelUpProgression` / `build.applyRecommendedCombat`）不会静默覆盖已手动选择的策略或插件。
2. **`BuildRecommendation`（构筑推荐）**：仅在未处于 `ManualOverride` 时由 `build.applyRecommendedCombat()` 写入当前会话。
3. **`AutoMatched` / `DefaultFallback`（预设与最小能力兜底）**：使用 `CombatProfileStore` 默认预设（`deadeye_ranged_kite`），并受声明技能栏约束，绝不猜测未验证槽位。

### 无损兼容与回退说明

- 旧版 `config/combat_profiles/*.json`（不含新增 `Enabled` 字段）可无损反序列化，缺省自动启用（已由 `A2-COMPAT` 验证）。
- 所有 JS API（`combat.clearNearby`、`combat.fightBoss`、`combat.dodgeHazard`、`combat.attack`、`combat.castSkill`、`combat.configure`、`combat.getProfile`、`combat.useStrategy`、`combat.usePlugin`、`combat.tickSmartFlask`）保留原方法名与返回字段，并新增 `confirmedKilled`、`outcome`、`profileId`、`configVersion`、`pluginName`、`attacksRejected`、`combat.getLastTraces()`、`combat.getConfigStatus()`。
- **回退方案**：本次未修改 `publish/` 目录与远程仓库；如需回退源码，直接通过 `git checkout -- <file>` 恢复跟踪文件并删除新增的 `CombatConfigHub.cs`、`UnifiedCombatService.cs`、`CombatDecisionContracts.cs`、`TargetVelocityTracker.cs`、`CombatPhysicsBenchmark.cs`、`CombatRefactorAcceptanceSuite.cs` 即可。

---

## 四、源码快照与 SHA-256 基线清单

详见 [phase0_hashes.json](./phase0_hashes.json)：

- `src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js`（重构前基线）：`D890372931DE56EFC30AEA9F115627149E3109FCC58DED81C127544F8EECBAF9`
- `publish/config/scripts/campaign_act1.js`（发布版，未改动）：`FF8627C278F5FE824AF30181D238D28FF84A0DE17DD14F42F2B303B8D37B89D5`
- `publish/Overlay.exe`（正式发布产物，未改动）：`CC67B752E4DD8A8A1D3735CEFE15790C6B8A095BF031092396963DBADADAFAAC`
- `docs/qa_reports/after_fix_act1_combat.json`（历史报告）：`3122425511800C5114C0F097E976C146A216597853DC0F2B43A7E2F2B755E9B9`
- 源码与发布版 `campaign_act1.js` 差异核实：发布版缺少后续加入的传送门失效黑名单（`portal_bad:<id>`）和出生点回退门过滤（`ENTRY_GATES_BY_HASH`），重构后两者在独立临时目录的全链路 E2E 验收（`A3-ACT1-SOURCE` 与 `A3-ACT1-PUBLISH`）均达到 `100%` 完成率且均验证了自定义插件执行。

---

## 五、可重复本地验收命令与全量结果

### 一键复现命令

```powershell
powershell -ExecutionPolicy Bypass -File tools\Verify-CombatRefactor.ps1
```

### 阶段环境差异 vs 策略改进对比（严格区分）

| 对比组 | 文件 | 结果 | 说明 |
| :--- | :--- | :--- | :--- |
| 0. 重构前旧模拟器基线 | [phase0_bench_baseline.json](./phase0_bench_baseline.json) | Matrix 14/14, Paired 12/12, avgKill `6097.9ms` | 旧模拟器关闭飞行时间、拆分时钟、`Program.cs` 固定返回 0 |
| 1. 修正模拟器 + **原策略**（瞬发矩阵） | [phase1_bench_old_strategy_new_sim.json](./phase1_bench_old_strategy_new_sim.json) | Matrix 14/14, Paired 12/12, avgKill `6658.6ms` | 统一单虚拟时钟后瞬发平均击杀时间真实反映按键耗时（+560.7ms） |
| 2. 修正模拟器 + **原策略**（物理/技能栏/暂失） | [phase1_old_strategy_on_new_sim.json](./phase1_old_strategy_on_new_sim.json) | **3/9 PASS（exit=1）** | 暴露 6 项真实失败：`P1-C8-FLIGHT` 0/30、`P1-REVERSE` 7/29、`P1-OCCLUDED` 0/0、`P1-DELAYED-SNAP` 0/36、`P1-MOVE-T` 2 次冲怪、`P1-TEMP-MISSING` 0.4s 误判胜 |
| 3. 修正模拟器 + **统一新策略**（物理/技能栏/暂失） | [final_phase1_physics.json](./final_phase1_physics.json) | **9/9 PASS（exit=0）** | 全部 6 项失败根治：`P1-C8-FLIGHT` 8/9 (88.9%)、`P1-REVERSE` 7/12 (58.3%)、`P1-OCCLUDED` 5/5、`P1-DELAYED-SNAP` 6/7、`P1-MOVE-T` 0 冲怪、`P1-TEMP-MISSING` 8/8 真击杀 |
| 4. 修正模拟器 + **统一新策略**（瞬发矩阵 + 12 种子） | [final_act1_combat_bench.json](./final_act1_combat_bench.json) | **Matrix 14/14, Paired 12/12（exit=0）** | 0 死亡, 0 超时, 0 躲避失误, 0 贴脸, 命中率 100% (96/96), maxIdle `300ms`, avgKill `6077.1ms` |
| 5. Phase 4 综合验收矩阵（入口/全链路/盲测/性能） | [final_phase4_acceptance.json](./final_phase4_acceptance.json) | **8/8 PASS（exit=0）** | 4 入口一致 + 互斥锁、8/8 剧情脚本兼容、整份 `campaign_act1.js`（源码 & 发布）100% 完成且清怪/Boss 均触发插件、拒绝零误记、3x 确定性一致、6 盲测种子 6/6 (91.3%, 42/46)、P50 `0.284ms` / P95 `0.537ms` |
| 6. 故意失败门禁探针（可复跑失败样例） | [verify_injected_failure_gate.json](./verify_injected_failure_gate.json) | **按预期拒绝（exit=1）** | 证明 `Program.cs` 先持久化失败 JSON 再返回非零退出码 |
| 7. 全量离线自测（Test 01–59） | [final_selftest_offline.txt](./final_selftest_offline.txt) | **58 通过, 0 失败, 1 跳过（exit=0）** | 仅跳过 Test 14（实机 PoE2 进程测试，离线模式按规定排除） |

---

## 六、明确标注的未验证项（需实机 LiveQA 许可后复核）

1. **实机游戏进程测试（Test 14 / LiveQA）**：本次严格遵守离线边界，未启动或附加 `PathOfExile` 进程，未操作真实鼠标/键盘。
2. **实机技能弹速与特定 Boss 不可见机制**：离线模拟器基于声明弹速 `68 cells/s`、命中半径 `2.3` 格与地面预警实体模型；实机不同技能弹速、地形碰撞细粒度及未映射的 Boss 冲锋/扇形动画预警需在后续 LiveQA 中实测校准。
3. **正式发布目录（`publish/`）**：本次未覆盖 `publish/`，待用户确认并关闭当前运行中的 Radar 后再统一重新打包。
