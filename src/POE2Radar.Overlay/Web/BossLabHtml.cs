using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Web;

public static class BossLabHtml
{
    public static string Render()
        => BuildPage(embeddedReplayJson: null, title: "POE2Radar 模拟Boss房 · 2D动画回放 & 策略实验室");

    public static string RenderStandalone(BossArenaReplayData data)
    {
        var json = BossArenaTrainingLab.SerializeReplayJson(data)
            .Replace("</", "<\\/", StringComparison.Ordinal)
            .Replace("\u2028", "\\u2028", StringComparison.Ordinal)
            .Replace("\u2029", "\\u2029", StringComparison.Ordinal);
        var title = $"POE2 Boss 战斗回放 - {data.Boss.NameZh} ({data.Player.ClassName} Lv{data.Player.Level})";
        return BuildPage(embeddedReplayJson: json, title: title);
    }

    private static string BuildPage(string? embeddedReplayJson, string title)
    {
        var safeTitle = System.Net.WebUtility.HtmlEncode(title);
        var payload = string.IsNullOrEmpty(embeddedReplayJson) ? "null" : embeddedReplayJson;
        return PageTemplate
            .Replace("__BOSS_LAB_TITLE__", safeTitle, StringComparison.Ordinal)
            .Replace("__BOSS_LAB_EMBEDDED_JSON__", payload, StringComparison.Ordinal);
    }

    private const string PageTemplate = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>__BOSS_LAB_TITLE__</title>
<style>
*{box-sizing:border-box;margin:0;padding:0}
:root{
  --bg:#0d0e15;--panel:#151722;--panel2:#1b1e2c;--border:#2b3045;
  --text:#e4e8f4;--muted:#8d99b5;--gold:#ffd166;--cyan:#38d9ff;
  --red:#ff5263;--green:#4ee694;--purple:#c45bff;--orange:#ff8a3d;
}
body{background:var(--bg);color:var(--text);font-family:'Microsoft YaHei UI','Segoe UI',system-ui,sans-serif;padding:12px 14px;min-height:100vh}
.topbar{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;margin-bottom:10px;padding-bottom:8px;border-bottom:1px solid var(--border)}
.brand{display:flex;align-items:center;gap:10px;flex-wrap:wrap}
.brand h1{font-size:17px;color:var(--gold);letter-spacing:0.3px}
.mode-pill{font-size:11px;padding:2px 9px;border-radius:12px;background:#24293d;border:1px solid #3f4b6e;color:#9fc5ff;font-weight:bold}
.mode-pill.offline{background:#2d2240;border-color:#6846a3;color:#d6b8ff}
.nav{display:flex;gap:6px;align-items:center;flex-wrap:wrap}
.nav-link{padding:4px 11px;border-radius:5px;background:#1e2233;border:1px solid #353e5c;color:#c7daf8;text-decoration:none;font-size:12px}
.nav-link:hover{background:#2a314a;color:#fff}
.summary-strip{display:flex;gap:8px;align-items:center;flex-wrap:wrap;background:var(--panel);border:1px solid var(--border);border-radius:8px;padding:8px 12px;margin-bottom:10px}
.outcome-badge{padding:4px 11px;border-radius:6px;font-size:13px;font-weight:800;letter-spacing:0.3px}
.outcome-win{background:#153d29;border:1px solid #2d8f5c;color:#7dffb3}
.outcome-dead{background:#471820;border:1px solid #a83244;color:#ff94a0}
.outcome-timeout{background:#423314;border:1px solid #a67c24;color:#ffd87a}
.kpi{background:var(--panel2);border:1px solid #282d42;border-radius:6px;padding:4px 9px;display:flex;flex-direction:column;min-width:86px}
.kpi .kl{font-size:10px;color:var(--muted)}
.kpi .kv{font-size:13px;font-weight:700;color:#eef3ff;font-family:Consolas,'Cascadia Code',monospace}
.layout{display:grid;grid-template-columns:minmax(0,1fr) 396px;gap:12px;align-items:start}
@media(max-width:1120px){.layout{grid-template-columns:1fr}}
.stage-card{background:var(--panel);border:1px solid var(--border);border-radius:8px;overflow:hidden;display:flex;flex-direction:column}
.canvas-wrap{position:relative;width:100%;height:610px;background:#090a10;overflow:hidden}
@media(max-width:720px){.canvas-wrap{height:440px}}
#arenaCanvas{width:100%;height:100%;display:block}
.canvas-loading{position:absolute;inset:0;display:none;align-items:center;justify-content:center;background:rgba(9,10,16,0.72);color:var(--gold);font-size:15px;font-weight:bold;z-index:5}
.canvas-loading.show{display:flex}
.controls-bar{display:flex;align-items:center;gap:6px;flex-wrap:wrap;padding:8px 10px;background:#12141f;border-top:1px solid var(--border)}
.btn{padding:5px 11px;border:1px solid #394261;background:#202538;color:#dce6ff;border-radius:5px;cursor:pointer;font-size:12px;font-weight:600;transition:background 0.12s,border-color 0.12s}
.btn:hover{background:#2d3550;border-color:#5a6ca0}
.btn:disabled{opacity:0.45;cursor:not-allowed}
.btn-play{background:#1d4e38;border-color:#348f65;color:#99ffc9;min-width:78px}
.btn-play:hover{background:#256448}
.btn-run{background:linear-gradient(135deg,#9a6914,#c98c1c);border-color:#ffd166;color:#fff8e0;font-weight:800;padding:7px 14px;font-size:13px;width:100%}
.btn-run:hover{background:linear-gradient(135deg,#b57c18,#dfa026)}
.speed-group{display:inline-flex;border:1px solid #353e5c;border-radius:5px;overflow:hidden}
.spd-btn{padding:4px 8px;background:#1a1e2e;border:none;border-right:1px solid #2e3650;color:#aab6d4;cursor:pointer;font-size:11px;font-family:Consolas,monospace}
.spd-btn:last-child{border-right:none}
.spd-btn:hover{background:#272e45;color:#fff}
.spd-btn.active{background:#34518a;color:#fff;font-weight:bold}
.toggles{display:flex;gap:10px;align-items:center;margin-left:auto;font-size:11px;color:#b4c0dc;flex-wrap:wrap}
.toggles label{display:inline-flex;align-items:center;gap:4px;cursor:pointer;user-select:none}
.scrubber-box{padding:8px 12px 10px;background:#10121b;border-top:1px solid #24293b}
.scrubber-meta{display:flex;justify-content:space-between;align-items:center;font-size:11px;color:var(--muted);margin-bottom:5px;font-family:Consolas,'Cascadia Code',monospace}
.scrubber-track{position:relative;height:28px;background:#1a1e2c;border:1px solid #303852;border-radius:5px;cursor:pointer;user-select:none;overflow:hidden}
.scrubber-fill{position:absolute;left:0;top:0;bottom:0;background:linear-gradient(90deg,rgba(56,217,255,0.22),rgba(255,209,102,0.25));pointer-events:none}
.scrubber-markers{position:absolute;inset:0;pointer-events:none}
.scrubber-head{position:absolute;top:0;bottom:0;width:3px;background:#fff;box-shadow:0 0 8px #38d9ff;pointer-events:none;transform:translateX(-1.5px)}
.scrubber-tip{position:absolute;bottom:34px;transform:translateX(-50%);background:#0c0e16;border:1px solid #4c5a82;color:#e6efff;padding:3px 7px;border-radius:4px;font-size:11px;white-space:nowrap;pointer-events:none;display:none;z-index:8}
.marker-legend{display:flex;gap:12px;align-items:center;margin-top:5px;font-size:11px;color:var(--muted);flex-wrap:wrap}
.dot-leg{display:inline-block;width:8px;height:8px;border-radius:2px;margin-right:4px;vertical-align:middle}
.sidebar{display:flex;flex-direction:column;gap:10px}
.card{background:var(--panel);border:1px solid var(--border);border-radius:8px;padding:10px 12px}
.card-hdr{display:flex;align-items:center;justify-content:space-between;gap:6px;margin-bottom:8px;padding-bottom:5px;border-bottom:1px solid #24293c}
.card-hdr h2{font-size:13px;color:#8cc4ff;font-weight:700}
.form-row{display:grid;grid-template-columns:1fr 1fr;gap:8px;margin-bottom:8px}
.field{display:flex;flex-direction:column;gap:3px}
.field label{font-size:11px;color:#9eaac4;display:flex;justify-content:space-between}
.field select,.field input[type=number]{background:#0f111a;border:1px solid #353e5c;color:#eef3ff;padding:5px 7px;border-radius:5px;font-size:12px;width:100%}
.seed-wrap{display:flex;gap:4px}
.seed-wrap input{flex:1}
.slider-row{display:flex;flex-direction:column;gap:2px;margin-bottom:7px}
.slider-top{display:flex;justify-content:space-between;font-size:11px;color:#b8c4de}
.slider-val{color:var(--gold);font-family:Consolas,monospace;font-weight:700}
.slider-row input[type=range]{width:100%;accent-color:#ffd166;cursor:pointer}
.chk-line{display:flex;align-items:center;gap:7px;font-size:12px;color:#d6e0f5;margin:6px 0 9px;cursor:pointer}
.btn-row{display:flex;gap:6px;margin-top:6px}
.note-box{margin-top:8px;background:#111420;border:1px solid #2a324a;border-left:3px solid var(--gold);border-radius:5px;padding:7px 9px;font-size:11px;line-height:1.5;color:#c9d4ec}
.note-box .nlbl{color:var(--gold);font-weight:bold}
.note-box .ng{color:#79e0ff}
.telemetry-tbl{width:100%;border-collapse:collapse;font-size:11px}
.telemetry-tbl th{text-align:left;padding:4px 5px;background:#10121c;color:#8cc4ff;border-bottom:1px solid #2b3248}
.telemetry-tbl td{padding:4px 5px;border-bottom:1px solid #22273a;font-family:Consolas,monospace}
.telemetry-tbl td:first-child{font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;max-width:138px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.row-fatal{background:rgba(255,65,85,0.14);color:#ffb3bc}
.row-hit{color:#ffd899}
.row-clean{color:#8bf2b8}
.ev-filters{display:flex;gap:4px;flex-wrap:wrap;margin-bottom:6px}
.ev-fbtn{padding:2px 8px;border-radius:10px;border:1px solid #343d58;background:#1a1e2e;color:#aab6d4;font-size:11px;cursor:pointer}
.ev-fbtn.active{background:#2d4a7a;border-color:#78b4ff;color:#fff;font-weight:bold}
.ev-log{max-height:245px;overflow-y:auto;display:flex;flex-direction:column;gap:3px;padding-right:2px}
.ev-item{display:flex;align-items:center;gap:6px;padding:4px 7px;border-radius:4px;background:#121520;border-left:3px solid #485478;cursor:pointer;font-size:11px;transition:background 0.1s}
.ev-item:hover{background:#1f2538}
.ev-item.active{background:#263454;box-shadow:inset 0 0 0 1px #78b4ff}
.ev-t{color:#8694b4;font-family:Consolas,monospace;min-width:48px;flex-shrink:0}
.ev-tag{padding:1px 5px;border-radius:3px;font-size:10px;font-weight:700;flex-shrink:0}
.ev-txt{color:#dce4f7;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.ev-hit{border-left-color:var(--red)}.ev-hit .ev-tag{background:#4d1a24;color:#ff8f9b}
.ev-death{border-left-color:#ff1e42;background:#261018}.ev-death .ev-tag{background:#731224;color:#ffd0d6}
.ev-dodge{border-left-color:var(--cyan)}.ev-dodge .ev-tag{background:#123847;color:#7cf0ff}
.ev-skill{border-left-color:var(--orange)}.ev-skill .ev-tag{background:#422814;color:#ffc180}
.ev-phase{border-left-color:var(--gold)}.ev-phase .ev-tag{background:#473812;color:#ffe28a}
.ev-kill{border-left-color:var(--green)}.ev-kill .ev-tag{background:#14422a;color:#8bffbe}
.err-banner{display:none;background:#471820;border:1px solid #a83244;color:#ffb4bd;padding:7px 10px;border-radius:6px;font-size:12px;margin-bottom:8px}
.err-banner.show{display:block}
.param-chips{display:flex;flex-wrap:wrap;gap:5px;margin-bottom:6px}
.pchip{background:#111420;border:1px solid #2f3854;border-radius:4px;padding:3px 7px;font-size:11px;color:#cfe0ff;font-family:Consolas,monospace}
.lab-tabs{display:grid;grid-template-columns:1fr 1fr;gap:4px;margin-bottom:9px;background:#10121b;padding:3px;border-radius:6px;border:1px solid #282e45}
.lab-tab{padding:6px 8px;border:none;border-radius:4px;background:transparent;color:#9aa7c4;font-size:12px;font-weight:700;cursor:pointer}
.lab-tab:hover{color:#fff}
.lab-tab.active{background:#263759;color:#ffd166;box-shadow:inset 0 0 0 1px #4b689c}
.bb-list{max-height:255px;overflow-y:auto;display:flex;flex-direction:column;gap:5px}
.bb-item{padding:7px 9px;border-radius:6px;background:#121520;border:1px solid #2a3148;border-left:3px solid #6b7ba6;cursor:pointer;transition:background 0.12s,border-color 0.12s}
.bb-item:hover{background:#1c2234;border-color:#4b5d8a}
.bb-item.active{background:#233152;border-color:#78b4ff;border-left-color:#ffd166}
.bb-item.kind-death{border-left-color:#ff4757}
.bb-item.kind-stall{border-left-color:#ff9f43}
.bb-top{display:flex;align-items:center;justify-content:space-between;gap:6px;margin-bottom:3px}
.bb-title{font-size:12px;font-weight:700;color:#eef3ff;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.bb-meta{font-size:10px;color:#8f9db9;font-family:Consolas,monospace;display:flex;justify-content:space-between;gap:6px}
.bb-sum{font-size:11px;color:#b8c4de;margin-top:3px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.bb-empty{padding:16px 10px;text-align:center;color:#8d99b5;font-size:12px;line-height:1.6;background:#111420;border:1px dashed #323a54;border-radius:6px}
</style>
</head>
<body>
<div class="topbar">
  <div class="brand">
    <h1>🏟 模拟 Boss 房 · 2D 实时动画回放 &amp; 策略训练室</h1>
    <span id="modeBadge" class="mode-pill">在线交互实验室</span>
  </div>
  <div class="nav" id="topNav">
    <a class="nav-link" href="/">← 雷达控制台</a>
    <a class="nav-link" href="/combat" target="_blank">⚔ 战斗模块</a>
    <a class="nav-link" href="/passive-tree" target="_blank">🌳 天赋树</a>
  </div>
</div>

<div class="err-banner" id="errBanner"></div>

<div class="summary-strip" id="summaryStrip">
  <span id="outcomeBadge" class="outcome-badge outcome-timeout">等待模拟...</span>
  <div class="kpi"><span class="kl">首领 / 角色</span><span class="kv" id="kpiMatch">-</span></div>
  <div class="kpi"><span class="kl">战斗时长 / 模拟耗时</span><span class="kv" id="kpiTime">-</span></div>
  <div class="kpi"><span class="kl">最低血线</span><span class="kv" id="kpiMinHp">-</span></div>
  <div class="kpi"><span class="kl">Boss 剩余血量</span><span class="kv" id="kpiBossHp">-</span></div>
  <div class="kpi"><span class="kl">翻滚 / 受击</span><span class="kv" id="kpiDodgeHit">-</span></div>
  <div class="kpi"><span class="kl">总承伤</span><span class="kv" id="kpiDmgTaken">-</span></div>
  <div class="kpi"><span class="kl">直伤 / 召唤 / 连招</span><span class="kv" id="kpiDps">-</span></div>
</div>

<div class="layout">
  <div class="stage-card">
    <div class="canvas-wrap" id="canvasWrap">
      <canvas id="arenaCanvas"></canvas>
      <div class="canvas-loading" id="canvasLoading">⏳ 正在运行真实战斗物理模拟...</div>
    </div>

    <div class="controls-bar">
      <button class="btn btn-play" id="btnPlay" onclick="togglePlay()">⏸ 暂停</button>
      <button class="btn" onclick="restartReplay()">⏮ 重播</button>
      <button class="btn" onclick="stepFrame(-1)" title="上一帧 (←)">◀ 上一帧</button>
      <button class="btn" onclick="stepFrame(1)" title="下一帧 (→)">下一帧 ▶</button>
      <div class="speed-group" id="speedGroup">
        <button class="spd-btn" data-spd="0.25" onclick="setSpeed(0.25)">0.25x</button>
        <button class="spd-btn" data-spd="0.5" onclick="setSpeed(0.5)">0.5x</button>
        <button class="spd-btn active" data-spd="1" onclick="setSpeed(1)">1x</button>
        <button class="spd-btn" data-spd="2" onclick="setSpeed(2)">2x</button>
        <button class="spd-btn" data-spd="4" onclick="setSpeed(4)">4x</button>
      </div>
      <div class="toggles">
        <label><input type="checkbox" id="chkRange" checked> 射程圈</label>
        <label><input type="checkbox" id="chkLabels" checked> 预警名</label>
        <label><input type="checkbox" id="chkDecision" checked> AI决策</label>
        <label><input type="checkbox" id="chkMinions" checked> 召唤物</label>
      </div>
    </div>

    <div class="scrubber-box">
      <div class="scrubber-meta">
        <span id="timeReadout">00.00s / 00.00s</span>
        <span id="frameReadout">帧 0 / 0 · 快捷键: Space 播放/暂停 · ←/→ 逐帧</span>
      </div>
      <div class="scrubber-track" id="scrubberTrack">
        <div class="scrubber-fill" id="scrubberFill"></div>
        <div class="scrubber-markers" id="scrubberMarkers"></div>
        <div class="scrubber-head" id="scrubberHead"></div>
        <div class="scrubber-tip" id="scrubberTip"></div>
      </div>
      <div class="marker-legend">
        <span><i class="dot-leg" style="background:#ff4757"></i>受击 / 阵亡</span>
        <span><i class="dot-leg" style="background:#38d9ff"></i>翻滚闪避 (iFrame)</span>
        <span><i class="dot-leg" style="background:#ffd166"></i>阶段转换 / 击杀</span>
        <span style="margin-left:auto">元素色标：<b style="color:#ff6b3d">火</b> · <b style="color:#38d9ff">冰</b> · <b style="color:#c45bff">混沌</b> · <b style="color:#ffb84d">物理</b> · <b style="color:#ffe156">雷</b></span>
      </div>
    </div>
  </div>

  <div class="sidebar">
    <div class="card">
      <div class="card-hdr">
        <h2>⚙ Boss 与策略参数调整</h2>
        <span id="simWallBadge" style="font-size:11px;color:#8bf2b8;font-family:Consolas,monospace"></span>
      </div>

      <div id="interactiveControls">
        <div class="lab-tabs" id="labModeTabs">
          <button class="lab-tab active" id="tabBtnSim" onclick="switchLabMode('sim')">⚔ 离线模拟训练</button>
          <button class="lab-tab" id="tabBtnBlackbox" onclick="switchLabMode('blackbox')">📼 实机黑盒回放</button>
        </div>

        <div id="panelSimControls">
        <div class="form-row">
          <div class="field">
            <label>选择首领 (Boss)</label>
            <select id="selBoss" onchange="onBossChanged()"></select>
          </div>
          <div class="field">
            <label>选择职业 (Class)</label>
            <select id="selClass"></select>
          </div>
        </div>
        <div class="form-row">
          <div class="field">
            <label>角色等级 (0=推荐)</label>
            <input type="number" id="inpLevel" min="0" max="65" value="0">
          </div>
          <div class="field">
            <label>随机种子 (Seed)</label>
            <div class="seed-wrap">
              <input type="number" id="inpSeed" value="42001">
              <button class="btn" type="button" onclick="randomizeSeed()" title="随机新种子">🎲</button>
            </div>
          </div>
        </div>

        <div class="slider-row">
          <div class="slider-top"><span>最小安全距离 (PreferredMinRange)</span><span class="slider-val" id="valMinRange">20</span></div>
          <input type="range" id="rngMinRange" min="8" max="40" step="1" value="20" oninput="syncSliders('min')">
        </div>
        <div class="slider-row">
          <div class="slider-top"><span>最大输出距离 (PreferredMaxRange)</span><span class="slider-val" id="valMaxRange">40</span></div>
          <input type="range" id="rngMaxRange" min="16" max="58" step="1" value="40" oninput="syncSliders('max')">
        </div>
        <div class="slider-row">
          <div class="slider-top"><span>预警避让边距 (HazardMarginBonus)</span><span class="slider-val" id="valHazardMargin">6.5</span></div>
          <input type="range" id="rngHazardMargin" min="0" max="12" step="0.5" value="6.5" oninput="syncSliders()">
        </div>
        <div class="slider-row">
          <div class="slider-top"><span>环绕走位间隔 (OrbitIntervalMs)</span><span class="slider-val" id="valOrbitMs">1200ms</span></div>
          <input type="range" id="rngOrbitMs" min="400" max="3500" step="100" value="1200" oninput="syncSliders()">
        </div>
        <div class="slider-row">
          <div class="slider-top"><span>低血风筝阈值 (KiteHpPct)</span><span class="slider-val" id="valKiteHp">55%</span></div>
          <input type="range" id="rngKiteHp" min="15" max="90" step="1" value="55" oninput="syncSliders()">
        </div>
        <label class="chk-line">
          <input type="checkbox" id="chkPrioritizeAdds">
          <span>优先清理召唤物/图腾 (PrioritizeAdds)</span>
        </label>

        <button class="btn btn-run" id="btnRunSim" onclick="runSimulation()">▶ 重新模拟观看</button>
        <div class="btn-row">
          <button class="btn" style="flex:1" onclick="resetDefaultStrategy()">↺ 恢复默认策略</button>
          <button class="btn" style="flex:1" onclick="downloadReplayJson()">💾 导出 JSON 录像</button>
        </div>
        </div>

        <div id="panelBlackboxControls" style="display:none">
          <div style="display:flex;align-items:center;justify-content:space-between;gap:6px;margin-bottom:7px">
            <span id="bbCountLabel" style="font-size:11px;color:#9eaac4">实机黑盒记录 (config/incidents)</span>
            <button class="btn" style="padding:3px 9px;font-size:11px" onclick="refreshBlackboxes()">🔄 刷新列表</button>
          </div>
          <div id="bbList" class="bb-list">
            <div class="bb-empty">正在扫描实机黑盒录像...</div>
          </div>
          <div class="btn-row">
            <button class="btn" style="flex:1" onclick="downloadReplayJson()">💾 导出当前回放 JSON</button>
          </div>
        </div>
      </div>

      <div id="standaloneParams" style="display:none">
        <div class="param-chips" id="standaloneChips"></div>
      </div>

      <div class="note-box" id="bossNotes">正在加载首领战术说明...</div>
    </div>

    <div class="card">
      <div class="card-hdr">
        <h2>📊 单技能受击与伤害统计</h2>
        <span id="telemetryCount" style="font-size:11px;color:var(--muted)"></span>
      </div>
      <div style="max-height:175px;overflow-y:auto">
        <table class="telemetry-tbl">
          <thead>
            <tr><th>技能</th><th>触发</th><th>命中</th><th>命中率</th><th>承伤</th><th>致死</th></tr>
          </thead>
          <tbody id="telemetryBody"></tbody>
        </table>
      </div>
    </div>

    <div class="card">
      <div class="card-hdr">
        <h2>📜 战斗事件日志（点击跳转时间轴）</h2>
        <span id="eventCount" style="font-size:11px;color:var(--muted)">0</span>
      </div>
      <div class="ev-filters" id="evFilters">
        <button class="ev-fbtn active" data-f="all" onclick="setEventFilter('all')">全部</button>
        <button class="ev-fbtn" data-f="hit" onclick="setEventFilter('hit')">受击/阵亡</button>
        <button class="ev-fbtn" data-f="dodge" onclick="setEventFilter('dodge')">闪避</button>
        <button class="ev-fbtn" data-f="skill" onclick="setEventFilter('skill')">技能</button>
        <button class="ev-fbtn" data-f="phase" onclick="setEventFilter('phase')">阶段/击杀</button>
      </div>
      <div class="ev-log" id="eventLog"></div>
    </div>
  </div>
</div>

<script>
window.__EMBEDDED_REPLAY__ = __BOSS_LAB_EMBEDDED_JSON__;

const ELEM_COLORS = {
  fire:      { fill: 'rgba(255, 92, 38, 0.24)',  wind: 'rgba(255, 118, 42, 0.42)', stroke: '#ff6b35', bright: '#ffcf86' },
  cold:      { fill: 'rgba(56, 200, 255, 0.22)', wind: 'rgba(66, 218, 255, 0.40)', stroke: '#38d9ff', bright: '#ccf6ff' },
  chaos:     { fill: 'rgba(186, 76, 255, 0.24)', wind: 'rgba(206, 98, 255, 0.44)', stroke: '#c45bff', bright: '#f0ccff' },
  physical:  { fill: 'rgba(255, 184, 77, 0.22)', wind: 'rgba(255, 198, 92, 0.42)', stroke: '#ffb84d', bright: '#fff0c2' },
  lightning: { fill: 'rgba(255, 225, 86, 0.22)', wind: 'rgba(255, 232, 110, 0.42)', stroke: '#ffe156', bright: '#ffffff' }
};

function elemColor(el) {
  const k = String(el || 'physical').toLowerCase();
  return ELEM_COLORS[k] || ELEM_COLORS.physical;
}

const state = {
  catalog: null,
  replay: null,
  frames: [],
  timelineEvents: [],
  enemyDmgPopups: [],
  playing: true,
  speed: 1.0,
  playMs: 0,
  totalMs: 0,
  lastRafTs: 0,
  eventFilter: 'all',
  draggingScrubber: false,
  isStandalone: !!window.__EMBEDDED_REPLAY__,
  activeEventIdx: -1,
  labMode: 'sim',
  blackboxes: [],
  selectedBlackboxId: ''
};

const $ = (id) => document.getElementById(id);
const canvas = $('arenaCanvas');
const ctx = canvas.getContext('2d');

function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, v)); }
function lerp(a, b, t) { return a + (b - a) * t; }
function fmtSec(ms) { return (Math.max(0, ms) / 1000).toFixed(2) + 's'; }
function escHtml(s) {
  return String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
}

function showError(msg) {
  const el = $('errBanner');
  if (!msg) { el.classList.remove('show'); el.textContent = ''; return; }
  el.textContent = '⚠ ' + msg;
  el.classList.add('show');
}

function resizeCanvas() {
  const wrap = $('canvasWrap');
  const dpr = Math.min(window.devicePixelRatio || 1, 2);
  const w = Math.max(320, wrap.clientWidth);
  const h = Math.max(320, wrap.clientHeight);
  if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
  }
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
}
window.addEventListener('resize', () => { resizeCanvas(); renderFrame(); });

function syncSliders(changed) {
  let minR = Number($('rngMinRange').value);
  let maxR = Number($('rngMaxRange').value);
  if (changed === 'min' && maxR < minR + 8) {
    maxR = Math.min(58, minR + 8);
    $('rngMaxRange').value = String(maxR);
  } else if (changed === 'max' && minR > maxR - 8) {
    minR = Math.max(8, maxR - 8);
    $('rngMinRange').value = String(minR);
  }
  $('valMinRange').textContent = minR.toFixed(0);
  $('valMaxRange').textContent = maxR.toFixed(0);
  $('valHazardMargin').textContent = Number($('rngHazardMargin').value).toFixed(1);
  $('valOrbitMs').textContent = $('rngOrbitMs').value + 'ms';
  $('valKiteHp').textContent = $('rngKiteHp').value + '%';
}

function applyStrategyToControls(p) {
  if (!p) return;
  $('rngMinRange').value = String(clamp(Math.round(p.preferredMinRange ?? 20), 8, 40));
  $('rngMaxRange').value = String(clamp(Math.round(p.preferredMaxRange ?? 40), 16, 58));
  $('rngHazardMargin').value = String(clamp(Number(p.hazardMarginBonus ?? 6.5), 0, 12));
  $('rngOrbitMs').value = String(clamp(Math.round((p.orbitIntervalMs ?? 1200) / 100) * 100, 400, 3500));
  $('rngKiteHp').value = String(clamp(Math.round(p.kiteHpPct ?? 55), 15, 90));
  $('chkPrioritizeAdds').checked = !!p.prioritizeAdds;
  syncSliders();
}

function getSelectedBossCatalogItem() {
  if (!state.catalog || !state.catalog.bosses) return null;
  const id = $('selBoss').value;
  return state.catalog.bosses.find(b => b.id === id) || state.catalog.bosses[0] || null;
}

function onBossChanged() {
  const b = getSelectedBossCatalogItem();
  if (!b) return;
  applyStrategyToControls(b.defaultStrategy);
  updateBossNotesFromCatalog(b);
}

function resetDefaultStrategy() {
  const b = getSelectedBossCatalogItem();
  if (b && b.defaultStrategy) {
    applyStrategyToControls(b.defaultStrategy);
  } else if (state.replay && state.replay.defaultStrategyParams) {
    applyStrategyToControls(state.replay.defaultStrategyParams);
  }
}

function randomizeSeed() {
  $('inpSeed').value = String(10000 + Math.floor(Math.random() * 89999));
}

function updateBossNotesFromCatalog(b) {
  if (!b) return;
  $('bossNotes').innerHTML =
    `<div><span class="nlbl">首领机制：</span>${escHtml(b.tacticalNoteZh || b.nameZh)}</div>` +
    `<div style="margin-top:4px"><span class="ng">配装建议：</span>${escHtml(b.gearTipZh || '-')}</div>`;
}

function updateBossNotesFromReplay(r) {
  if (!r || !r.boss) return;
  const b = r.boss;
  const pl = r.player;
  $('bossNotes').innerHTML =
    `<div><span class="nlbl">战术要点：</span>${escHtml(b.tacticalNoteZh || b.nameZh)}</div>` +
    `<div style="margin-top:4px"><span class="ng">配装建议：</span>${escHtml(b.gearTipZh || '-')}</div>` +
    `<div style="margin-top:5px;color:#8fa2c9;font-family:Consolas,monospace">` +
    `Boss抗性: ${escHtml(b.resistsSummary)} | 角色抗性: ${escHtml(pl.resistsSummary)}</div>`;
}

async function initApp() {
  resizeCanvas();
  bindScrubberEvents();
  bindKeyboardShortcuts();

  if (state.isStandalone) {
    $('modeBadge').textContent = '离线录像回放模式';
    $('modeBadge').classList.add('offline');
    $('topNav').style.display = 'none';
    $('interactiveControls').style.display = 'none';
    $('standaloneParams').style.display = 'block';
    loadReplayData(window.__EMBEDDED_REPLAY__);
    requestAnimationFrame(rafLoop);
    return;
  }

  try {
    const res = await fetch('/api/boss-lab/catalog');
    if (!res.ok) throw new Error('HTTP ' + res.status);
    state.catalog = await res.json();
    populateCatalogSelectors(state.catalog);
    await runSimulation();
    refreshBlackboxes(true);
  } catch (err) {
    showError('加载模拟 Boss 目录失败: ' + err.message);
  }
  requestAnimationFrame(rafLoop);
}

function populateCatalogSelectors(cat) {
  const bossSel = $('selBoss');
  bossSel.innerHTML = '';
  for (const b of (cat.bosses || [])) {
    const opt = document.createElement('option');
    opt.value = b.id;
    opt.textContent = `${b.nameZh} (A${b.act} Lv${b.recommendedLevel})`;
    bossSel.appendChild(opt);
  }
  const defaultBoss = (cat.bosses || []).find(b => b.id === 'lachlann') || (cat.bosses || [])[0];
  if (defaultBoss) bossSel.value = defaultBoss.id;

  const clsSel = $('selClass');
  clsSel.innerHTML = '';
  for (const c of (cat.classes || [])) {
    const opt = document.createElement('option');
    opt.value = c.id;
    opt.textContent = c.nameZh || c.name;
    clsSel.appendChild(opt);
  }
  clsSel.value = 'witch';
  onBossChanged();
}

async function runSimulation() {
  if (state.isStandalone) return;
  showError('');
  const btn = $('btnRunSim');
  btn.disabled = true;
  $('canvasLoading').classList.add('show');
  const t0 = performance.now();
  try {
    const payload = {
      bossId: $('selBoss').value,
      className: $('selClass').value,
      level: Number($('inpLevel').value) || 0,
      seed: Number($('inpSeed').value) || 42001,
      strategyOverrides: {
        preferredMinRange: Number($('rngMinRange').value),
        preferredMaxRange: Number($('rngMaxRange').value),
        hazardMarginBonus: Number($('rngHazardMargin').value),
        orbitIntervalMs: Number($('rngOrbitMs').value),
        kiteHpPct: Number($('rngKiteHp').value),
        prioritizeAdds: !!$('chkPrioritizeAdds').checked
      }
    };
    const res = await fetch('/api/boss-lab/run', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(payload)
    });
    const data = await res.json();
    if (!res.ok) throw new Error(data.error || ('HTTP ' + res.status));
    const dt = Math.round(performance.now() - t0);
    $('simWallBadge').textContent = `模拟 ${data.summary.realWallMs}ms (请求 ${dt}ms)`;
    loadReplayData(data);
  } catch (err) {
    showError('运行 Boss 模拟失败: ' + err.message);
  } finally {
    btn.disabled = false;
    $('canvasLoading').classList.remove('show');
  }
}

function switchLabMode(mode) {
  state.labMode = mode;
  $('tabBtnSim').classList.toggle('active', mode === 'sim');
  $('tabBtnBlackbox').classList.toggle('active', mode === 'blackbox');
  $('panelSimControls').style.display = mode === 'sim' ? 'block' : 'none';
  $('panelBlackboxControls').style.display = mode === 'blackbox' ? 'block' : 'none';
  if (mode === 'blackbox') {
    refreshBlackboxes(false);
  }
}

async function refreshBlackboxes(silent) {
  if (state.isStandalone) return;
  try {
    const res = await fetch('/api/boss-lab/blackboxes?limit=50');
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const data = await res.json();
    state.blackboxes = Array.isArray(data.items) ? data.items : [];
    renderBlackboxList();
  } catch (err) {
    if (!silent) showError('加载实机黑盒列表失败: ' + err.message);
  }
}

function renderBlackboxList() {
  const listEl = $('bbList');
  const countEl = $('bbCountLabel');
  const items = state.blackboxes || [];
  if (countEl) countEl.textContent = `实机黑盒录像：${items.length} 条`;
  const tabBtn = $('tabBtnBlackbox');
  if (tabBtn) tabBtn.textContent = items.length > 0 ? `📼 实机黑盒回放 (${items.length})` : '📼 实机黑盒回放';

  if (!items.length) {
    listEl.innerHTML =
      '<div class="bb-empty">' +
      '暂无实机黑盒录像。<br>' +
      '当游戏内发生阵亡、脚本卡死或调用 <code>/api/postmortem/dump</code> 时，' +
      'Overlay 会自动将完整实机帧与战斗决策保存至 <code>config/incidents</code>，点击上方「刷新列表」即可直接逐帧回放。' +
      '</div>';
    return;
  }

  listEl.innerHTML = items.map(it => {
    const isDeath = String(it.triggerKind || '').toLowerCase().includes('death');
    const isStall = String(it.triggerKind || '').toLowerCase().includes('stall') || String(it.triggerKind || '').toLowerCase().includes('livelock');
    const kindCls = isDeath ? 'kind-death' : (isStall ? 'kind-stall' : '');
    const kindIcon = isDeath ? '💀' : (isStall ? '🔁' : '📷');
    const activeCls = state.selectedBlackboxId === it.id ? 'active' : '';
    const title = `${kindIcon} ${it.bossName || it.areaNameZh || it.areaCode || it.id}`;
    const ts = (it.timestampUtc || '').replace('T', ' ').replace('Z', '').slice(5, 19);
    return `<div class="bb-item ${kindCls} ${activeCls}" onclick="loadBlackbox('${escHtml(it.id)}')">` +
      `<div class="bb-top"><span class="bb-title" title="${escHtml(it.id)}">${escHtml(title)}</span>` +
      `<span style="font-size:10px;color:#ffd166;font-family:Consolas,monospace">${it.frameCount}帧 · ${Number(it.durationSec || 0).toFixed(1)}s</span></div>` +
      `<div class="bb-meta"><span>${escHtml(it.areaCode || '-')} ${escHtml(it.areaNameZh || '')}</span><span>${escHtml(ts)}</span></div>` +
      `<div class="bb-sum" title="${escHtml(it.triggerSummary)}">${escHtml(it.triggerSummary || it.triggerKind)}</div>` +
      `</div>`;
  }).join('');
}

async function loadBlackbox(id) {
  if (!id || state.isStandalone) return;
  showError('');
  state.selectedBlackboxId = id;
  renderBlackboxList();
  $('canvasLoading').classList.add('show');
  const t0 = performance.now();
  try {
    const res = await fetch('/api/boss-lab/blackbox?id=' + encodeURIComponent(id));
    const data = await res.json();
    if (!res.ok) throw new Error(data.error || ('HTTP ' + res.status));
    const dt = Math.round(performance.now() - t0);
    $('simWallBadge').textContent = `实机黑盒 (${dt}ms)`;
    loadReplayData(data);
  } catch (err) {
    showError('加载实机黑盒回放失败: ' + err.message);
  } finally {
    $('canvasLoading').classList.remove('show');
  }
}

function loadReplayData(data) {
  state.replay = data;
  state.frames = Array.isArray(data.frames) ? data.frames : [];
  state.totalMs = state.frames.length > 0 ? state.frames[state.frames.length - 1].tMs : (data.summary?.totalVirtualMs || 0);
  state.playMs = 0;
  state.playing = true;
  state.activeEventIdx = -1;
  updatePlayButton();

  // Extract flat timeline events & deterministic enemy damage popups
  const evs = [];
  const enemyPopups = [];
  const prevEnemyHp = new Map();
  for (let i = 0; i < state.frames.length; i++) {
    const f = state.frames[i];
    if (Array.isArray(f.events)) {
      for (const e of f.events) {
        evs.push({
          tMs: f.tMs,
          frameIdx: i,
          kind: e.kind || 'skill',
          text: e.text || '',
          x: e.x,
          y: e.y,
          dmg: e.dmg || 0
        });
      }
    }
    if (Array.isArray(f.enemies)) {
      for (const en of f.enemies) {
        if (prevEnemyHp.has(en.id)) {
          const prev = prevEnemyHp.get(en.id);
          if (en.hp < prev && (prev - en.hp) > 0) {
            enemyPopups.push({
              tMs: f.tMs,
              x: en.x,
              y: en.y,
              dmg: prev - en.hp,
              isBoss: !!en.isBoss
            });
          }
        }
        prevEnemyHp.set(en.id, en.hp);
      }
    }
  }
  state.timelineEvents = evs;
  state.enemyDmgPopups = enemyPopups;

  renderSummary(data);
  renderTelemetry(data.perSkillTelemetry || []);
  renderScrubberMarkers();
  renderEventLog();
  updateBossNotesFromReplay(data);

  if (state.isStandalone && data.strategyParams) {
    const sp = data.strategyParams;
    $('standaloneChips').innerHTML =
      `<span class="pchip">MinRange: ${sp.preferredMinRange}</span>` +
      `<span class="pchip">MaxRange: ${sp.preferredMaxRange}</span>` +
      `<span class="pchip">HazardMargin: ${sp.hazardMarginBonus}</span>` +
      `<span class="pchip">Orbit: ${sp.orbitIntervalMs}ms</span>` +
      `<span class="pchip">KiteHP: ${sp.kiteHpPct}%</span>` +
      `<span class="pchip">清小怪: ${sp.prioritizeAdds ? '是' : '否'}</span>` +
      `<span class="pchip">Seed: ${data.seed}</span>`;
  }

  renderFrame();
}

function renderSummary(data) {
  const s = data.summary || {};
  const ob = $('outcomeBadge');
  if (s.won) {
    ob.className = 'outcome-badge outcome-win';
    ob.textContent = '🏆 击杀成功';
  } else if (s.playerDied) {
    ob.className = 'outcome-badge outcome-dead';
    ob.textContent = '💀 角色阵亡' + (s.fatalSkillId ? ` (${s.fatalSkillId})` : '');
  } else {
    ob.className = 'outcome-badge outcome-timeout';
    ob.textContent = '⏱ 战斗超时';
  }
  const lvlStr = data.player.level > 0 ? ` Lv${data.player.level}` : '';
  $('kpiMatch').textContent = `${data.boss.nameZh} vs ${data.player.className}${lvlStr}`;
  $('kpiTime').textContent = `${(s.totalVirtualMs / 1000).toFixed(1)}s / ${s.realWallMs}ms`;
  $('kpiMinHp').textContent = `${Number(s.minPlayerHpPct || 0).toFixed(1)}%`;
  $('kpiBossHp').textContent = `${Number(s.endBossHpPct || 0).toFixed(1)}%`;
  $('kpiDodgeHit').textContent = `${s.dodgeRolls || 0} 滚 / ${s.totalHitsTaken || 0} 击`;
  $('kpiDmgTaken').textContent = `${s.totalDamageTaken || 0} HP`;
  $('kpiDps').textContent = `${s.playerDirectDamage || 0} / ${s.minionDamage || 0} / ${s.comboBonusDamage || 0}`;
}

function renderTelemetry(list) {
  const body = $('telemetryBody');
  $('telemetryCount').textContent = `${list.length} 项`;
  if (!list.length) {
    body.innerHTML = '<tr><td colspan="6" style="color:#6d7894;text-align:center;padding:10px">本次模拟无技能触发记录</td></tr>';
    return;
  }
  body.innerHTML = list.map(sk => {
    const cls = sk.fatalKills > 0 ? 'row-fatal' : (sk.hits > 0 ? 'row-hit' : 'row-clean');
    return `<tr class="${cls}">` +
      `<td title="${escHtml(sk.skillId)}">${escHtml(sk.skillId)}</td>` +
      `<td>${sk.triggers}</td>` +
      `<td>${sk.hits}</td>` +
      `<td>${Number(sk.hitRatePct || 0).toFixed(0)}%</td>` +
      `<td>${sk.totalMitigatedDamage}</td>` +
      `<td>${sk.fatalKills > 0 ? '💀 ' + sk.fatalKills : '0'}</td>` +
      `</tr>`;
  }).join('');
}

function renderScrubberMarkers() {
  const box = $('scrubberMarkers');
  box.innerHTML = '';
  const total = Math.max(1, state.totalMs);
  for (const ev of state.timelineEvents) {
    let color = null;
    let w = 2;
    let topPct = 18;
    if (ev.kind === 'death') { color = '#ff1744'; w = 4; topPct = 0; }
    else if (ev.kind === 'hit') { color = '#ff4757'; w = 3; topPct = 6; }
    else if (ev.kind === 'dodge') { color = '#38d9ff'; w = 2; topPct = 36; }
    else if (ev.kind === 'phase' || ev.kind === 'kill') { color = '#ffd166'; w = 3; topPct = 0; }
    if (!color) continue;
    const pct = clamp((ev.tMs / total) * 100, 0, 100);
    const m = document.createElement('div');
    m.style.position = 'absolute';
    m.style.left = pct.toFixed(3) + '%';
    m.style.top = topPct + '%';
    m.style.bottom = '0';
    m.style.width = w + 'px';
    m.style.background = color;
    m.style.opacity = ev.kind === 'dodge' ? '0.8' : '0.95';
    box.appendChild(m);
  }
}

function setEventFilter(f) {
  state.eventFilter = f;
  for (const b of document.querySelectorAll('.ev-fbtn')) {
    b.classList.toggle('active', b.dataset.f === f);
  }
  renderEventLog();
}

function matchesEventFilter(ev) {
  const f = state.eventFilter;
  if (f === 'all') return true;
  if (f === 'hit') return ev.kind === 'hit' || ev.kind === 'death';
  if (f === 'phase') return ev.kind === 'phase' || ev.kind === 'kill';
  return ev.kind === f;
}

const EV_LABELS = { hit: '受击', death: '阵亡', dodge: '闪避', skill: '技能', phase: '阶段', kill: '击杀' };

function renderEventLog() {
  const log = $('eventLog');
  state.activeEventIdx = -1;
  const filtered = state.timelineEvents.filter(matchesEventFilter);
  $('eventCount').textContent = `${filtered.length} / ${state.timelineEvents.length}`;
  if (!filtered.length) {
    log.innerHTML = '<div style="color:#6d7894;font-size:11px;padding:12px;text-align:center">当前筛选下无事件</div>';
    return;
  }
  log.innerHTML = filtered.map((ev, idx) => {
    const tag = EV_LABELS[ev.kind] || ev.kind;
    return `<div class="ev-item ev-${escHtml(ev.kind)}" data-tms="${ev.tMs}" data-idx="${idx}" onclick="jumpToMs(${ev.tMs})">` +
      `<span class="ev-t">[${fmtSec(ev.tMs)}]</span>` +
      `<span class="ev-tag">${escHtml(tag)}</span>` +
      `<span class="ev-txt" title="${escHtml(ev.text)}">${escHtml(ev.text)}</span>` +
      `</div>`;
  }).join('');
  highlightActiveEventRow(state.playMs);
}

function jumpToMs(tMs) {
  state.playMs = clamp(tMs, 0, state.totalMs);
  renderFrame();
}

function togglePlay() {
  if (!state.frames.length) return;
  if (!state.playing && state.playMs >= state.totalMs) {
    state.playMs = 0;
  }
  state.playing = !state.playing;
  updatePlayButton();
}

function updatePlayButton() {
  $('btnPlay').textContent = state.playing ? '⏸ 暂停' : '▶ 播放';
}

function restartReplay() {
  state.playMs = 0;
  state.playing = true;
  updatePlayButton();
  renderFrame();
}

function setSpeed(spd) {
  state.speed = spd;
  for (const b of document.querySelectorAll('.spd-btn')) {
    b.classList.toggle('active', Number(b.dataset.spd) === spd);
  }
}

function stepFrame(delta) {
  if (!state.frames.length) return;
  state.playing = false;
  updatePlayButton();
  const idx = findFrameIndex(state.playMs);
  const next = clamp(idx + delta, 0, state.frames.length - 1);
  state.playMs = state.frames[next].tMs;
  renderFrame();
}

function downloadReplayJson() {
  if (!state.replay) return;
  const blob = new Blob([JSON.stringify(state.replay, null, 2)], { type: 'application/json' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = `boss_replay_${state.replay.boss.id}_s${state.replay.seed}.json`;
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1500);
}

function bindScrubberEvents() {
  const track = $('scrubberTrack');
  const tip = $('scrubberTip');

  function scrubAtClientX(clientX) {
    const rect = track.getBoundingClientRect();
    const ratio = clamp((clientX - rect.left) / Math.max(1, rect.width), 0, 1);
    state.playMs = ratio * state.totalMs;
    renderFrame();
  }

  track.addEventListener('mousedown', (e) => {
    state.draggingScrubber = true;
    state.playing = false;
    updatePlayButton();
    scrubAtClientX(e.clientX);
  });
  window.addEventListener('mousemove', (e) => {
    if (state.draggingScrubber) scrubAtClientX(e.clientX);
  });
  window.addEventListener('mouseup', () => { state.draggingScrubber = false; });

  track.addEventListener('mousemove', (e) => {
    if (!state.frames.length) return;
    const rect = track.getBoundingClientRect();
    const ratio = clamp((e.clientX - rect.left) / Math.max(1, rect.width), 0, 1);
    const hoverMs = ratio * state.totalMs;
    let nearest = null;
    let bestDiff = 600;
    for (const ev of state.timelineEvents) {
      const d = Math.abs(ev.tMs - hoverMs);
      if (d < bestDiff) { bestDiff = d; nearest = ev; }
    }
    tip.style.display = 'block';
    tip.style.left = clamp(ratio * 100, 8, 92) + '%';
    tip.textContent = nearest ? `${fmtSec(hoverMs)} · ${nearest.text}` : fmtSec(hoverMs);
  });
  track.addEventListener('mouseleave', () => { tip.style.display = 'none'; });
}

function bindKeyboardShortcuts() {
  window.addEventListener('keydown', (e) => {
    if (e.target && (e.target.tagName === 'INPUT' || e.target.tagName === 'SELECT' || e.target.tagName === 'TEXTAREA')) return;
    if (e.code === 'Space') { e.preventDefault(); togglePlay(); }
    else if (e.code === 'ArrowLeft') { e.preventDefault(); stepFrame(-1); }
    else if (e.code === 'ArrowRight') { e.preventDefault(); stepFrame(1); }
  });
}

function findFrameIndex(tMs) {
  const arr = state.frames;
  if (!arr.length) return 0;
  let lo = 0, hi = arr.length - 1;
  while (lo < hi) {
    const mid = (lo + hi + 1) >> 1;
    if (arr[mid].tMs <= tMs) lo = mid;
    else hi = mid - 1;
  }
  return lo;
}

function getInterpolatedState(tMs) {
  const arr = state.frames;
  if (!arr.length) return null;
  const i0 = findFrameIndex(tMs);
  const i1 = Math.min(arr.length - 1, i0 + 1);
  const f0 = arr[i0];
  const f1 = arr[i1];
  const span = f1.tMs - f0.tMs;
  const alpha = span > 0 ? clamp((tMs - f0.tMs) / span, 0, 1) : 0;

  const jumpDist = Math.hypot(f1.px - f0.px, f1.py - f0.py);
  const px = jumpDist > 16 ? f0.px : lerp(f0.px, f1.px, alpha);
  const py = jumpDist > 16 ? f0.py : lerp(f0.py, f1.py, alpha);

  // Enemies interpolated by id
  const e1Map = new Map();
  for (const e of (f1.enemies || [])) e1Map.set(e.id, e);
  const enemies = (f0.enemies || []).map(e0 => {
    const e1 = e1Map.get(e0.id);
    if (!e1) return e0;
    const d = Math.hypot(e1.x - e0.x, e1.y - e0.y);
    return {
      ...e0,
      x: d > 15 ? e0.x : lerp(e0.x, e1.x, alpha),
      y: d > 15 ? e0.y : lerp(e0.y, e1.y, alpha),
      hp: Math.round(lerp(e0.hp, e1.hp, alpha)),
      actionProgress: e0.actionName === e1.actionName && e0.actionPhase === e1.actionPhase
        ? lerp(e0.actionProgress, e1.actionProgress, alpha)
        : e0.actionProgress
    };
  });

  // Hazards interpolated by id
  const h1Map = new Map();
  for (const h of (f1.hazards || [])) h1Map.set(h.id, h);
  const hazards = (f0.hazards || []).map(h0 => {
    const h1 = h1Map.get(h0.id);
    if (!h1) return h0;
    return {
      ...h0,
      x: lerp(h0.x, h1.x, alpha),
      y: lerp(h0.y, h1.y, alpha),
      progress: lerp(h0.progress, h1.progress, alpha),
      detonating: h0.detonating || (alpha > 0.65 && h1.detonating)
    };
  });

  // Projectiles smoothly extrapolated from velocity between frames
  const dtSec = (tMs - f0.tMs) / 1000;
  const projectiles = (f0.projectiles || []).map(p => ({
    ...p,
    x: p.x + p.vx * dtSec,
    y: p.y + p.vy * dtSec
  }));

  // Friendly minions interpolated by id
  let minions = [];
  if (Array.isArray(f0.minions) && f0.minions.length) {
    const m1Map = new Map();
    for (const m of (f1.minions || [])) m1Map.set(m.id, m);
    minions = f0.minions.map(m0 => {
      const m1 = m1Map.get(m0.id);
      if (!m1) return m0;
      const d = Math.hypot(m1.x - m0.x, m1.y - m0.y);
      return {
        ...m0,
        x: d > 15 ? m0.x : lerp(m0.x, m1.x, alpha),
        y: d > 15 ? m0.y : lerp(m0.y, m1.y, alpha)
      };
    });
  }

  let fogRing = f0.fogRing || null;
  if (f0.fogRing && f1.fogRing) {
    fogRing = {
      centerX: lerp(f0.fogRing.centerX, f1.fogRing.centerX, alpha),
      centerY: lerp(f0.fogRing.centerY, f1.fogRing.centerY, alpha),
      radius: lerp(f0.fogRing.radius, f1.fogRing.radius, alpha)
    };
  }

  // Recent player trail points for dodge roll afterimage
  const trail = [];
  if (f0.dodgeIframe) {
    for (let k = Math.max(0, i0 - 4); k <= i0; k++) {
      trail.push({ x: arr[k].px, y: arr[k].py, age: i0 - k });
    }
  }

  return {
    frameIdx: i0,
    tMs,
    px, py,
    hp: Math.round(lerp(f0.hp, f1.hp, alpha)),
    hpMax: f0.hpMax,
    es: Math.round(lerp(f0.es, f1.es, alpha)),
    esMax: f0.esMax,
    mana: Math.round(lerp(f0.mana, f1.mana, alpha)),
    manaMax: f0.manaMax,
    dodgeIframe: f0.dodgeIframe,
    actionText: f0.actionText || '',
    decisionReason: f0.decisionReason || '',
    moveTarget: f0.moveTarget || null,
    enemies,
    hazards,
    projectiles,
    minions,
    fogRing,
    trail
  };
}

function rafLoop(ts) {
  if (!state.lastRafTs) state.lastRafTs = ts;
  const dtMs = Math.min(60, Math.max(0, ts - state.lastRafTs));
  state.lastRafTs = ts;

  if (state.playing && state.frames.length > 1) {
    state.playMs += dtMs * state.speed;
    if (state.playMs >= state.totalMs) {
      state.playMs = state.totalMs;
      state.playing = false;
      updatePlayButton();
    }
  }
  renderFrame();
  requestAnimationFrame(rafLoop);
}

function traceCapsule(c, len, hw) {
  c.beginPath();
  c.arc(0, 0, hw, Math.PI * 0.5, Math.PI * 1.5);
  c.lineTo(len, -hw);
  c.arc(len, 0, hw, -Math.PI * 0.5, Math.PI * 0.5);
  c.closePath();
}

function renderFrame() {
  const wrap = $('canvasWrap');
  const cw = wrap.clientWidth;
  const ch = wrap.clientHeight;
  ctx.clearRect(0, 0, cw, ch);
  ctx.fillStyle = '#090a10';
  ctx.fillRect(0, 0, cw, ch);

  if (!state.replay || !state.frames.length) {
    ctx.fillStyle = '#6f7c9b';
    ctx.font = '14px "Microsoft YaHei UI", sans-serif';
    ctx.textAlign = 'center';
    ctx.fillText('选择首领并点击「重新模拟观看」开始 2D 战斗动画演示', cw / 2, ch / 2);
    return;
  }

  const snap = getInterpolatedState(state.playMs);
  if (!snap) return;

  // Update scrubber & time readout
  const ratio = state.totalMs > 0 ? clamp(state.playMs / state.totalMs, 0, 1) : 0;
  $('scrubberFill').style.width = (ratio * 100).toFixed(2) + '%';
  $('scrubberHead').style.left = (ratio * 100).toFixed(2) + '%';
  $('timeReadout').textContent = `${fmtSec(state.playMs)} / ${fmtSec(state.totalMs)}`;
  $('frameReadout').textContent = `帧 ${snap.frameIdx + 1} / ${state.frames.length} · 速度 ${state.speed}x`;
  highlightActiveEventRow(state.playMs);

  // Compute world -> canvas projection fitted to roomBounds
  const rb = state.replay.roomBounds;
  const margin = 8;
  let minX, maxX, minY, maxY;
  if (rb.shape && rb.shape.toLowerCase() === 'circle') {
    minX = rb.centerX - rb.radius - margin;
    maxX = rb.centerX + rb.radius + margin;
    minY = rb.centerY - rb.radius - margin;
    maxY = rb.centerY + rb.radius + margin;
  } else {
    minX = rb.minX - margin;
    maxX = rb.maxX + margin;
    minY = rb.minY - margin;
    maxY = rb.maxY + margin;
  }
  const worldW = Math.max(20, maxX - minX);
  const worldH = Math.max(20, maxY - minY);
  const padTop = 58, padBottom = 42, padSide = 22;
  const availW = Math.max(100, cw - padSide * 2);
  const availH = Math.max(100, ch - padTop - padBottom);
  const scale = Math.min(availW / worldW, availH / worldH);
  const offX = padSide + (availW - worldW * scale) * 0.5;
  const offY = padTop + (availH - worldH * scale) * 0.5;
  const sx = (gx) => offX + (gx - minX) * scale;
  const sy = (gy) => offY + (gy - minY) * scale;

  // 1. Arena Floor & Walls
  drawArenaFloorAndWalls(rb, sx, sy, scale, cw, ch);

  // 2. Obstacles (pillars, tombs, altars)
  drawObstacles(state.replay.obstacles || [], sx, sy, scale);

  // 3. Cold Fog Ring (Geonor intermission)
  if (snap.fogRing) {
    drawFogRing(snap.fogRing, rb, sx, sy, scale, state.playMs);
  }

  // 4. Hazards & Boss Skill Telegraphs
  const showLabels = $('chkLabels').checked;
  for (const h of snap.hazards) {
    drawHazard(h, sx, sy, scale, state.playMs, showLabels);
  }

  // 5. Player Strategy Range Rings & Move Waypoint
  if ($('chkRange').checked && state.replay.strategyParams) {
    drawPlayerRangeRings(snap.px, snap.py, state.replay.strategyParams, sx, sy, scale);
  }
  if (snap.moveTarget) {
    drawMoveWaypoint(snap.px, snap.py, snap.moveTarget, sx, sy);
  }

  // 6. Friendly Minions
  if ($('chkMinions').checked && snap.minions.length) {
    for (const m of snap.minions) {
      drawMinion(m, sx, sy, scale);
    }
  }

  // 7. Enemies (adds first, then boss on top)
  let bossEnemy = null;
  for (const e of snap.enemies) {
    if (e.isBoss) { bossEnemy = e; continue; }
    if (e.isAlive) drawAddEnemy(e, sx, sy, scale);
  }
  if (bossEnemy) {
    drawBossEnemy(bossEnemy, sx, sy, scale);
  }

  // 8. Player Marker + Dodge Roll Cyan Trail + AI Decision Label
  drawPlayer(snap, sx, sy, scale, $('chkDecision').checked);

  // 9. Projectiles (Hostile & Player)
  for (const p of snap.projectiles) {
    drawProjectile(p, sx, sy, scale);
  }

  // 10. Floating Damage Numbers & DODGE Indicators (deterministic from playMs)
  drawFloatingPopups(sx, sy, state.playMs);

  // 11. Top Boss Health Bar + Bottom Player Vitals HUD + Scale Bar + Phase Banner
  drawHudOverlays(snap, bossEnemy, cw, ch, scale, state.playMs);
}

function drawArenaFloorAndWalls(rb, sx, sy, scale, cw, ch) {
  ctx.save();
  // Subtle dark stone brick grid on outer void
  ctx.strokeStyle = 'rgba(42, 48, 72, 0.22)';
  ctx.lineWidth = 1;
  for (let gx = Math.floor(rb.minX / 10) * 10 - 10; gx <= rb.maxX + 10; gx += 10) {
    const x = sx(gx);
    ctx.beginPath(); ctx.moveTo(x, 0); ctx.lineTo(x, ch); ctx.stroke();
  }
  for (let gy = Math.floor(rb.minY / 10) * 10 - 10; gy <= rb.maxY + 10; gy += 10) {
    const y = sy(gy);
    ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(cw, y); ctx.stroke();
  }

  const isCircle = rb.shape && rb.shape.toLowerCase() === 'circle';
  const cx = sx(rb.centerX);
  const cy = sy(rb.centerY);
  const radPx = rb.radius * scale;

  ctx.beginPath();
  if (isCircle) {
    ctx.arc(cx, cy, radPx, 0, Math.PI * 2);
  } else {
    ctx.rect(sx(rb.minX), sy(rb.minY), (rb.maxX - rb.minX) * scale, (rb.maxY - rb.minY) * scale);
  }
  const grad = ctx.createRadialGradient(cx, cy, radPx * 0.08, cx, cy, radPx * 1.15);
  grad.addColorStop(0, '#1e2230');
  grad.addColorStop(0.65, '#151824');
  grad.addColorStop(1, '#10121c');
  ctx.fillStyle = grad;
  ctx.fill();

  // Clip inner arena grid lines
  ctx.save();
  ctx.clip();
  ctx.strokeStyle = 'rgba(110, 128, 172, 0.12)';
  ctx.lineWidth = 1;
  for (let gx = Math.floor(rb.minX / 10) * 10; gx <= rb.maxX; gx += 10) {
    const x = sx(gx);
    ctx.beginPath(); ctx.moveTo(x, sy(rb.minY - 5)); ctx.lineTo(x, sy(rb.maxY + 5)); ctx.stroke();
  }
  for (let gy = Math.floor(rb.minY / 10) * 10; gy <= rb.maxY; gy += 10) {
    const y = sy(gy);
    ctx.beginPath(); ctx.moveTo(sx(rb.minX - 5), y); ctx.lineTo(sx(rb.maxX + 5), y); ctx.stroke();
  }
  ctx.restore();

  // Crisp arena stone wall border
  ctx.lineWidth = 3;
  ctx.strokeStyle = '#475170';
  ctx.stroke();
  ctx.lineWidth = 1;
  ctx.strokeStyle = 'rgba(255, 209, 102, 0.18)';
  ctx.stroke();
  ctx.restore();
}

function drawObstacles(obstacles, sx, sy, scale) {
  ctx.save();
  for (const ob of obstacles) {
    const isCircle = ob.kind && ob.kind.toLowerCase() === 'circle';
    ctx.fillStyle = '#2a2f42';
    ctx.strokeStyle = '#5a6485';
    ctx.lineWidth = 2;
    ctx.beginPath();
    if (isCircle) {
      ctx.arc(sx(ob.x), sy(ob.y), Math.max(3, ob.radius * scale), 0, Math.PI * 2);
    } else {
      const w = ob.width * scale;
      const h = ob.height * scale;
      ctx.rect(sx(ob.x) - w * 0.5, sy(ob.y) - h * 0.5, w, h);
    }
    ctx.fill();
    ctx.stroke();

    if (ob.label) {
      ctx.fillStyle = '#8b97b8';
      ctx.font = '10px Consolas, monospace';
      ctx.textAlign = 'center';
      ctx.fillText(ob.label, sx(ob.x), sy(ob.y) + 3);
    }
  }
  ctx.restore();
}

function drawFogRing(fog, rb, sx, sy, scale, playMs) {
  const fcx = sx(fog.centerX);
  const fcy = sy(fog.centerY);
  const fr = Math.max(4, fog.radius * scale);
  const pulse = 0.5 + 0.5 * Math.sin(playMs / 240);

  ctx.save();
  // Clip to arena shape so fog covers ONLY outside safe radius inside the room
  ctx.beginPath();
  if (rb.shape && rb.shape.toLowerCase() === 'circle') {
    ctx.arc(sx(rb.centerX), sy(rb.centerY), rb.radius * scale + 6, 0, Math.PI * 2);
  } else {
    ctx.rect(sx(rb.minX) - 6, sy(rb.minY) - 6, (rb.maxX - rb.minX) * scale + 12, (rb.maxY - rb.minY) * scale + 12);
  }
  ctx.clip();

  // Even-odd translucent purple/icy cold fog outside the safe ring
  ctx.beginPath();
  ctx.rect(0, 0, canvas.width, canvas.height);
  ctx.arc(fcx, fcy, fr, 0, Math.PI * 2, true);
  ctx.fillStyle = `rgba(116, 78, 224, ${(0.28 + pulse * 0.08).toFixed(3)})`;
  ctx.fill('evenodd');

  // Glowing icy-purple boundary ring
  ctx.beginPath();
  ctx.arc(fcx, fcy, fr, 0, Math.PI * 2);
  ctx.strokeStyle = '#6feaff';
  ctx.lineWidth = 3;
  ctx.shadowColor = '#9b6bff';
  ctx.shadowBlur = 12;
  ctx.stroke();

  ctx.shadowBlur = 0;
  ctx.setLineDash([6, 5]);
  ctx.strokeStyle = 'rgba(216, 178, 255, 0.85)';
  ctx.lineWidth = 1.5;
  ctx.stroke();
  ctx.setLineDash([]);

  ctx.fillStyle = '#b8f4ff';
  ctx.font = 'bold 11px "Microsoft YaHei UI", sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(`❄ 寒雾安全圈 R=${fog.radius.toFixed(1)}`, fcx, fcy - fr - 6);
  ctx.restore();
}

function drawHazard(h, sx, sy, scale, playMs, showLabels) {
  const col = elemColor(h.element);
  const prog = clamp(h.progress || 0, 0, 1);
  const det = !!h.detonating;
  const shape = String(h.shape || 'Circle').toLowerCase();

  ctx.save();
  if (shape === 'cone') {
    const ox = sx(h.x), oy = sy(h.y);
    const lenPx = Math.max(8, (h.length > 0.5 ? h.length : h.radius) * scale);
    const baseAng = Math.atan2(h.dirY || 0, h.dirX || 1);
    const halfRad = ((h.halfAngleDeg || 42) * Math.PI) / 180;

    // Outer danger sector
    ctx.beginPath();
    ctx.moveTo(ox, oy);
    ctx.arc(ox, oy, lenPx, baseAng - halfRad, baseAng + halfRad);
    ctx.closePath();
    ctx.fillStyle = det ? col.bright : col.fill;
    ctx.globalAlpha = det ? 0.56 : 1.0;
    ctx.fill();
    ctx.globalAlpha = 1.0;
    ctx.strokeStyle = det ? '#ffffff' : col.stroke;
    ctx.lineWidth = det ? 3 : 2;
    ctx.stroke();

    // Expanding windup sweep
    if (!det && prog > 0.01) {
      ctx.beginPath();
      ctx.moveTo(ox, oy);
      ctx.arc(ox, oy, lenPx * prog, baseAng - halfRad, baseAng + halfRad);
      ctx.closePath();
      ctx.fillStyle = col.wind;
      ctx.fill();
      ctx.strokeStyle = col.bright;
      ctx.lineWidth = 1.5;
      ctx.stroke();
    }

    if (showLabels && h.shortName) {
      const lx = ox + Math.cos(baseAng) * lenPx * 0.55;
      const ly = oy + Math.sin(baseAng) * lenPx * 0.55;
      drawTelegraphLabel(h.shortName, lx, ly, col.bright);
    }
  } else if (shape === 'line') {
    const ox = sx(h.x), oy = sy(h.y);
    const lenPx = Math.max(12, (h.length > 0.5 ? h.length : h.radius * 2) * scale);
    const halfW = Math.max(1.5, h.radius || 4) * scale;
    const ang = Math.atan2(h.dirY || 0, h.dirX || 1);

    ctx.translate(ox, oy);
    ctx.rotate(ang);

    traceCapsule(ctx, lenPx, halfW);
    ctx.fillStyle = det ? col.bright : col.fill;
    ctx.globalAlpha = det ? 0.62 : 1.0;
    ctx.fill();
    ctx.globalAlpha = 1.0;
    ctx.strokeStyle = det ? '#ffffff' : col.stroke;
    ctx.lineWidth = det ? 3 : 2;
    ctx.stroke();

    if (!det && prog > 0.01) {
      traceCapsule(ctx, lenPx * prog, halfW * (0.35 + 0.65 * prog));
      ctx.fillStyle = col.wind;
      ctx.fill();
    }

    // Center direction beam line
    ctx.beginPath();
    ctx.moveTo(0, 0);
    ctx.lineTo(lenPx, 0);
    ctx.strokeStyle = det ? '#ffffff' : col.bright;
    ctx.globalAlpha = det ? 0.9 : 0.45;
    ctx.lineWidth = det ? 3 : 1.2;
    ctx.setLineDash([6, 4]);
    ctx.stroke();
    ctx.setLineDash([]);
    ctx.globalAlpha = 1.0;

    if (showLabels && h.shortName) {
      ctx.rotate(-ang);
      drawTelegraphLabel(h.shortName, Math.cos(ang) * lenPx * 0.5, Math.sin(ang) * lenPx * 0.5, col.bright);
    }
  } else {
    // Circle (burst telegraph or persistent degen pool)
    const cx = sx(h.x), cy = sy(h.y);
    const radPx = Math.max(4, (h.radius || 6) * scale);

    if (h.isDegen) {
      const pulse = 0.5 + 0.5 * Math.sin(playMs / 280 + h.id);
      const grad = ctx.createRadialGradient(cx, cy, radPx * 0.1, cx, cy, radPx);
      grad.addColorStop(0, col.wind);
      grad.addColorStop(1, 'rgba(20, 30, 50, 0.08)');
      ctx.beginPath();
      ctx.arc(cx, cy, radPx, 0, Math.PI * 2);
      ctx.fillStyle = grad;
      ctx.fill();
      ctx.setLineDash([5, 4]);
      ctx.strokeStyle = det ? col.bright : col.stroke;
      ctx.lineWidth = det ? 2.5 : 1.6;
      ctx.stroke();
      ctx.setLineDash([]);

      ctx.beginPath();
      ctx.arc(cx, cy, radPx * (0.45 + pulse * 0.35), 0, Math.PI * 2);
      ctx.strokeStyle = col.stroke;
      ctx.globalAlpha = 0.32;
      ctx.lineWidth = 1.2;
      ctx.stroke();
      ctx.globalAlpha = 1.0;
    } else {
      // Outer danger rim
      ctx.beginPath();
      ctx.arc(cx, cy, radPx, 0, Math.PI * 2);
      ctx.fillStyle = det ? col.bright : col.fill;
      ctx.globalAlpha = det ? 0.58 : 1.0;
      ctx.fill();
      ctx.globalAlpha = 1.0;
      ctx.strokeStyle = det ? '#ffffff' : col.stroke;
      ctx.lineWidth = det ? 3 : 2;
      ctx.stroke();

      // Expanding inner windup fill ring
      if (!det && prog > 0.01) {
        ctx.beginPath();
        ctx.arc(cx, cy, radPx * prog, 0, Math.PI * 2);
        ctx.fillStyle = col.wind;
        ctx.fill();
        ctx.strokeStyle = col.bright;
        ctx.lineWidth = 1.5;
        ctx.stroke();
      } else if (det) {
        ctx.beginPath();
        ctx.arc(cx, cy, radPx * 1.08, 0, Math.PI * 2);
        ctx.strokeStyle = col.bright;
        ctx.globalAlpha = 0.7;
        ctx.lineWidth = 2;
        ctx.stroke();
        ctx.globalAlpha = 1.0;
      }
    }

    if (showLabels && h.shortName && radPx >= 18) {
      drawTelegraphLabel(h.shortName, cx, cy + 3, col.bright);
    }
  }
  ctx.restore();
}

function drawTelegraphLabel(text, x, y, color) {
  const short = text.length > 22 ? text.slice(0, 21) + '…' : text;
  ctx.save();
  ctx.font = 'bold 10px Consolas, "Microsoft YaHei UI", sans-serif';
  ctx.textAlign = 'center';
  ctx.fillStyle = 'rgba(8, 10, 16, 0.72)';
  const tw = ctx.measureText(short).width + 8;
  ctx.fillRect(x - tw * 0.5, y - 9, tw, 13);
  ctx.fillStyle = color;
  ctx.fillText(short, x, y + 1);
  ctx.restore();
}

function drawPlayerRangeRings(px, py, sp, sx, sy, scale) {
  const x = sx(px), y = sy(py);
  ctx.save();
  ctx.setLineDash([5, 5]);
  ctx.lineWidth = 1.2;

  if (sp.preferredMinRange > 0) {
    ctx.beginPath();
    ctx.arc(x, y, sp.preferredMinRange * scale, 0, Math.PI * 2);
    ctx.strokeStyle = 'rgba(78, 230, 148, 0.34)';
    ctx.stroke();
  }
  if (sp.preferredMaxRange > 0) {
    ctx.beginPath();
    ctx.arc(x, y, sp.preferredMaxRange * scale, 0, Math.PI * 2);
    ctx.strokeStyle = 'rgba(110, 178, 255, 0.28)';
    ctx.stroke();
  }
  ctx.setLineDash([]);
  ctx.restore();
}

function drawMoveWaypoint(px, py, target, sx, sy) {
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(sx(px), sy(py));
  ctx.lineTo(sx(target.x), sy(target.y));
  ctx.strokeStyle = 'rgba(56, 217, 255, 0.45)';
  ctx.setLineDash([4, 4]);
  ctx.lineWidth = 1.5;
  ctx.stroke();
  ctx.setLineDash([]);

  ctx.beginPath();
  ctx.arc(sx(target.x), sy(target.y), 3.5, 0, Math.PI * 2);
  ctx.strokeStyle = '#38d9ff';
  ctx.lineWidth = 1.5;
  ctx.stroke();
  ctx.restore();
}

function drawMinion(m, sx, sy, scale) {
  const x = sx(m.x), y = sy(m.y);
  const r = Math.max(4.5, scale * 0.72);
  ctx.save();
  ctx.translate(x, y);
  ctx.beginPath();
  ctx.moveTo(0, -r);
  ctx.lineTo(r, 0);
  ctx.lineTo(0, r);
  ctx.lineTo(-r, 0);
  ctx.closePath();
  ctx.fillStyle = m.isTemp ? '#ff9f43' : '#3ee695';
  ctx.fill();
  ctx.strokeStyle = '#0d1a14';
  ctx.lineWidth = 1.2;
  ctx.stroke();
  ctx.restore();
}

function drawAddEnemy(e, sx, sy, scale) {
  const x = sx(e.x), y = sy(e.y);
  const r = Math.max(6.5, scale * 1.15);
  const name = e.shortName || 'Add';
  const lower = name.toLowerCase();
  const isTotem = lower.includes('totem');
  const isWall = lower.includes('wall');
  const isToad = lower.includes('toad');

  ctx.save();
  ctx.globalAlpha = e.isTargetable ? 1.0 : 0.48;
  ctx.beginPath();
  if (isTotem || isWall) {
    ctx.rect(x - r, y - r, r * 2, r * 2);
    ctx.fillStyle = isTotem ? '#9b59ff' : '#9aa4b8';
  } else {
    ctx.arc(x, y, r, 0, Math.PI * 2);
    ctx.fillStyle = isToad ? '#b8ff3d' : '#ff6b4a';
  }
  ctx.fill();
  ctx.strokeStyle = '#180c0c';
  ctx.lineWidth = 1.8;
  ctx.stroke();

  // Mini HP bar
  const bw = 28, bh = 4;
  const pct = clamp(e.hp / Math.max(1, e.hpMax), 0, 1);
  ctx.fillStyle = 'rgba(10,12,18,0.85)';
  ctx.fillRect(x - bw / 2, y - r - 9, bw, bh);
  ctx.fillStyle = '#ff5768';
  ctx.fillRect(x - bw / 2, y - r - 9, bw * pct, bh);

  ctx.fillStyle = '#e8c5b8';
  ctx.font = '10px Consolas, "Microsoft YaHei UI", sans-serif';
  ctx.textAlign = 'center';
  const short = name.length > 14 ? name.slice(0, 13) + '…' : name;
  ctx.fillText(short, x, y - r - 12);
  ctx.restore();
}

function drawBossEnemy(b, sx, sy, scale) {
  const x = sx(b.x), y = sy(b.y);
  const r = Math.max(12, scale * 2.0);
  ctx.save();
  ctx.globalAlpha = !b.isAlive ? 0.28 : (b.isTargetable ? 1.0 : 0.42);

  // Facing direction indicator
  if (b.isAlive && Number.isFinite(b.rotation)) {
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.arc(x, y, r + 6, b.rotation - 0.35, b.rotation + 0.35);
    ctx.closePath();
    ctx.fillStyle = 'rgba(255, 209, 102, 0.35)';
    ctx.fill();
  }

  // Boss hexagonal medallion
  ctx.beginPath();
  for (let i = 0; i < 6; i++) {
    const a = (i * Math.PI) / 3 - Math.PI / 6;
    const vx = x + Math.cos(a) * r;
    const vy = y + Math.sin(a) * r;
    if (i === 0) ctx.moveTo(vx, vy); else ctx.lineTo(vx, vy);
  }
  ctx.closePath();
  const bg = ctx.createRadialGradient(x, y, 2, x, y, r);
  bg.addColorStop(0, '#ff4d5a');
  bg.addColorStop(1, '#7a1120');
  ctx.fillStyle = bg;
  ctx.fill();
  ctx.strokeStyle = b.actionPhase === 'Windup' ? '#ffe066' : (b.actionPhase === 'Active' ? '#ffffff' : '#ff9944');
  ctx.lineWidth = b.actionName ? 3 : 2.2;
  ctx.stroke();

  // Phase badge inside boss marker
  ctx.fillStyle = '#fff5d6';
  ctx.font = 'bold 11px Consolas, sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(b.isAlive ? ('P' + (b.phase || 1)) : '✖', x, y + 4);

  // Local HP bar above boss
  ctx.globalAlpha = 1.0;
  const bw = 64, bh = 6;
  const hpPct = clamp(b.hp / Math.max(1, b.hpMax), 0, 1);
  ctx.fillStyle = 'rgba(8, 10, 16, 0.88)';
  ctx.fillRect(x - bw / 2 - 1, y - r - 14, bw + 2, bh + 2);
  ctx.fillStyle = '#e63946';
  ctx.fillRect(x - bw / 2, y - r - 13, bw * hpPct, bh);

  // Casting bar + active skill name above head
  if (b.isAlive && b.actionName) {
    const cw = 88, ch = 5;
    const cy = y - r - 24;
    ctx.fillStyle = 'rgba(10, 12, 20, 0.9)';
    ctx.fillRect(x - cw / 2 - 1, cy - 1, cw + 2, ch + 2);
    ctx.fillStyle = b.actionPhase === 'Active' ? '#ff4757' : (b.actionPhase === 'Recovery' ? '#6c7a9c' : '#ffd166');
    ctx.fillRect(x - cw / 2, cy, cw * clamp(b.actionProgress || 0, 0, 1), ch);

    const phaseZh = b.actionPhase === 'Windup' ? '蓄力' : (b.actionPhase === 'Active' ? '判定' : '后摇');
    const lbl = `${b.actionName} (${phaseZh})`;
    ctx.font = 'bold 10px "Microsoft YaHei UI", Consolas, sans-serif';
    ctx.fillStyle = '#ffe699';
    ctx.fillText(lbl, x, cy - 4);
  } else if (!b.isTargetable && b.isAlive) {
    ctx.font = 'bold 10px "Microsoft YaHei UI", sans-serif';
    ctx.fillStyle = '#b794ff';
    ctx.fillText('不可选中 / 转阶段', x, y - r - 18);
  }
  ctx.restore();
}

function drawPlayer(snap, sx, sy, scale, showDecision) {
  const x = sx(snap.px), y = sy(snap.py);
  const r = Math.max(9, scale * 1.45);
  ctx.save();

  // Dodge Roll Cyan Afterimage Trail
  if (snap.dodgeIframe && snap.trail.length) {
    for (const pt of snap.trail) {
      const a = Math.max(0.08, 0.45 - pt.age * 0.09);
      ctx.beginPath();
      ctx.arc(sx(pt.x), sy(pt.y), r * (1.0 - pt.age * 0.07), 0, Math.PI * 2);
      ctx.fillStyle = `rgba(56, 217, 255, ${a.toFixed(2)})`;
      ctx.fill();
    }
    // Bright iFrame halo
    ctx.beginPath();
    ctx.arc(x, y, r + 6, 0, Math.PI * 2);
    ctx.strokeStyle = '#38f2ff';
    ctx.lineWidth = 2.5;
    ctx.shadowColor = '#38d9ff';
    ctx.shadowBlur = 12;
    ctx.stroke();
    ctx.shadowBlur = 0;
  }

  // HP & ES Radial Arcs around player
  const arcR = r + 3.5;
  const hpPct = clamp(snap.hp / Math.max(1, snap.hpMax), 0, 1);
  ctx.beginPath();
  ctx.arc(x, y, arcR, 0, Math.PI * 2);
  ctx.strokeStyle = 'rgba(255,255,255,0.12)';
  ctx.lineWidth = 3;
  ctx.stroke();

  if (hpPct > 0) {
    ctx.beginPath();
    ctx.arc(x, y, arcR, -Math.PI * 0.5, -Math.PI * 0.5 + Math.PI * 2 * hpPct);
    ctx.strokeStyle = hpPct > 0.5 ? '#4ee694' : (hpPct > 0.25 ? '#ffd166' : '#ff4757');
    ctx.lineWidth = 3;
    ctx.stroke();
  }
  if (snap.esMax > 0 && snap.es > 0) {
    const esPct = clamp(snap.es / Math.max(1, snap.esMax), 0, 1);
    ctx.beginPath();
    ctx.arc(x, y, arcR + 3.5, -Math.PI * 0.5, -Math.PI * 0.5 + Math.PI * 2 * esPct);
    ctx.strokeStyle = '#4adfff';
    ctx.lineWidth = 2;
    ctx.stroke();
  }

  // Player core body
  ctx.beginPath();
  ctx.arc(x, y, r, 0, Math.PI * 2);
  ctx.fillStyle = snap.hp <= 0 ? '#66333c' : (snap.dodgeIframe ? '#2be6ff' : '#2f9dff');
  ctx.fill();
  ctx.strokeStyle = '#ffffff';
  ctx.lineWidth = 1.8;
  ctx.stroke();

  ctx.fillStyle = '#ffffff';
  ctx.font = 'bold 10px Consolas, sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText(snap.hp <= 0 ? '☠' : '我', x, y + 3.5);

  // Live AI Decision pill
  if (showDecision && (snap.actionText || snap.decisionReason)) {
    const raw = snap.actionText || snap.decisionReason;
    const lbl = raw.length > 26 ? raw.slice(0, 25) + '…' : raw;
    ctx.font = '10px "Microsoft YaHei UI", Consolas, sans-serif';
    const tw = ctx.measureText(lbl).width + 10;
    const bx = x - tw * 0.5;
    const by = y + r + 10;
    ctx.fillStyle = 'rgba(13, 18, 30, 0.88)';
    ctx.strokeStyle = snap.dodgeIframe ? '#38d9ff' : '#3e527a';
    ctx.lineWidth = 1;
    ctx.fillRect(bx, by, tw, 15);
    ctx.strokeRect(bx, by, tw, 15);
    ctx.fillStyle = snap.dodgeIframe ? '#8cf6ff' : '#cfe2ff';
    ctx.fillText(lbl, x, by + 11);
  }
  ctx.restore();
}

function drawProjectile(p, sx, sy, scale) {
  const x = sx(p.x), y = sy(p.y);
  const col = elemColor(p.element);
  const r = Math.max(3, Math.min(7, (p.radius || 2) * scale * 0.45));
  ctx.save();
  // Motion tail
  const spd = Math.hypot(p.vx || 0, p.vy || 0);
  if (spd > 1) {
    const tx = x - (p.vx / spd) * 14;
    const ty = y - (p.vy / spd) * 14;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(tx, ty);
    ctx.strokeStyle = p.isHostile ? col.stroke : '#7ff7c4';
    ctx.globalAlpha = 0.65;
    ctx.lineWidth = Math.max(2, r * 0.85);
    ctx.stroke();
    ctx.globalAlpha = 1.0;
  }

  ctx.beginPath();
  ctx.arc(x, y, r, 0, Math.PI * 2);
  ctx.fillStyle = p.isHostile ? col.bright : '#a6ffdc';
  ctx.fill();
  ctx.strokeStyle = p.isHostile ? col.stroke : '#20c997';
  ctx.lineWidth = 1.5;
  ctx.stroke();
  ctx.restore();
}

function drawFloatingPopups(sx, sy, playMs) {
  ctx.save();
  ctx.textAlign = 'center';

  // Player damage & DODGE events
  for (const ev of state.timelineEvents) {
    const age = playMs - ev.tMs;
    if (age < 0 || age > 950) continue;
    const t = age / 950;
    const alpha = clamp(1 - t * t, 0, 1);
    const px = sx(ev.x);
    const py = sy(ev.y) - 18 - t * 34;

    if (ev.kind === 'hit' || ev.kind === 'death') {
      ctx.globalAlpha = alpha;
      ctx.font = ev.kind === 'death' ? 'bold 16px "Microsoft YaHei UI", sans-serif' : 'bold 14px Consolas, sans-serif';
      const txt = ev.kind === 'death' ? '💀 阵亡!' : `-${ev.dmg} HP`;
      ctx.strokeStyle = '#090a10';
      ctx.lineWidth = 3;
      ctx.strokeText(txt, px, py);
      ctx.fillStyle = '#ff4d5e';
      ctx.fillText(txt, px, py);
    } else if (ev.kind === 'dodge') {
      ctx.globalAlpha = alpha;
      ctx.font = 'bold 12px Consolas, "Microsoft YaHei UI", sans-serif';
      const txt = 'DODGE!';
      ctx.strokeStyle = '#090a10';
      ctx.lineWidth = 3;
      ctx.strokeText(txt, px, py - 6);
      ctx.fillStyle = '#38f2ff';
      ctx.fillText(txt, px, py - 6);
    }
  }

  // Subtle gold damage numbers on enemies
  for (const d of state.enemyDmgPopups) {
    const age = playMs - d.tMs;
    if (age < 0 || age > 650) continue;
    const t = age / 650;
    const alpha = clamp((1 - t) * 0.9, 0, 1);
    const jitter = ((d.tMs % 37) - 18) * 0.6;
    const px = sx(d.x) + jitter;
    const py = sy(d.y) - 16 - t * 24;
    ctx.globalAlpha = alpha;
    ctx.font = d.isBoss ? 'bold 12px Consolas, sans-serif' : '11px Consolas, sans-serif';
    ctx.fillStyle = '#ffe082';
    ctx.fillText(`-${d.dmg}`, px, py);
  }
  ctx.globalAlpha = 1.0;
  ctx.restore();
}

function drawHudOverlays(snap, boss, cw, ch, scale, playMs) {
  ctx.save();
  // Top Center Boss Health Bar
  if (boss && state.replay.boss) {
    const bw = Math.min(440, cw - 40);
    const bx = (cw - bw) * 0.5;
    const by = 10;
    const pct = clamp(boss.hp / Math.max(1, boss.hpMax), 0, 1);

    ctx.fillStyle = 'rgba(12, 14, 22, 0.88)';
    ctx.strokeStyle = '#4a3525';
    ctx.lineWidth = 1.5;
    ctx.fillRect(bx, by, bw, 28);
    ctx.strokeRect(bx, by, bw, 28);

    const hg = ctx.createLinearGradient(bx, by, bx + bw, by);
    hg.addColorStop(0, '#9e1b2a');
    hg.addColorStop(1, '#e63946');
    ctx.fillStyle = hg;
    ctx.fillRect(bx + 2, by + 16, (bw - 4) * pct, 10);

    ctx.fillStyle = '#ffe5a3';
    ctx.font = 'bold 12px "Microsoft YaHei UI", sans-serif';
    ctx.textAlign = 'left';
    ctx.fillText(`${state.replay.boss.nameZh} [P${boss.phase || 1}]`, bx + 7, by + 12);
    ctx.textAlign = 'right';
    ctx.font = 'bold 11px Consolas, monospace';
    ctx.fillStyle = '#ffffff';
    ctx.fillText(`${boss.hp} / ${boss.hpMax} (${(pct * 100).toFixed(1)}%)`, bx + bw - 7, by + 12);
  }

  // Bottom-Left Player Vitals Bar
  const vx = 12, vy = ch - 32;
  ctx.fillStyle = 'rgba(12, 15, 24, 0.86)';
  ctx.strokeStyle = '#2d3650';
  ctx.lineWidth = 1;
  ctx.fillRect(vx, vy, 282, 24);
  ctx.strokeRect(vx, vy, 282, 24);
  ctx.font = 'bold 11px Consolas, monospace';
  ctx.textAlign = 'left';
  ctx.fillStyle = '#ff6b78';
  ctx.fillText(`HP ${snap.hp}/${snap.hpMax}`, vx + 8, vy + 16);
  ctx.fillStyle = '#5ce6ff';
  ctx.fillText(`ES ${snap.es}/${snap.esMax}`, vx + 106, vy + 16);
  ctx.fillStyle = '#75aaff';
  ctx.fillText(`MP ${snap.mana}/${snap.manaMax}`, vx + 194, vy + 16);

  // Bottom-Right Scale Bar (10 cells)
  const barPx = 10 * scale;
  const rx = cw - 16;
  const ry = ch - 14;
  ctx.strokeStyle = '#9aa8c7';
  ctx.lineWidth = 2;
  ctx.beginPath();
  ctx.moveTo(rx - barPx, ry);
  ctx.lineTo(rx, ry);
  ctx.moveTo(rx - barPx, ry - 4);
  ctx.lineTo(rx - barPx, ry + 4);
  ctx.moveTo(rx, ry - 4);
  ctx.lineTo(rx, ry + 4);
  ctx.stroke();
  ctx.fillStyle = '#9aa8c7';
  ctx.font = '10px Consolas, "Microsoft YaHei UI", sans-serif';
  ctx.textAlign = 'right';
  ctx.fillText('10 格', rx, ry - 6);

  // Center-Top Transient Phase / Kill Banner
  for (let i = state.timelineEvents.length - 1; i >= 0; i--) {
    const ev = state.timelineEvents[i];
    if (ev.kind !== 'phase' && ev.kind !== 'kill' && ev.kind !== 'death') continue;
    const age = playMs - ev.tMs;
    if (age >= 0 && age <= 1650) {
      const a = age < 1200 ? 1 : clamp((1650 - age) / 450, 0, 1);
      ctx.globalAlpha = a;
      ctx.font = 'bold 13px "Microsoft YaHei UI", sans-serif';
      const txt = ev.kind === 'phase' ? `⚡ ${ev.text}` : (ev.kind === 'kill' ? `🏆 ${ev.text}` : `💀 ${ev.text}`);
      const tw = ctx.measureText(txt).width + 24;
      ctx.fillStyle = ev.kind === 'death' ? 'rgba(110, 18, 32, 0.92)' : 'rgba(30, 26, 48, 0.92)';
      ctx.strokeStyle = ev.kind === 'death' ? '#ff4757' : '#ffd166';
      ctx.lineWidth = 1.5;
      ctx.fillRect((cw - tw) * 0.5, 44, tw, 24);
      ctx.strokeRect((cw - tw) * 0.5, 44, tw, 24);
      ctx.fillStyle = ev.kind === 'death' ? '#ffd0d6' : '#ffe699';
      ctx.textAlign = 'center';
      ctx.fillText(txt, cw * 0.5, 60);
      ctx.globalAlpha = 1.0;
      break;
    }
  }
  ctx.restore();
}

function highlightActiveEventRow(tMs) {
  const items = $('eventLog').querySelectorAll('.ev-item');
  if (!items.length) return;
  let active = -1;
  for (let i = 0; i < items.length; i++) {
    const et = Number(items[i].dataset.tms);
    if (et <= tMs) active = i;
    else break;
  }
  if (active === state.activeEventIdx) return;
  if (state.activeEventIdx >= 0 && items[state.activeEventIdx]) {
    items[state.activeEventIdx].classList.remove('active');
  }
  state.activeEventIdx = active;
  if (active >= 0 && items[active]) {
    items[active].classList.add('active');
  }
}

initApp();
</script>
</body>
</html>
""";
}
