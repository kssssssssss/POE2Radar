# PoE2 Auto-Login & Combat Safety — Engineering Lessons & Regression Test Points

本文档记录在 PoE2 1.0.0c 实机（3840×2160 / 225% DPI / 窗口化 `1920×1080` 及任意位置偏移）调试自动登录、选角色、自动战斗与导航过程中踩过的真实坑、实测结论，以及已经固化进自动化离线测试（`--selftest-offline` Test 53 & Test 54）的回归检查点。

---

## 一、核心工程教训（实机踩坑总结）

### 教训 1：绝不能靠「估算比例」盲点，必须优先读 PoE2 实时内存 UI 树
- **踩坑现象**：最初凭经验估算 `Email(0.50, 0.53)`、`Password(0.50, 0.60)`、`Login(0.50, 0.67)`、`Play(0.80, 0.89)`，结果实机全部点偏 120~800 像素（登录按钮直接点进邮箱框，「開始遊戲」按钮实际在底部偏左而非右下角）。
- **实机验证事实（PoE2 1.0.0c，`POE2Radar.Research --probe-login-ui`）**：
  - PoE2 UI 使用**按高度等比缩放的 1600p 虚拟画布**：`scale = clientHeight / 1600.0`（在 `1920×1080` 下 `scale = 0.675`，画布宽为 `2844.4 × 1600`，不是 `2560 × 1600`）。
  - 控件中心映射公式（任意分辨率 / 任意宽高比 / 任意窗口位置误差 `< 1 px`）：
    ```csharp
    scale  = clientHeight / 1600.0;
    localX = Math.Round((node.X + node.Width  * 0.5) * scale);
    localY = Math.Round((node.Y + node.Height * 0.5) * scale);
    screen = (windowClientX + localX, windowClientY + localY);
    ```
  - 实机登录界面（`States[6]`，`login_state_root_control`）：
    | 控件名 | 1600p UI 矩形 `(X, Y, W×H)` | 1080p 中心像素 | 16:9 归一化比例 |
    | --- | --- | --- | --- |
    | `username_textbox` | `(1151, 1019, 542×62)` | `(960, 709)` | `(0.500, 0.6563)` |
    | `password_textbox` | `(1151, 1109, 542×62)` | `(960, 770)` | `(0.500, 0.7125)` |
    | `login_button` | `(1078, 1280, 689×145)` | `(960, 913)` | `(0.500, 0.8453)` |
  - 实机选角色界面（`States[9]`，`character_selection_panel_pc`）：
    | 控件 / 文本 | 深度 | 1600p UI 矩形 `(X, Y, W×H)` | 1080p 中心像素 | 16:9 归一化比例 |
    | --- | --- | --- | --- | --- |
    | `開始遊戲` / `Play` | `d=2` | `(1028, 1419, 125×46)` | `(736, 973)` | `(0.383, 0.901)` |
    | `name_label` (角色行 0) | `d=10` | `(2262, 356, 166×46)` | `(1583, 256)` | `(0.824, 0.237)` |
    | `name_label` 行距 | `d=10` | `ΔY = 160` | `ΔY = 108 px` | `0.100` |

### 教训 2：`LoginState` 与 `SelectCharacterState` 共用根节点名 `login_state_root_control`
- **踩坑现象**：仅凭根节点名 `login_state_root_control` 判定 `IsLoginScreen = true`，且 UI 遍历深度上限设为 `8` 截断了第 `10` 层的角色 `name_label`，导致用户处于选人界面时仍被误判为登录页并去输账密。
- **根治规则**：
  - 选人界面必须通过 `character_selection_panel_pc`、全语种 Play 按钮（`開始遊戲` / `开始游戏` / `Play` / `進入遊戲` / `进入游戏`）及深度 `<= 14` 的 `name_label` 列表识别。
  - 仅在 `!isCharSelectScreen && (usernameBox != null || passwordBox != null || loginButton != null)` 时才判定为 `LoginScreen`。

### 教训 3：绝不能写成线性 `Step 1→9`，必须做成状态驱动收敛器（Observe → Classify → Reconcile）
- **踩坑现象**：线性脚本每次启动都从头执行，已登录处于选角色/排队/游戏中时仍尝试输入账密；游戏弹出错误框（`confirmation_window`，如 `登入錯誤 / 該帳號不存在。`）时无人感知，导致盲点并空等 45 秒超时。
- **根治规则**：
  - 每一拍先观测并归类为明确枚举 `ObservedGameScreen`（`NotRunning` / `WindowStarting` / `WindowMinimized` / `LoginErrorModal` / `CaptchaOrUnlock2FA` / `ConnectingOrQueue` / `LoginScreen` / `CharacterSelectScreen` / `LoadingScreen` / `InGame` / `UnknownUnattached`），并在 Web 顶部实时展示当前状态与下一步操作。
  - 从 `CharacterSelectScreen` / `ConnectingOrQueue` / `InGame` 启动时 **0 次输入账密**，直接收敛到 `InGame`。
  - 提交登录前遇到残留 `confirmation_window` 先点 `action_button` 关闭；提交登录后弹出新 `confirmation_window` 立即携带游戏原文报错中止；遇到 `unlock_interface` / CAPTCHA 立即暂停在 `PausedForCaptchaOr2FA` 交由人工处理。

### 教训 4：高 DPI（225% 4K）与窗口偏移
- **踩坑现象**：WinForms 默认 `SystemAware` 叠加 `SendInput(MOUSEEVENTF_ABSOLUTE | VIRTUALDESK)` 在 225% 缩放（`DPI=216`）下坐标空间错位；拖动窗口后使用旧的 `(wx, wy)` 会点偏。
- **根治规则**：
  - `.csproj` 配置 `<ApplicationHighDpiMode>PerMonitorV2</ApplicationHighDpiMode>`，且 `Program.cs` 首行显式调用 `SetProcessDpiAwarenessContext(PerMonitorV2)`。
  - `SendInputNative.MouseMove` 优先使用与 `ClientToScreen` / `GetCursorPos` 同物理像素坐标系的 `SetCursorPos` + 零位移 `MOUSEEVENTF_MOVE` 触发悬停刷新。
  - 每次点击前实时重读 `GetClientRect + ClientToScreen` 拿到最新 `(wx, wy, ww, wh)`，窗口拖到副屏或任意位置均可准确跟随。

### 教训 5：自动化性能与启动体验
- **踩坑现象**：
  - 逐字符 `TypeText` 在 Windows 默认 15.6ms 定时器粒度下每字耗时 ~62ms，输完账密需 3~4 秒。
  - 每次 `/api/autologin/status` 轮询重复调用 5 次 `Process.GetProcessesByName`，且登录循环每 500ms 调用 `EnumWindows` 扫描 300+ 个窗口，CPU 尖峰严重。
  - `RadarApp` 同步执行 `CheatManager.ScanAndResolve()` 阻塞 `ApiServer` 启动 5~10 秒；PoE2 未启动时 `Overlay.exe` 直接退出，无法从 Web 页面冷启动游戏。
- **根治规则**：
  - `SendInputNative.TypeTextFast` 批量提交最多 32 字符（64 个 `INPUT` 结构），`< 15ms` 打完账密。
  - 缓存游戏 `hwnd` 用 O(1) `IsWindow` 校验，扫描进程合并为单次遍历并节流 `1500ms`；窗口标题检测改为 O(1) `GetForegroundWindow`。
  - `ApiServer` 秒开，`CheatManager.ScanAndResolve()` 放后台异步执行；PoE2 未运行时进入**待机启动器模式**，启动后自动附加并热切换 `AutoLoginService` 至 `[UI-Mem]`。

### 教训 6：鼠标自动让权恢复死锁
- **踩坑现象**：`UserInputYieldTracker` 让权冷却结束后仍拿旧的 `_botX/_botY` 比较，导致用户停手后依然一直判定偏移 >= 28px 而永久无法恢复。
- **根治规则**：触发让权时将基线重新锚定到当前鼠标位置 `_botX = cursorX; _botY = cursorY;`，用户停止移动满冷却时长后平滑恢复控制。

---

## 二、固化自动化回归测试点（`--selftest-offline`）

以下命令可在纯离线环境（零真实游戏进程、零真实 Win32 键鼠输入）完整复验全部测试点：

```powershell
dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest-offline
```

### Test 53 — 战斗生存、墙角导航与鼠标让权
1. **地面/范围预警躲避**：`WorldModel.FindGroundHazards` + `ComputeSafeDodgeTarget` + `HazardDodgePlugin`（Band 2，冷却防连翻）。
2. **死亡检测与自动重生**：`Vitals.IsDead` 阻断喝药与攻击；`DeathRecoveryPlugin`（Band 1）优先检查点、High-DPI 缩放映射、无 UI 时 2.5s 兜底点击。
3. **墙角防卡死**：3 环软离墙代价（10 / 4 / 1 / 0，不封死 1 格窄门）+ `HasClearLineOfSight` + 跳过自身格子的 lookahead。
4. **用户鼠标自动让权与恢复**：5px 抖动不误触发；>=28px 立即让权；放行 Survival 紧急操作；冷却结束后自动恢复（防止旧基线死锁）；按住 `Alt` 立即让权。

### Test 54 — 自动登录全链路、安全性与实机教训回归
1. **DPAPI 加密与零明文泄露**：`DpapiSecretBox` 加解密闭环；`auto_login.json` 落盘不含明文密码；日志、`MessageEn/Zh`、`LastError` 与所有 HTTP 响应均不含明文密码。
2. **完整状态机与性能回归**：模拟完整启动→输入→登录→选人→进图耗时 `< 1500ms`。
3. **CAPTCHA / 2FA 安全暂停**：系统提示或 `unlock_interface` 立即进入 `PausedForCaptchaOr2FA` 且 0 点击。
4. **窗口尺寸校验与一键调整**：未附加内存时尺寸不符（`1280×800` vs `1920×1080`）0 点击中止并报双语精确尺寸；开启 `AutoResizeWindow` 自动调整恢复。
5. **交互式 F2 校准与定位测试**：`CaptureCursorForTarget` 精确计算归一化坐标与角色行距；越界拒绝；`TestPoint` 仅移动鼠标不点击。
6. **实机 PoE2 1.0.0c 坐标映射与旧配置自动迁移**：验证 `username_textbox (960,709)`、`password_textbox (960,770)`、`login_button (960,913)`、`開始遊戲 (736,973 @ 1080p / 981,1298 @ 1440p / 491,649 @ 720p)`、深度 10 角色 `name_label (1567,364)`，以及旧版估算默认配置自动迁移。
7. **窗口任意偏移 + 弹窗快退与残留关闭**：窗口偏移至 `(2150, 310)` 时每次点击精确平移；登录前残留弹窗点击 `action_button` 关闭；提交登录后弹出 `登入錯誤 / 該帳號不存在。` 在 `< 2s` 内快速中止且不点选人界面。
8. **状态驱动中段接入（防重复输账密）**：直接从 `CharacterSelectScreen`（即使未配置账密）或 `ConnectingOrQueue` 启动时 `TypedTexts.Count == 0`，按 `CharacterName="MockStormweaver"` 精准点击 `Char[1]` 与 `開始遊戲` 进游戏。
9. **全套 HTTP 接口 E2E**：覆盖 `GET/POST /api/autologin/config`、`GET /api/autologin/detect-exe`、`GET /api/autologin/window-check`、`POST /api/autologin/resize-window`、`POST /api/autologin/test-point`、`POST /api/autologin/start`、`GET /api/autologin/status`、`POST /api/autologin/stop`。
