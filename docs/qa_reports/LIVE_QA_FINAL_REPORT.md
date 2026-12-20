# POE2Radar 第一章脚本实机测试与自动复测总报告

**实机是否运行：否（已由预检阻断，详见下方实机阻塞条件）｜角色是否参与：否｜Radar 成功重启次数：隔离离线测试实例 8 次（实机 0 次）｜游戏是否一直为同一进程：是（`PathOfExile` PID `33788`，启动时间 `2026-12-18T23:17:08.8778606+08:00` 全程未变）**

---

## 1. 四个核心现象诊断与修复前后对照（离线严格可致死模拟器实测）

> 声明：下表全部数据为**隔离离线可致死模拟器**实测结果（`measured`），参数为合成测试参数，不等同于游戏真实数值。未在实机角色上运行，实机表现标记为**未验证**。

| 现象 | 已复现证据与根因（离线实测） | 修复前基线指标 | 修复后候选指标 | 剩余疑点 / 未验证项 |
| --- | --- | --- | --- | --- |
| **贴脸** | 1) `BuildApi` 与 `CombatApi` 将零耗蓝普攻默认绑定 `LMB`，与 `moveKey="LMB"` 冲突；低蓝时左键直接把角色拉向怪物（`C7-A` 左键移动 26 次，贴脸至 `0.0` 格）。2) `campaign_act1.js` 的 `clearNearbyIfNeeded` 先于 `engageMatchingBoss`（`C7-B` 误入 `clearNearby`），且 `engageMatchingBoss` 在 `dist > 28` 时主动走到 `18` 格。3) `CombatApi` 施法失败时无条件触发 `_stepToward`。 | `C7-A`: `closeIn=16`, `minDist=0.0`, `leftClickMoves=26`<br>`C7-B`: `branch=clearNearby`<br>12 种子配对: `closeIns=23` | `C7-A`: `closeIn=0`, `minDist=30.0`, `hits=5/5`<br>`C7-B`: `branch=fightBoss`, `minDist=34.0`<br>12 种子配对: `closeIns=0` | 实机中用户游戏内按键槽位若未将普攻绑定至 `T`（或技能栏自定义键位），需实机确认键位映射。 |
| **射偏** | 1) 验证旧 `OfflineSimulatorRuntime` 存在反方向瞄准自动吸附误判命中（`LegacyOppositeAimBug=True`）。2) `CombatApi.fightBoss` 在 `PerformBossOrbitStrafe` + `Sleep(100)` 后继续使用环绕前的过期 `target` 坐标攻击，导致高速横移 Boss 落空。 | 12 种子配对: 命中率 `85.7%` (`96/112`, `miss=16`, `wrong=0`)<br>`C8` 反方向对照: `0/1` 命中（严格判定生效） | 12 种子配对: 命中率 `100.0%` (`96/96`, `miss=0`, `wrong=0`)<br>`C8`: `hits=8/8`, `miss=0` | 实机投射物飞行速度、真实相机矩阵偏移与网络延迟未实机验证。 |
| **停顿** | 1) `SelectRotationSkill` 在全部技能蓝量不足或冷却中时退回 `rotation[0]` 反复无效施法（`C6` 触发 `9` 次无效尝试）。2) `fightBoss` 危险躲避余量高达 `9.5~10.0` 格，远超单次 8 格翻滚位移，导致单次预警反复触发 16~25 次连续闪避。 | `C6`: `hits=1/9`, `idleMax=1097ms`<br>`C9`: `idleMax=830ms`<br>12 种子配对: `maxIdle=4362ms`, `avgKill=8993.2ms` | `C6`: `hits=0/0`（无无效施法/无贴脸）<br>`C9`: `idleMax=225ms`<br>12 种子配对: `maxIdle=272ms`, `avgKill=5367.0ms` | 实机帧率抖动、技能真实前后摇与鼠标让行恢复延迟未实机验证。 |
| **Boss 战先阵亡** | 1) 低蓝触发 `LMB` 贴脸把角色拉入贝拉近战与冰爆区，7045ms 阵亡于近战重击（`C1-D`）。2) `WorldModel.ComputeSafeDodgeTarget` 仅采终点与中点，且全图被危险覆盖时仍返回危险内坐标（`C3-B` 虚报安全）。3) `CombatApi.fightBoss` 在指定 Boss 死亡后静默切换其他 Boss；`campaign_act1.js` 的 `G1_15` 把 `Candlemass` 与 `Geonor` 共用 `a1_geonor_killed` 里程碑（`C5` 误记通关）。 | `C1-D`: `died=True`, `bossKilled=False`, `minDist=3.7`, 阵亡于 `7045ms`<br>`C3-B`: `falselyClaimedSafe=True`<br>`C5`: `falseGeonorMarked=True`<br>矩阵通过: `7/14` | `C1-D`: `died=False`, `bossKilled=True`, `minDist=24.6`, `hits=6/6`<br>`C3-B`: 返回 `null`（零虚报）<br>`C5`: `falseGeonorMarked=False`<br>矩阵通过: `14/14`（3× 确定性通过） | 实机 Boss 真实预警技能元数据识别覆盖率与多阶段不可选中判定未实机验证。 |

---

## 2. 实机阻塞条件（需用户处理后方可开启实机环节）

`tools/LiveQaController.ps1 -Action preflight -Mode live` 实测检出以下 4 项硬性阻塞，控制器自动拒绝进入实机模式（退出码 `2`），未触碰任何非受管进程或游戏窗口：

1. **非受管端口 7777 实例占用（Rule 3.1）**：当前已有非受管实例 `LocufoNaqal`（PID `30432`，通过 Windows `http.sys` 监听 `localhost:7777`）。禁止接管、强杀或并行启动。需用户手动关闭现有 Radar 实例。
2. **角色位于城镇而非野外战斗区（Rule 1）**：`GET http://localhost:7777/state` 实测 `areaCode="G1_town"`（`areaLevel=15`）。禁止跨区推进剧情。需用户手动将角色移动到第一章待测野外/Boss 区域。
3. **非永久死亡模式（Hardcore）无法从当前遥测核实（Rule 1）**：当前 `/state` 接口未暴露角色所属赛季/专家模式标记。需用户确认该角色为非专家模式或在核心遥测中补齐赛季模式读取。
4. **管理员权限阻塞（Rule 2）**：当前 Shell `IsAdmin=False`，而 `app.manifest` 要求 `requireAdministrator`。未弱化清单，未反复弹 UAC。需用户以管理员权限启动控制器终端执行实机测试。

---

## 3. 版本与脚本 SHA-256 摘要（保护正式 `publish/`）

- `publish/config/scripts/campaign_act1.js`（未修改）：`A56F60363266E910262DF1E71DDEDB8B9A73B3E5F08CFE48EE8B6E2393487E47`
- `src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js`：
  - 基线摘要：`A56F60363266E910262DF1E71DDEDB8B9A73B3E5F08CFE48EE8B6E2393487E47`
  - 修复后摘要：`58C2C9CB625105137C4746C3B6F590D0342B9FA27BB921A4392F3994981C5580`
- 未运行覆盖 `publish/` 的发布脚本，未执行 `git commit` 或 `git push`。

---

## 4. 基线可复现失败样例与 `C1-D` 异常至阵亡时间线

可离线重放的完整失败样例 JSON 已归档：
- 基线失败样例：[reproducible_failure_sample_baseline.json](reproducible_failure_sample_baseline.json)
- 完整基线基准：[baseline_act1_combat.json](baseline_act1_combat.json)
- 完整修复后基准：[after_fix_act1_combat.json](after_fix_act1_combat.json)

`C1-D`（`G1_2` 腐烂贝伊拉，初始低蓝 `4/100`，`HP=110`）基线阵亡时间线（虚拟时钟）：
- `0ms ~ 520ms`：低蓝触发 `LMB` 普攻，角色被左键拉近 Boss。
- `520ms`：预警 `#2041`（`IceExplosion`, `r=10`）可见，玩家距中心 `22.9` 格。
- `1030ms`：触发翻滚，位置 `(58.5, 72.4)`；`1360ms` 躲过 `#2041`。
- `1920ms`：预警 `#2042`（`r=9`）出现在玩家脚下 `(63.2, 72.1)`；`1985ms` 翻滚至 `(68.9, 66.4)`，`2815ms` 再次翻滚至 `(78.4, 56.9)`。
- `4655ms`：`LMB` 持续将角色拉入近战，`DAMAGE -48`（`hp=62/110`）。
- `5755ms`：`DAMAGE -48`（`hp=14/110`）。
- `7045ms`：`DAMAGE -48`（`hp=0/110`），`PLAYER_DIED fatal=melee:Metadata/Monsters/Boss/HagWitch_Beira@7045ms`。
- 修复后同场景同种子：零贴脸（`minDist=24.6`），`600ms` 内 `6/6` 命中击杀贝伊拉，`HP=100%`。

---

## 5. 独立控制器与真实多进程演练结果（`10 / 10` 通过）

演练报告 JSON：[offline_drills_report.json](offline_drills_report.json)｜预检 JSON：[preflight_latest.json](preflight_latest.json)｜D9 合成回归件：[drill9_synthetic_regression.json](drill9_synthetic_regression.json)

| 演练项 | 性质 | 结果 | 实测证据 |
| --- | --- | --- | --- |
| `D0` 假宿主实例标识不匹配拒绝 | 假宿主协议演练 | **PASS** | 返回 `impostor-instance-B`，身份守卫拒绝（`instance_id_mismatch_or_unreachable`） |
| `D1` 真实隔离进程完整生命周期 | 真实隔离 Overlay | **PASS** | 拒绝内联代码 `403`、非白名单 `403`、缺 `dryRun` `400`；白名单运行 `200`；`StopVerified` `200/workerExited=True`；`Local\` 命名事件优雅退出并释放端口；启动前后二进制 SHA-256 一致 |
| `D2` 线程迟迟不退出诚实回报 | 真实隔离 Overlay | **PASS** | `--simulate-stuck-stop-ms 2600` 下首次 `POST /api/scripts/stop` 返回 `504 workerExited=False`，不谎报停止；退出后二次停止 `200` |
| `D3` 端口被非受管进程占用拒绝 | 端口占用演练 | **PASS** | 检测到非受管监听后拒绝接管/强杀/并行启动（`port_occupied_refused`） |
| `D4` PID 复用保护 | 身份守卫演练 | **PASS** | 同 PID 但启动时间不匹配被拒绝（`pid_reused_start_time_mismatch`） |
| `D5` 控制器失联死人开关超时 | 真实隔离 Overlay | **PASS** | 停止刷新 `--heartbeat-file` 后 2 秒超时自停，`SelfExited=True PortReleased=True` |
| `D6` 停止锁 `abort.flag` 跨重启保持 | 真实隔离 Overlay | **PASS** | 重启新实例后 `/api/qa/info` `abortFlagActive=True`，`/api/scripts/run` 返回 `423` |
| `D7` 候选启动失败自动单次回退 | 真实隔离 Overlay（合成损坏） | **PASS** | 损坏候选启动失败并确认退出后，自动回退一次至上一通过版本且脚本保持停止（`scriptRunning=False`） |
| `D8` 宿主能力边界副作用拦截 | 真实隔离 Overlay | **PASS** | 脚本调用 `combat.setAutoRules(true)` 被边界拦截，`blockedCount=1`，`autoRulesEnabled=False`，本轮自动终止 |
| `D9` 全流程自动闭环演练 | 真实隔离 Overlay（**明确标注：合成故障**） | **PASS** | Round 1 发现合成失败 `FAIL:SYNTHETIC_CLOSE_IN` -> 生成回归件 -> 优雅停旧实例 -> 启动新版本新实例（独立 `instanceId` 与 `scriptSha256`）-> Round 2 复测 `PASS` -> 优雅停机 |

---

## 6. 主要代码改动清单

- **QA 测试宿主、副作用守卫与诚实停机**：
  - [ScriptTestGuard.cs](../../src/POE2Radar.Overlay/Scripting/ScriptTestGuard.cs)（新增）
  - [ScriptSession.cs](../../src/POE2Radar.Overlay/Scripting/ScriptSession.cs)、[ScriptEngine.cs](../../src/POE2Radar.Overlay/Scripting/ScriptEngine.cs)（`StopVerified`、`WorkerExited`、`ScriptSha256`、`SimulateStuckStopMs`）
  - [ScriptHostContext.cs](../../src/POE2Radar.Overlay/Scripting/Api/ScriptHostContext.cs)、[ScriptHostApi.cs](../../src/POE2Radar.Overlay/Scripting/ScriptHostApi.cs)、[CombatApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/CombatApi.cs)、[BuildApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/BuildApi.cs)、[LootApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/LootApi.cs)、[InputAndUiApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/InputAndUiApi.cs)、[NavigationApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/NavigationApi.cs)（宿主能力边界拦截）
  - [ApiServer.cs](../../src/POE2Radar.Overlay/Web/ApiServer.cs)、[RadarApp.cs](../../src/POE2Radar.Overlay/RadarApp.cs)、[Program.cs](../../src/POE2Radar.Overlay/Program.cs)（`/api/qa/info`、白名单/禁内联/显式 `dryRun`/`423` 中止锁、`--offline-test-host`、`Local\` 命名退出事件与心跳监视器）
- **严格可致死模拟器与第一章基准**：
  - [StrictCombatSimulator.cs](../../src/POE2Radar.Overlay/Simulation/StrictCombatSimulator.cs)（新增）
  - [Act1CombatBenchmark.cs](../../src/POE2Radar.Overlay/Simulation/Act1CombatBenchmark.cs)（新增）
  - [ScriptSelfTest.cs](../../src/POE2Radar.Overlay/Scripting/ScriptSelfTest.cs)（新增第 57 组离线自测）
- **第一章远程战斗四项根因修复**：
  - [WorldModel.cs](../../src/POE2Radar.Core/Domain/WorldModel.cs)（全路径采样、8/12/16 格可执行距离、危险内零虚报）
  - [BuildApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/BuildApi.cs)（普攻零耗蓝兜底改绑非移动键 `T`）
  - [CombatApi.cs](../../src/POE2Radar.Overlay/Scripting/Api/CombatApi.cs)（无技能返回 `null`、施法失败不盲目贴脸、环绕后重读实时目标坐标、严格 Boss ID 匹配、合理躲避余量）
  - [campaign_act1.js](../../src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js)（Boss 优先进入 `fightBoss`、射程内不再强行贴近 18 格、`G1_15` 分离 `Candlemass` 与 `Geonor` 里程碑）
- **独立本地控制器**：
  - [LiveQaController.ps1](../../tools/LiveQaController.ps1)（新增）
  - [liveqa.config.example.json](../../tools/liveqa.config.example.json)（新增）

---

## 7. 真实执行命令与复跑指引

```powershell
# 1. JS 语法检查与全方案编译（0 警告 0 错误）
node --check src\POE2Radar.Overlay\Scripting\BuiltInScripts\campaign_act1.js
dotnet build POE2Radar.slnx

# 2. 全量离线自动化测试套件（含第 22、44、53、55、56 与新增第 57 组）
# 实测结果：56 通过, 0 失败, 1 跳过（14. Live PoE2 Process 按 --selftest-offline 规范跳过）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest-offline

# 3. 第一章严格可致死战斗专项基准（14 矩阵 + 3x 确定性 + 12 配对种子）
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --qa-combat-bench docs\qa_reports\after_fix_act1_combat.json after_fix

# 4. 独立控制器实机预检（只读核验，不改动任何进程）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\LiveQaController.ps1 -Action preflight -Mode live

# 5. 独立控制器 10 项真实多进程离线演练（D0~D9，实测 10/10 通过）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\LiveQaController.ps1 -Action drill
```

## 8. 最终运行状态
- 受管隔离测试实例：全部已验证退出，测试端口全部释放，无残留进程。
- 非受管进程 `LocufoNaqal`（PID `30432`）：全程未触碰，维持原状。
- 游戏进程 `PathOfExile`（PID `33788`，`StartTime=2026-12-18T23:17:08.8778606+08:00`）：全程未退出、未重登、未切换角色。
