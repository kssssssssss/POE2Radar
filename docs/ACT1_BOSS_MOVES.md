# 第一章 Boss 招式与预判

[招式库](../src/POE2Radar.Overlay/Combat/act1_boss_moves.json)按地图代码和怪物完整 Metadata 匹配。[第一章路线](https://poe2db.tw/us/Act_1)用于核对范围。每种形态的 source 指向 POE2DB 原页面。采集器读取技能卡片和页面内的 skillList，按技能 ID 关联，保留原始技能类型、部分伤害与格挡标记、攻击倍率、攻击时间、施法时间和冷却时间。缺失字段留空。同名技能跨形态可复用。

| 常规首领 | 技能引用（含附属实体） | 有估算形状的引用 |
|---|---:|---:|
| 米勒 | 19 | 7 |
| 贝伊拉 | 21 | 3 |
| 吞噬兽 | 37 | 1 |
| The Brambleghast | 9 | 1 |
| 锈蚀之王 | 28 | 1 |
| 腐烂德鲁伊 | 12 | 1 |
| 拉克兰 | 16 | 2 |
| 德雷文 | 15 | 2 |
| 阿西尼亚 | 22 | 7 |
| The Crowbell | 35 | 9 |
| 雾中之王 | 38 | 3 |
| 刽子手 | 19 | 4 |
| Candlemass | 17 | 1 |
| 吉奥诺（含腐化狼） | 61 | 13 |
| **合计** | **349** | **55** |

另收录征服者区域 3 位首领的 35 条引用及 3 个具名遭遇的 13 条引用。合计 28 条形态或附属实体记录，397 条引用，370 个不同技能 ID。召唤、触发和移动子动作都可能占据单独一行。[吉奥诺人形页面](https://poe2db.tw/us/Count_Geonor)中的 BaronBossHumanFormWolf 技能列表为空，保留原样。[腐化狼](https://poe2db.tw/us/Geonor%2C_the_Putrid_Wolf)单独收录。未合并地图、残酷和独立挑战的变体。

## 战斗引擎如何使用

新版宿主将 JSON 嵌入程序集。战斗时无网络请求。现有剧情脚本调用 combat.fightBoss 或 combat.clearNearby 时进入 UnifiedCombatService，沿用 dodgeHazards 和战斗配置中的 Evasion.Enabled。脚本可以只读查询。

```js
const moves = combat.getBossMoves("Metadata/Monsters/SwollenMiller/SwollenMillerBoss", "G1_1");
log(JSON.stringify(moves.filter(m => m.id === "SwollenMillerSlam")));
log(JSON.stringify(combat.getLastTraces(5)));
```

省略第二个参数时使用当前区域。未知区域或形态返回空数组。kind 和 estimatedShape 是本地分类和近似形状。原始的 attackMs、castMs 和 cooldownMs 都不用于倒推命中帧。

1. 有技能 ID 对应的名称、有效动作阶段、时间和目标时，优先采用观察到的攻击形状。形状缺失时，仅对有模板的 61 条引用尝试估算。默认圆形半径 6 格、直线半宽 4 格、扇形半角 25 度，预警窗口 420 毫秒。模板只是初值，仍需实测。
2. 只有移动信号时，对已知具备冲锋或跳跃的形态检查连续三帧的位置、速度方向、预计交会时间及垂直距离。仅当投射物路径最后一段精确匹配在场首领的投射物技能 ID 时，才进入招式库的弹道预测。原有地面危险识别仍然生效。
3. 已观测到的地面危险优先。规划器同时检查预测区域、地形和怪物密度。预测攻击会检查实际翻滚半径内的落点，必要时改为走位。超过 180 毫秒的已知过期快照、失焦、换图、死亡会停用或重置预测。
4. 在 hazardState 中搜索 BossForecast。motion 表示轨迹推测，estimated 表示形状估算，eta 是预计剩余毫秒。dispatchAccepted 仅表示动作已提交。ForecastUnconfirmed(left_path) 表示人物离开了预测区域，无法单凭这个结果确认免伤。

## 更新和离线回归

在项目根目录使用 PowerShell 7、Python 3.10 或更高版本和 .NET 10。刷新默认依次下载 21 张公开页面。离线模式从临时目录 Poe2DB-BossCache 读取上次缓存。页面结构、形态或技能关联异常时中止生成，保留旧库。版本新增首领需要审核 tools/boss_moves.py 中的名单、模板和测试基线。

```powershell
./tools/Update-BossMoves.ps1
# 已有缓存时可单独执行下一行
./tools/Update-BossMoves.ps1 -Offline
dotnet build src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -c Debug
$dll = "src/POE2Radar.Overlay/bin/Debug/net10.0-windows/Overlay.dll"
dotnet exec $dll --qa-combat-reaudit-fixes "$env:TEMP/poe2boss-replay.json" boss-moves
dotnet exec $dll --qa-combat-bench "$env:TEMP/poe2boss-bench.json" boss-moves
```

两条回归命令使用模拟输入。实机动作名称、投射物路径、范围、前摇和网络延迟仍需单独校验。更新数据库后须重新构建宿主。仅热加载 JavaScript 不会替换嵌入资源。

数据来源为 [PoE2DB](https://poe2db.tw/us/Act_1)，原站注明 [CC BY-NC-SA 3.0](https://creativecommons.org/licenses/by-nc-sa/3.0/)。游戏数据来自 Grinding Gear Games。此处整理为可查询的数值与标识表，另加本地分类及范围估算。
