# Manual Live-Game Test Checklist

This checklist tracks verification items that require a live Path of Exile 2 client in an active town or combat zone. Offline simulation and unit tests cannot prove these items alone.

> Hard boundary enforced during refactoring: low-level memory readers (`ProcessHandle`, `MemoryReader`, `Poe2Live`, `Poe2Offsets`, `AobPatterns`, `AobScanner`, `Cheats/*`) and low-level Win32 input (`SendInputNative`) were left untouched.

## Prerequisites

- Run PowerShell as Administrator while Path of Exile 2 is logged into an active town or zone.
- Build the solution first:
  ```powershell
  dotnet build POE2Radar.slnx
  ```
- Confirm automated offline tests pass before running live checks:
  ```powershell
  dotnet exec src\POE2Radar.Overlay\bin\Debug\net10.0-windows\Overlay.dll --selftest
  ```

## 1. Live Memory & Offset Verification

- [ ] **Town Phasing NPC Visibility (`Render.DisableRendering +0x82` vs `Targetable +0x18`)**
  - **Why manual**: During Wave 1 live Test 14 in `G1_town`, all 19 phasing NPC copies (`Una`, `UnaVisitedAct2`, `UnaAfterIronCount`, and siblings) reported `IsTargetable == true` and `MarkerEnabled == 1`. PoE2 appears to hide inactive quest-phase copies via `Render.DisableRendering (+0x82)` or another byte rather than `Targetable (+0x18)`. Updating `Poe2Live.cs` was out of scope for the read-only refactoring boundary.
  - **Command**:
    ```powershell
    dotnet run --project src/POE2Radar.Research/POE2Radar.Research.csproj -- --probe-npc
    ```
  - **Pass criteria**: Compare `Render +0x82` and `NPC +0x00..+0x3F` between the visible NPC standing in `G1_town` and hidden phasing copies. Identify a deterministic byte that is `0` on the visible copy and non-zero on hidden copies, and record the offset for a future `Poe2Live.cs` patch.
  - **Fail criteria**: No distinguishing byte exists in `Render` or `NPC`, requiring a wider component dump via `--entity <hexAddr>` and `--dump <hexAddr>`.

- [ ] **Live `NpcComponent.MarkerEnabled (+0x20)` Exclamation Mark Toggle**
  - **Why manual**: Offline tests simulate `HasQuestMarker`. Live `G1_town` previously showed `MarkerEnabled=1` across all 19 NPC copies before visibility filtering.
  - **Command**:
    ```powershell
    dotnet run --project src/POE2Radar.Research/POE2Radar.Research.csproj -- --probe-npc
    ```
  - **Steps**: Run `--probe-npc` in town with at least one visible NPC displaying an overhead quest exclamation mark and one visible NPC without one. Accept or turn in the quest, then run `--probe-npc` again.
  - **Pass criteria**: `NPC +0x20` (or another identified byte in `NPC +0x00..+0x3F`) flips cleanly when the overhead exclamation mark disappears.
  - **Fail criteria**: All bytes in `NPC +0x00..+0x3F` stay unchanged before and after turning in the quest.

- [ ] **Live High-DPI NPC Dialog Clicking (`ui.selectDialog`)**
  - **Why manual**: Canvas-to-window scaling (`2560x1600` to `WindowWidth x WindowHeight`) passes in offline tests (Tests 16 and 22), but pixel hit accuracy inside PoE2 across windowed and borderless modes at Windows 100%, 125%, and 150% DPI scaling requires live confirmation.
  - **Steps**:
    1. Start Overlay:
       ```powershell
       dotnet run --project src/POE2Radar.Overlay/POE2Radar.Overlay.csproj -- --launched
       ```
    2. Open the dialog for NPC `Una` in `G1_town`.
    3. Verify raw UI node geometry if needed:
       ```powershell
       dotnet run --project src/POE2Radar.Research/POE2Radar.Research.csproj -- --probe-ui --text "Goodbye"
       ```
    4. In the Web Dashboard (`http://localhost:7777`), run `04_verify_underlying_apis.js` in Dry-Run mode.
    5. Optionally edit `04_verify_underlying_apis.js` to set `RUN_LIVE_DIALOG_CLICK = true` and run live (with PoE2 focused) to click `Goodbye`.
  - **Pass criteria**: Dry-Run logs `[PASS] ui.dialogOptions 屏幕坐标落在窗口内` and `UNDERLYING_API_VERIFY_PASS`; live click lands inside the `Goodbye` button and closes the dialog at 100%, 125%, and 150% DPI.
  - **Fail criteria**: Click misses the option button or lands outside the game window bounds.

- [ ] **Live `ServerData` QuestStates Offset Calibration**
  - **Why manual**: `quest.*` currently reads quests from the right-hand Quest Tracker UI (`UiElementTextAndRect.QuestTrackerPanelIndex = 7`). `QuestStateOffsets.ServerDataQuestStatesMap` remains `0` (gated off) until calibrated against an actual quest step transition in memory.
  - **Command**:
    ```powershell
    dotnet run --project src/POE2Radar.Research/POE2Radar.Research.csproj -- --probe-quests
    ```
  - **Steps**: Run `--probe-quests` right before advancing or completing a quest step, advance the quest in game, run `--probe-quests` again, and diff the candidate `StdMap` / `StdVector` entries.
  - **Pass criteria**: One `ServerData` map or vector offset changes deterministically with the quest state transition and decodes matching quest IDs or states.
  - **Fail criteria**: No candidate changes in `ServerData [0x0..0x3000)`, requiring a wider window scan.

- [ ] **Live Session Recording to Offline Replay Verification**
  - **Why manual**: `SnapshotRecorder` and `SessionReplayRuntime` pass end-to-end on synthetic and simulated sessions (Test 23), but real live snapshots contain full-size PoE2 terrain grids, live camera matrices, and real entity metadata.
  - **Steps**: Capture a 30-second live session from `G1_town` through a transition into `G1_2` using `SnapshotRecorder`, then load the resulting `.jsonl` file in `SessionReplayRuntime.LoadFromFile(...)` and run `03_self_test.js` or `04_verify_underlying_apis.js` in Dry-Run mode.
  - **Pass criteria**: Recorder writes valid header and frame lines with RLE terrain emitted once per unique `AreaHash`; `SessionReplayRuntime` replays both zones without deserialization errors, reports `AreasSeen = ["G1_town", "G1_2"]`, and completes with zero real OS inputs.
  - **Fail criteria**: RLE decode length mismatch, missing `CameraMatrix`, or script API exception during replay.

## 2. Live Input, Hotkeys & Untouched Low-Level Modules

- [ ] **Foreground Window Focus, `F6` / `F8` Hotkeys & Input Concurrency**
  - **Why manual**: `SendInputNative` and Win32 `GetForegroundWindow()` were kept untouched. `AutoRuleEngine` (`SendInputNative.TapAsync`) and `ScriptEngine` (`NativeScriptInput`) still share `SendInputNative` without an `InputArbiter`.
  - **Steps**:
    1. Start Overlay with `--launched` and focus the PoE2 window.
    2. Press `F8` to toggle `AutoRuleEngine` on and off; confirm console and Web Dashboard (`GET /api/rules`) stay in sync.
    3. Press `F6` to start `01_campaign_auto.js`, Alt-Tab away from PoE2, then Alt-Tab back, and press `F6` again to stop.
    4. Trigger an auto-flask rule while a movement or combat script is actively running.
  - **Pass criteria**: `F6` starts and stops the script cleanly and calls `ReleaseAll()` (no stuck keys or mouse buttons); unfocused PoE2 pauses script input with `[WAIT]` logs and sends zero OS inputs to other windows; concurrent auto-flask tap does not wedge held movement keys.
  - **Fail criteria**: Stuck key or mouse button after `F6` stop, input leaked to a non-PoE2 foreground window, or `F6` / `F8` unresponsive while focused.

- [ ] **Untouched Low-Level Module Audit Notes (Deferred)**
  - `ProcessHandle.AttachToProcess` (`src/POE2Radar.Core/ProcessHandle.cs`): still opens `PROCESS_VM_WRITE | PROCESS_VM_OPERATION` unconditionally because low-level process handling was out of scope. Plan to split read-only attach from opt-in cheat write elevation in the next phase.
  - `Poe2Live.CameraMatrix` (`src/POE2Radar.Core/Game/Poe2Live.cs`): returns its internal `_camMatrix` array reference. `RadarApp` clones this array when building `ScriptGameSnapshot`, so script threads receive an isolated copy; direct callers of `Poe2Live.CameraMatrix` must clone if retaining the matrix across ticks.
  - `SendInputNative` (`src/POE2Radar.Overlay/Input/SendInputNative.cs`): shared by `AutoRuleEngine` and `NativeScriptInput`. Plan to introduce a unified `InputArbiter` in the next phase to serialize key/mouse ownership.
