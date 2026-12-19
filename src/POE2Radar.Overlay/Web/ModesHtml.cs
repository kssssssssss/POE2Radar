namespace POE2Radar.Overlay.Web;

public static class ModesHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>POE2Radar · 模式、玩法与方案管理</title>
<style>
*{box-sizing:border-box;margin:0;padding:0}
:root{
  --bg:#14151e;
  --bg-elev:#1b1d29;
  --panel:#222433;
  --panel-alt:#282b3d;
  --border:#363a52;
  --border-hi:#4d5478;
  --text:#e4e7f2;
  --text-dim:#9aa2bc;
  --text-muted:#737b96;
  --accent:#78b4ff;
  --accent-bg:#223452;
  --green:#4ade80;
  --green-bg:#163626;
  --amber:#fbbf24;
  --amber-bg:#3b2c12;
  --orange:#fb923c;
  --orange-bg:#3d2414;
  --red:#f87171;
  --red-bg:#3f1b20;
  --purple:#c084fc;
  --purple-bg:#2e1f44;
  --cyan:#38bdf8;
  --cyan-bg:#153243;
}
html,body{height:100%;background:var(--bg);color:var(--text);font-family:'Microsoft YaHei UI','Segoe UI',system-ui,sans-serif;font-size:13px;line-height:1.45}
a{color:var(--accent);text-decoration:none}
a:hover{text-decoration:underline}
button,input,select,textarea{font-family:inherit;font-size:13px;color:var(--text)}
button{cursor:pointer}
button:disabled{opacity:.48;cursor:not-allowed}

/* Header */
.topbar{
  display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;
  padding:10px 16px;background:var(--bg-elev);border-bottom:1px solid var(--border);
  position:sticky;top:0;z-index:40
}
.topbar-left{display:flex;align-items:center;gap:12px;flex-wrap:wrap}
.topbar h1{font-size:16px;font-weight:700;color:var(--accent);letter-spacing:.2px}
.offline-badge{
  display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:999px;
  background:linear-gradient(90deg,#16382b,#1b3348);border:1px solid #2f8564;
  color:#8ef3c5;font-size:12px;font-weight:700;letter-spacing:.2px
}
.topbar-right{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.nav-link{
  display:inline-flex;align-items:center;gap:4px;padding:5px 10px;border-radius:6px;
  background:var(--panel);border:1px solid var(--border);color:#cfe4ff;font-size:12px;font-weight:500
}
.nav-link:hover{background:var(--panel-alt);border-color:var(--border-hi);text-decoration:none}
.lang-btn{
  padding:5px 12px;border-radius:6px;background:#263859;border:1px solid #5278b0;
  color:#d9ebff;font-size:12px;font-weight:600
}
.lang-btn:hover{background:#324a74}

/* Banners */
.corrupt-banner{
  margin:10px 16px 0;padding:10px 14px;border-radius:8px;
  background:var(--amber-bg);border:1px solid #b47817;color:#fde68a;display:none
}
.corrupt-banner.show{display:block}
.corrupt-banner h3{font-size:13px;margin-bottom:4px;color:#fcd34d}
.corrupt-list{margin-top:6px;padding-left:18px;font-size:12px}
.corrupt-list li{margin-bottom:3px}
.corrupt-list code{background:rgba(0,0,0,.35);padding:1px 5px;border-radius:4px;color:#fff}

/* 3-column workspace */
.workspace{
  display:grid;
  grid-template-columns:295px minmax(420px,1.15fr) minmax(410px,1.08fr);
  gap:12px;padding:12px 16px 20px;align-items:start
}
@media (max-width:1280px){
  .workspace{grid-template-columns:270px 1fr;grid-template-rows:auto auto}
  .col-right{grid-column:1 / -1}
}
@media (max-width:860px){
  .workspace{grid-template-columns:1fr}
}

.column{
  background:var(--bg-elev);border:1px solid var(--border);border-radius:10px;
  display:flex;flex-direction:column;min-width:0
}
.col-head{
  padding:10px 12px;border-bottom:1px solid var(--border);
  display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap
}
.col-title{font-size:14px;font-weight:700;color:#d6e5ff;display:flex;align-items:center;gap:6px}
.col-body{padding:12px;display:flex;flex-direction:column;gap:10px}

/* Buttons */
.btn{
  display:inline-flex;align-items:center;justify-content:center;gap:5px;
  padding:5px 10px;border-radius:6px;border:1px solid var(--border);
  background:var(--panel-alt);color:var(--text);font-size:12px;font-weight:600;
  transition:background .12s,border-color .12s
}
.btn:hover:not(:disabled){background:#343850;border-color:var(--border-hi)}
.btn-primary{background:#2a4d82;border-color:#4f7dc4;color:#e6f2ff}
.btn-primary:hover:not(:disabled){background:#3560a1}
.btn-success{background:#1b5234;border-color:#349860;color:#d1fae5}
.btn-success:hover:not(:disabled){background:#226942}
.btn-danger{background:#5c2028;border-color:#a83847;color:#fecaca}
.btn-danger:hover:not(:disabled){background:#752832}
.btn-amber{background:#523a12;border-color:#a3721c;color:#fef3c7}
.btn-amber:hover:not(:disabled){background:#6b4c18}
.btn-xs{padding:3px 7px;font-size:11px;border-radius:5px}

/* Left Panel: Profiles */
.profile-toolbar{display:grid;grid-template-columns:repeat(3,1fr);gap:6px}
.profile-search{
  width:100%;padding:6px 9px;border-radius:6px;border:1px solid var(--border);
  background:var(--bg);color:var(--text);font-size:12px
}
.profile-search:focus{outline:none;border-color:var(--accent)}
.profile-list{display:flex;flex-direction:column;gap:7px;max-height:calc(100vh - 230px);overflow-y:auto;padding-right:2px}
.profile-card{
  padding:9px 10px;border-radius:8px;background:var(--panel);border:1px solid var(--border);
  cursor:pointer;transition:border-color .12s,background .12s
}
.profile-card:hover{border-color:var(--border-hi);background:var(--panel-alt)}
.profile-card.selected{border-color:var(--accent);background:#202d45;box-shadow:inset 3px 0 0 var(--accent)}
.profile-card-top{display:flex;align-items:flex-start;justify-content:space-between;gap:6px}
.profile-name{font-weight:700;font-size:13px;color:#fff;word-break:break-word}
.profile-id{font-family:Consolas,monospace;font-size:11px;color:var(--text-muted);margin-top:2px;word-break:break-all}
.chip-row{display:flex;flex-wrap:wrap;gap:4px;margin-top:6px}
.chip{
  display:inline-flex;align-items:center;gap:3px;padding:1px 6px;border-radius:4px;
  font-size:11px;font-weight:600;border:1px solid transparent
}
.chip-mode{background:#233252;color:#9cc7ff;border-color:#3a568a}
.chip-preset{background:#2f2448;color:#d8b4fe;border-color:#5b3d8f}
.chip-active{background:var(--green-bg);color:var(--green);border-color:#2b7a4b}
.chip-mech{background:#1b2030;color:#b6c2df;border-color:#343c57;font-weight:500}
.chip-zone{background:#182b3a;color:#7dd3fc;border-color:#2c5674;font-family:Consolas,monospace}
.chip-sim{background:var(--purple-bg);color:var(--purple);border-color:#6b46a8}
.chip-warn{background:var(--amber-bg);color:var(--amber);border-color:#9e6a14}
.chip-err{background:var(--red-bg);color:var(--red);border-color:#9e2a38}

/* Center Panel: Form */
.dirty-pill{
  display:none;align-items:center;gap:5px;padding:2px 8px;border-radius:999px;
  background:var(--amber-bg);border:1px solid #b47817;color:#fcd34d;font-size:11px;font-weight:700
}
.dirty-pill.show{display:inline-flex}
.validation-banner{
  display:none;padding:10px 12px;border-radius:8px;
  background:var(--red-bg);border:1px solid #b83847;color:#fecaca
}
.validation-banner.show{display:block}
.validation-banner h4{font-size:13px;color:#fca5a5;margin-bottom:5px}
.validation-list{padding-left:18px;font-size:12px}
.validation-list li{margin-bottom:3px}
.validation-link{color:#fde047;cursor:pointer;text-decoration:underline;background:none;border:none;padding:0;font-size:12px;text-align:left}

.card{background:var(--panel);border:1px solid var(--border);border-radius:8px;padding:11px 12px}
.card-title{font-size:13px;font-weight:700;color:#9cc7ff;margin-bottom:8px;display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap}

.form-grid{display:grid;grid-template-columns:1fr 1fr;gap:9px}
@media (max-width:640px){.form-grid{grid-template-columns:1fr}}
.form-field{display:flex;flex-direction:column;gap:4px;min-width:0}
.form-field.full{grid-column:1 / -1}
.form-label{font-size:12px;font-weight:600;color:#cbd5ee;display:flex;align-items:center;justify-content:space-between;gap:6px}
.form-hint{font-size:11px;color:var(--text-muted)}
.input,.select,.textarea{
  width:100%;padding:6px 8px;border-radius:6px;border:1px solid var(--border);
  background:var(--bg);color:var(--text);font-size:13px
}
.input:focus,.select:focus,.textarea:focus{outline:none;border-color:var(--accent)}
.input[readonly]{opacity:.72;background:#171823;cursor:not-allowed}
.textarea{min-height:58px;resize:vertical}
.field-invalid{border-color:#ef4444 !important;box-shadow:0 0 0 2px rgba(239,68,68,.25) !important}
.field-err-msg{font-size:11px;color:#fca5a5;min-height:0}

.mode-info-box{
  margin-top:4px;padding:8px 10px;border-radius:6px;background:#191d2b;
  border:1px solid #303a59;font-size:12px;display:flex;flex-direction:column;gap:4px
}
.mode-info-box .rule-lbl{color:var(--accent);font-weight:700}
.campaign-box{
  margin-top:6px;padding:9px 10px;border-radius:6px;background:#172230;
  border:1px solid #2e4c6b;display:flex;flex-direction:column;gap:6px
}
.campaign-note{font-size:11.5px;color:#fde68a;background:rgba(180,120,23,.16);border:1px solid rgba(180,120,23,.4);padding:6px 8px;border-radius:5px}

.settings-grid{display:grid;grid-template-columns:1fr 1fr;gap:8px}
@media (max-width:640px){.settings-grid{grid-template-columns:1fr}}
.setting-item{
  padding:8px 9px;border-radius:6px;background:#191b27;border:1px solid #2e3247;
  display:flex;flex-direction:column;gap:4px
}
.setting-item.invalid-wrap{border-color:#ef4444;background:#2a171c}
.toggle-row{display:flex;align-items:center;gap:8px;cursor:pointer;user-select:none}
.toggle-row input[type=checkbox]{width:16px;height:16px;accent-color:var(--accent);cursor:pointer}

/* Mechanics editor */
.mech-list{display:flex;flex-direction:column;gap:8px}
.mech-card{
  border-radius:8px;background:#1a1c28;border:1px solid var(--border);
  overflow:hidden;transition:border-color .12s
}
.mech-card.enabled{border-color:#3f5c8f;background:#1c2132}
.mech-card.incompatible-enabled{border-color:#ef4444;background:#291920}
.mech-card.has-error{border-color:#ef4444}
.mech-head{
  padding:8px 10px;display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap
}
.mech-head-left{display:flex;align-items:center;gap:8px;flex-wrap:wrap;min-width:0}
.mech-check{width:17px;height:17px;accent-color:var(--accent);cursor:pointer}
.mech-name{font-weight:700;font-size:13px;color:#fff}
.mech-id-tag{font-family:Consolas,monospace;font-size:11px;color:var(--text-muted)}
.mech-head-right{display:flex;align-items:center;gap:5px;flex-wrap:wrap}
.prio-input{
  width:68px;padding:3px 6px;border-radius:5px;border:1px solid var(--border);
  background:var(--bg);color:#fff;font-size:12px;text-align:center
}
.mech-sub{padding:0 10px 8px;font-size:11.5px;color:var(--text-dim);display:flex;flex-direction:column;gap:4px}
.mech-settings{padding:8px 10px 10px;border-top:1px solid #2c3045;background:#151722}
.mech-settings.collapsed{display:none}

.save-bar{
  position:sticky;bottom:0;z-index:20;
  display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;
  padding:10px 12px;background:#1e2234;border-top:1px solid var(--border-hi);border-radius:0 0 10px 10px
}

/* Right Panel: Simulation */
.sim-controls{display:flex;flex-direction:column;gap:8px}
.sim-row{display:flex;gap:8px;align-items:flex-end;flex-wrap:wrap}
.sim-scenario-desc{font-size:11.5px;color:var(--text-dim);background:#181a26;padding:6px 8px;border-radius:6px;border:1px solid #2d3147}
.dirty-sim-warn{
  display:none;padding:6px 9px;border-radius:6px;font-size:11.5px;
  background:var(--amber-bg);border:1px solid #a3721c;color:#fde68a
}
.dirty-sim-warn.show{display:block}

/* Status pills */
.st-pill{display:inline-flex;align-items:center;gap:4px;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:700;border:1px solid transparent}
.st-Completed{background:var(--green-bg);color:var(--green);border-color:#2b7a4b}
.st-Failed{background:var(--red-bg);color:var(--red);border-color:#a83847}
.st-BlockedUnknownZone{background:var(--orange-bg);color:var(--orange);border-color:#b55b1c}
.st-Timeout{background:var(--amber-bg);color:var(--amber);border-color:#a87216}
.st-Cancelled{background:#292d3e;color:#cbd5e1;border-color:#525a75}
.st-Running,.st-InProgress{background:var(--cyan-bg);color:var(--cyan);border-color:#2a7ea6}
.st-Pending,.st-NotEncountered{background:#232636;color:#94a3b8;border-color:#434963}
.st-Disabled{background:#1c1e2b;color:#64748b;border-color:#34384c}
.st-Incompatible{background:var(--orange-bg);color:var(--orange);border-color:#b85a1c}
.st-Skipped{background:var(--amber-bg);color:var(--amber);border-color:#9e6b15}
.st-Expired{background:#3d2d12;color:#fbbf24;border-color:#b37b16}
.st-Discovered{background:#1b314a;color:#7dd3fc;border-color:#326a9e}

.progress-track{height:8px;background:#141621;border-radius:999px;overflow:hidden;border:1px solid #2e334a;margin:6px 0}
.progress-fill{height:100%;background:linear-gradient(90deg,#3b82f6,#4ade80);transition:width .2s}

.metric-grid{display:grid;grid-template-columns:repeat(3,1fr);gap:6px;margin-top:6px}
@media (max-width:520px){.metric-grid{grid-template-columns:repeat(2,1fr)}}
.metric-box{padding:6px 8px;border-radius:6px;background:#181a26;border:1px solid #2c3046}
.metric-k{font-size:10.5px;color:var(--text-muted)}
.metric-v{font-size:13px;font-weight:700;color:#fff;font-family:Consolas,monospace;margin-top:2px}
.backend-zero-pill{
  display:inline-flex;align-items:center;gap:5px;padding:3px 9px;border-radius:999px;
  font-size:11.5px;font-weight:700;background:var(--green-bg);color:var(--green);border:1px solid #2e8453
}
.backend-zero-pill.violated{background:var(--red-bg);color:var(--red);border-color:#b83847}

.obj-list{display:flex;flex-wrap:wrap;gap:4px;margin-top:6px}

.outcome-grid{display:grid;grid-template-columns:1fr 1fr;gap:7px}
@media (max-width:600px){.outcome-grid{grid-template-columns:1fr}}
.outcome-card{
  padding:8px 9px;border-radius:7px;background:#181a26;border:1px solid #2e3349;
  display:flex;flex-direction:column;gap:4px
}
.outcome-top{display:flex;align-items:center;justify-content:space-between;gap:6px}
.outcome-sum{font-size:11.5px;color:var(--text-dim)}
.outcome-meta{font-size:11px;color:var(--text-muted);display:flex;gap:8px;flex-wrap:wrap;font-family:Consolas,monospace}

/* Timeline Table */
.table-wrap{max-height:310px;overflow:auto;border:1px solid var(--border);border-radius:6px;background:#161822}
table.timeline{width:100%;border-collapse:collapse;font-size:11.5px}
table.timeline th{
  position:sticky;top:0;z-index:2;text-align:left;padding:6px 7px;
  background:#1f2336;color:#9cc7ff;border-bottom:1px solid var(--border);white-space:nowrap
}
table.timeline td{padding:6px 7px;border-bottom:1px solid #262a3d;vertical-align:top}
table.timeline tr:hover td{background:#1e2233}
.skipped-item{
  margin-bottom:3px;padding:3px 5px;border-radius:4px;background:#261f16;
  border-left:2px solid var(--amber);font-size:11px;color:#fde68a
}
.kind-tag{display:inline-block;padding:1px 5px;border-radius:3px;font-size:10px;font-weight:700;background:#26324d;color:#9cc7ff;margin-right:4px}

/* Compare panel */
.compare-grid{display:grid;grid-template-columns:1fr 1fr;gap:8px}
@media (max-width:560px){.compare-grid{grid-template-columns:1fr}}
.compare-result{margin-top:8px;padding:9px 10px;border-radius:7px;background:#171a26;border:1px solid #324066;display:flex;flex-direction:column;gap:7px}
.diff-list{padding-left:18px;font-size:12px;color:#dbe4ff}
.diff-list li{margin-bottom:3px}

/* Modals */
.modal-backdrop{
  display:none;position:fixed;inset:0;z-index:100;background:rgba(7,8,14,.74);
  align-items:center;justify-content:center;padding:16px
}
.modal-backdrop.open{display:flex}
.modal-box{
  width:100%;max-width:480px;background:var(--bg-elev);border:1px solid var(--border-hi);
  border-radius:10px;box-shadow:0 18px 48px rgba(0,0,0,.55);overflow:hidden
}
.modal-head{padding:12px 14px;border-bottom:1px solid var(--border);display:flex;align-items:center;justify-content:space-between}
.modal-head h3{font-size:14px;color:#dbeafe}
.modal-body{padding:14px;display:flex;flex-direction:column;gap:10px}
.modal-foot{padding:10px 14px;border-top:1px solid var(--border);display:flex;justify-content:flex-end;gap:8px;flex-wrap:wrap;background:#171925}

/* Toast */
.toast-stack{position:fixed;right:16px;bottom:16px;z-index:120;display:flex;flex-direction:column;gap:8px;max-width:380px}
.toast{
  padding:9px 12px;border-radius:8px;background:#21273b;border:1px solid var(--border-hi);
  color:#f1f5f9;font-size:12.5px;box-shadow:0 10px 28px rgba(0,0,0,.45)
}
.toast.ok{background:#163827;border-color:#2e8b57;color:#d1fae5}
.toast.err{background:#421a20;border-color:#b83847;color:#fecaca}
.toast.warn{background:#3d2b11;border-color:#b47817;color:#fef3c7}

.empty-state{padding:18px;text-align:center;color:var(--text-muted);font-size:12px;background:#181a26;border:1px dashed var(--border);border-radius:7px}
.mono{font-family:Consolas,monospace}
</style>
</head>
<body>

<header class="topbar">
  <div class="topbar-left">
    <h1 id="hdr-title">POE2Radar · 模式、玩法与方案管理</h1>
    <span class="offline-badge" id="hdr-offline-badge" data-testid="offline-badge">🔒 离线模拟 · 不连接游戏</span>
  </div>
  <div class="topbar-right">
    <a class="nav-link" href="/" id="nav-dashboard">← 仪表盘</a>
    <a class="nav-link" href="/passive-tree" id="nav-tree">🌳 天赋树</a>
    <button type="button" class="lang-btn" id="btn-lang" data-testid="lang-toggle">中文 / EN</button>
  </div>
</header>

<section class="corrupt-banner" id="corrupt-banner" data-testid="corrupted-banner" role="alert">
  <h3 id="corrupt-title"></h3>
  <div id="corrupt-desc" style="font-size:12px"></div>
  <ul class="corrupt-list" id="corrupt-list"></ul>
</section>

<main class="workspace">
  <!-- LEFT COLUMN: Run Profiles -->
  <section class="column col-left" aria-label="Run Profiles">
    <div class="col-head">
      <div class="col-title">
        <span id="lbl-profiles-title">方案列表</span>
        <span class="chip chip-mech" id="profiles-count">0</span>
      </div>
    </div>
    <div class="col-body">
      <div class="profile-toolbar">
        <button type="button" class="btn btn-primary" id="btn-new-profile" data-testid="btn-new">新建</button>
        <button type="button" class="btn" id="btn-dup-profile" data-testid="btn-duplicate">复制</button>
        <button type="button" class="btn" id="btn-rename-profile" data-testid="btn-rename">重命名</button>
        <button type="button" class="btn btn-danger" id="btn-del-profile" data-testid="btn-delete">删除</button>
        <button type="button" class="btn" id="btn-import-profile" data-testid="btn-import">导入 JSON</button>
        <button type="button" class="btn" id="btn-export-profile" data-testid="btn-export">导出 JSON</button>
      </div>
      <input type="text" class="profile-search" id="profile-search" placeholder="筛选方案名称或 ID..." />
      <div class="profile-list" id="profile-list" data-testid="profile-list"></div>
    </div>
  </section>

  <!-- CENTER COLUMN: Profile Editor -->
  <section class="column col-center" aria-label="Profile Editor">
    <div class="col-head">
      <div class="col-title">
        <span id="lbl-editor-title">方案配置表单</span>
        <span class="chip chip-preset" id="editor-status-badge" style="display:none"></span>
      </div>
      <span class="dirty-pill" id="dirty-pill" data-testid="dirty-indicator">● 未保存更改</span>
    </div>

    <div class="col-body">
      <div class="validation-banner" id="validation-banner" data-testid="validation-banner" role="alert">
        <h4 id="validation-title"></h4>
        <ul class="validation-list" id="validation-list"></ul>
      </div>

      <!-- Basic Info -->
      <div class="card">
        <div class="card-title"><span id="lbl-basic-title">基础配置</span></div>
        <div class="form-grid">
          <div class="form-field">
            <label class="form-label" for="field-id">
              <span id="lbl-field-id">方案 ID</span>
              <span class="form-hint mono">a-z 0-9 _ -</span>
            </label>
            <input type="text" class="input mono" id="field-id" data-field="id" autocomplete="off" />
            <div class="field-err-msg" data-err-for="id"></div>
          </div>

          <div class="form-field">
            <label class="form-label" for="field-name">
              <span id="lbl-field-name">方案名称</span>
            </label>
            <input type="text" class="input" id="field-name" data-field="name" autocomplete="off" />
            <div class="field-err-msg" data-err-for="name"></div>
          </div>

          <div class="form-field">
            <label class="form-label" for="field-modeId">
              <span id="lbl-field-mode">运行模式</span>
            </label>
            <select class="select" id="field-modeId" data-field="modeId"></select>
            <div class="field-err-msg" data-err-for="modeId"></div>
          </div>

          <div class="form-field">
            <label class="form-label" for="field-buildProfileId">
              <span id="lbl-field-build">关联构筑方案</span>
            </label>
            <select class="select" id="field-buildProfileId" data-field="buildProfileId"></select>
            <div class="field-err-msg" data-err-for="buildProfileId"></div>
          </div>

          <div class="form-field full">
            <div class="mode-info-box" id="mode-info-box"></div>
          </div>

          <div class="form-field full" id="campaign-section" style="display:none">
            <label class="form-label" for="field-campaignProfileId">
              <span id="lbl-field-campaign">剧情路线方案</span>
            </label>
            <select class="select" id="field-campaignProfileId" data-field="campaignProfileId" data-field-alt="modeSettings.campaignProfileId"></select>
            <div class="field-err-msg" data-err-for="campaignProfileId"></div>
            <div class="field-err-msg" data-err-for="modeSettings.campaignProfileId"></div>
            <div class="campaign-box" id="campaign-info-box"></div>
          </div>

          <div class="form-field full">
            <label class="form-label" for="field-notes">
              <span id="lbl-field-notes">备注</span>
            </label>
            <textarea class="textarea" id="field-notes" data-field="notes"></textarea>
            <div class="field-err-msg" data-err-for="notes"></div>
          </div>
        </div>
      </div>

      <!-- Mode Settings -->
      <div class="card">
        <div class="card-title">
          <span id="lbl-mode-settings-title">模式参数配置</span>
          <button type="button" class="btn btn-xs" id="btn-reset-mode-defaults">恢复默认</button>
        </div>
        <div class="settings-grid" id="mode-settings-grid"></div>
      </div>

      <!-- Mechanics -->
      <div class="card">
        <div class="card-title">
          <span id="lbl-mechanics-title">可组合赛季玩法 (8 项)</span>
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span class="chip chip-mode" id="mech-enabled-count">0 / 8</span>
            <button type="button" class="btn btn-xs" id="btn-sort-mechs"></button>
            <button type="button" class="btn btn-xs" id="btn-disable-all-mechs"></button>
          </div>
        </div>
        <div class="mech-list" id="mechanics-list" data-testid="mechanics-list"></div>
      </div>
    </div>

    <div class="save-bar">
      <div style="font-size:12px;color:var(--text-dim)" id="save-bar-status"></div>
      <div style="display:flex;gap:8px">
        <button type="button" class="btn" id="btn-revert-profile" data-testid="btn-revert">重置修改</button>
        <button type="button" class="btn btn-success" id="btn-save-profile" data-testid="btn-save">保存方案</button>
      </div>
    </div>
  </section>

  <!-- RIGHT COLUMN: Offline Simulation & Compare -->
  <section class="column col-right" aria-label="Offline Simulation">
    <div class="col-head">
      <div class="col-title">
        <span id="lbl-sim-title">离线模拟运行与回放对比</span>
      </div>
      <span class="chip chip-active" id="sim-session-badge">IDLE</span>
    </div>

    <div class="col-body">
      <!-- Runner Controls -->
      <div class="card sim-controls">
        <div class="sim-row">
          <div class="form-field" style="flex:1;min-width:190px">
            <label class="form-label" for="sim-scenario">
              <span id="lbl-sim-scenario">离线模拟场景</span>
            </label>
            <select class="select" id="sim-scenario" data-testid="sim-scenario"></select>
          </div>
          <div class="form-field" style="width:105px">
            <label class="form-label" for="sim-seed">
              <span id="lbl-sim-seed">随机种子</span>
            </label>
            <input type="number" class="input mono" id="sim-seed" data-testid="sim-seed" value="42" />
          </div>
        </div>
        <div class="sim-scenario-desc" id="sim-scenario-desc"></div>
        <div class="dirty-sim-warn" id="dirty-sim-warn"></div>
        <div style="display:flex;gap:8px;flex-wrap:wrap">
          <button type="button" class="btn btn-primary" id="btn-run-sim" data-testid="btn-run-sim" style="flex:1">▶ 运行离线模拟</button>
          <button type="button" class="btn btn-danger" id="btn-stop-sim" data-testid="btn-stop-sim">⏹ 停止</button>
        </div>
      </div>

      <!-- Run Summary -->
      <div class="card" id="sim-summary-card">
        <div class="card-title">
          <span id="lbl-run-summary-title">运行摘要</span>
          <span class="backend-zero-pill" id="backend-access-pill" data-testid="real-backend-pill">真实后端访问次数: 0</span>
        </div>
        <div id="sim-summary-body"></div>
      </div>

      <!-- Per-Mechanic Status -->
      <div class="card">
        <div class="card-title">
          <span id="lbl-mech-outcomes-title">各玩法执行状态</span>
        </div>
        <div id="sim-outcomes-body"></div>
      </div>

      <!-- Decision Timeline -->
      <div class="card">
        <div class="card-title">
          <span id="lbl-timeline-title">决策时间线与跳过原因</span>
          <span class="chip chip-mech" id="timeline-count">0</span>
        </div>
        <div id="sim-timeline-body"></div>
      </div>

      <!-- Compare Two Runs -->
      <div class="card">
        <div class="card-title">
          <span id="lbl-compare-title">两次运行结果对比</span>
          <button type="button" class="btn btn-xs btn-amber" id="btn-compare-last2" data-testid="btn-compare-last2">⚖ 对比最近两次运行</button>
        </div>
        <div class="compare-grid">
          <div class="form-field">
            <label class="form-label" for="compare-a"><span id="lbl-run-a">运行 A</span></label>
            <select class="select" id="compare-a" data-testid="compare-a"></select>
          </div>
          <div class="form-field">
            <label class="form-label" for="compare-b"><span id="lbl-run-b">运行 B</span></label>
            <select class="select" id="compare-b" data-testid="compare-b"></select>
          </div>
        </div>
        <div style="margin-top:8px;display:flex;justify-content:flex-end">
          <button type="button" class="btn btn-primary btn-xs" id="btn-compare-selected" data-testid="btn-compare-selected">对比所选运行</button>
        </div>
        <div id="compare-result-body"></div>
      </div>
    </div>
  </section>
</main>

<!-- MODAL: Unsaved Changes Guard -->
<div class="modal-backdrop" id="modal-unsaved" data-testid="modal-unsaved" role="dialog" aria-modal="true">
  <div class="modal-box">
    <div class="modal-head"><h3 id="mu-title"></h3></div>
    <div class="modal-body">
      <p id="mu-desc" style="font-size:13px;color:var(--text)"></p>
    </div>
    <div class="modal-foot">
      <button type="button" class="btn" id="mu-cancel" data-testid="mu-cancel"></button>
      <button type="button" class="btn btn-amber" id="mu-discard" data-testid="mu-discard"></button>
      <button type="button" class="btn btn-success" id="mu-save" data-testid="mu-save"></button>
    </div>
  </div>
</div>

<!-- MODAL: Duplicate -->
<div class="modal-backdrop" id="modal-duplicate" data-testid="modal-duplicate" role="dialog" aria-modal="true">
  <div class="modal-box">
    <div class="modal-head"><h3 id="md-title"></h3></div>
    <div class="modal-body">
      <div id="md-source" style="font-size:12px;color:var(--text-dim)"></div>
      <div class="form-field">
        <label class="form-label" for="md-name-input" id="md-name-lbl"></label>
        <input type="text" class="input" id="md-name-input" data-testid="md-name-input" />
        <div class="field-err-msg" id="md-err"></div>
      </div>
    </div>
    <div class="modal-foot">
      <button type="button" class="btn" id="md-cancel"></button>
      <button type="button" class="btn btn-primary" id="md-confirm" data-testid="md-confirm"></button>
    </div>
  </div>
</div>

<!-- MODAL: Rename -->
<div class="modal-backdrop" id="modal-rename" data-testid="modal-rename" role="dialog" aria-modal="true">
  <div class="modal-box">
    <div class="modal-head"><h3 id="mr-title"></h3></div>
    <div class="modal-body">
      <div id="mr-target" style="font-size:12px;color:var(--text-dim)"></div>
      <div class="form-field">
        <label class="form-label" for="mr-name-input" id="mr-name-lbl"></label>
        <input type="text" class="input" id="mr-name-input" data-testid="mr-name-input" />
        <div class="field-err-msg" id="mr-err"></div>
      </div>
    </div>
    <div class="modal-foot">
      <button type="button" class="btn" id="mr-cancel"></button>
      <button type="button" class="btn btn-primary" id="mr-confirm" data-testid="mr-confirm"></button>
    </div>
  </div>
</div>

<!-- MODAL: Delete Confirmation -->
<div class="modal-backdrop" id="modal-delete" data-testid="modal-delete" role="dialog" aria-modal="true">
  <div class="modal-box">
    <div class="modal-head"><h3 id="mx-title"></h3></div>
    <div class="modal-body">
      <p id="mx-desc" style="font-size:13px"></p>
      <div class="card" id="mx-details" style="background:#171925"></div>
    </div>
    <div class="modal-foot">
      <button type="button" class="btn" id="mx-cancel"></button>
      <button type="button" class="btn btn-danger" id="mx-confirm" data-testid="mx-confirm"></button>
    </div>
  </div>
</div>

<!-- MODAL: Import JSON -->
<div class="modal-backdrop" id="modal-import" data-testid="modal-import" role="dialog" aria-modal="true">
  <div class="modal-box" style="max-width:560px">
    <div class="modal-head"><h3 id="mi-title"></h3></div>
    <div class="modal-body">
      <div class="form-field">
        <label class="form-label" for="mi-file" id="mi-file-lbl"></label>
        <input type="file" id="mi-file" accept=".json,application/json" style="font-size:12px" />
      </div>
      <div class="form-field">
        <label class="form-label" for="mi-json" id="mi-json-lbl"></label>
        <textarea class="textarea mono" id="mi-json" data-testid="mi-json" style="min-height:170px;font-size:11.5px"></textarea>
      </div>
      <div class="validation-banner" id="mi-err-banner">
        <h4 id="mi-err-title"></h4>
        <ul class="validation-list" id="mi-err-list"></ul>
      </div>
    </div>
    <div class="modal-foot">
      <button type="button" class="btn" id="mi-cancel"></button>
      <button type="button" class="btn btn-primary" id="mi-confirm" data-testid="mi-confirm"></button>
    </div>
  </div>
</div>

<div class="toast-stack" id="toast-stack" aria-live="polite"></div>

<script>
(function () {
  'use strict';

  const I18N = {
    zh: {
      pageTitle: 'POE2Radar · 模式、玩法与方案管理',
      hdrTitle: 'POE2Radar · 模式、玩法与方案管理',
      offlineBadge: '🔒 离线模拟 · 不连接游戏',
      navDashboard: '← 仪表盘',
      navTree: '🌳 天赋树',
      corruptTitle: '检测到损坏或不支持版本的方案文件（原文件已安全保留）',
      corruptDesc: '以下文件解析失败，系统未覆盖或删除原文件，方便您手动修复或移出：',
      profilesTitle: '方案列表',
      btnNew: '新建',
      btnDup: '复制',
      btnRename: '重命名',
      btnDelete: '删除',
      btnImport: '导入 JSON',
      btnExport: '导出 JSON',
      searchPlaceholder: '筛选方案名称或 ID...',
      noProfiles: '暂无符合条件的运行方案',
      badgePreset: '预设',
      badgeActive: '当前',
      badgeNewDraft: '新建草稿',
      editorTitle: '方案配置表单',
      dirtyPill: '● 未保存更改',
      validationTitle: '校验未通过，请修正以下问题（已保留您填写的所有内容）：',
      basicTitle: '基础配置',
      fieldId: '方案 ID',
      fieldName: '方案名称',
      fieldMode: '运行模式',
      fieldBuild: '关联构筑方案',
      fieldCampaign: '剧情路线方案',
      fieldNotes: '备注',
      completionRule: '完成规则：',
      coveredZones: '已覆盖区域：',
      modeSettingsTitle: '模式参数配置',
      resetModeDefaults: '恢复默认',
      noModeSettings: '当前模式无额外参数',
      mechanicsTitle: '可组合赛季玩法',
      sortByPriority: '按启用/优先级排序',
      sortByRegistry: '按默认顺序',
      disableAll: '全部禁用',
      incompatibleBadge: '⚠ 与当前模式不兼容',
      compatibleNote: '兼容当前模式',
      simulatedRuleBadge: '🧪 本地模拟规则',
      priorityLabel: '优先级',
      settingsExpand: '参数',
      settingsCollapse: '收起',
      saveBarDirty: '存在未保存的修改，请点击保存以持久化到本地。',
      saveBarClean: '当前表单与已保存方案一致。',
      saveBarNew: '正在新建运行方案，请填写后点击保存。',
      btnRevert: '重置修改',
      btnSave: '保存方案',
      simTitle: '离线模拟运行与回放对比',
      simScenario: '离线模拟场景',
      simSeed: '随机种子',
      btnRunSim: '▶ 运行离线模拟',
      btnStopSim: '⏹ 停止',
      dirtySimWarn: '⚠ 表单有未保存更改：离线模拟将使用磁盘已保存方案运行，如需测试最新修改请先点击「保存方案」。',
      newDraftSimWarn: '⚠ 当前为未保存的新建草稿，请先点击「保存方案」后再运行离线模拟。',
      runSummaryTitle: '运行摘要',
      realBackendCalls: '真实后端访问次数',
      noRunYet: '尚未执行离线模拟。请选择场景和种子后点击「运行离线模拟」。',
      endReason: '结束原因',
      modeProgress: '模式完成度',
      metricTicks: '虚拟 Tick',
      metricDuration: '模拟耗时',
      metricTransitions: '切图次数',
      metricDuplicates: '去重事件',
      metricDigest: '归一化摘要',
      metricSeed: '运行种子',
      completedObjectives: '已完成目标',
      unmetObjectives: '未达成目标',
      preservedGoals: '保留剧情目标',
      mechOutcomesTitle: '各玩法执行状态',
      noOutcomes: '运行模拟后在此展示全部 8 项玩法状态。',
      timelineTitle: '决策时间线与跳过原因',
      noTimeline: '运行模拟后在此展示逐 Tick 决策记录及被跳过玩法的原因。',
      thTick: 'Tick / 时间',
      thZone: '区域',
      thSelected: '选中项',
      thAction: '动作与结果',
      thSkipped: '跳过其他玩法及原因',
      compareTitle: '两次运行结果对比',
      btnCompareLast2: '⚖ 对比最近两次运行',
      btnCompareSelected: '对比所选运行',
      runALabel: '运行 A（基准）',
      runBLabel: '运行 B（对照）',
      compareHint: '至少完成 2 次离线模拟后，可一键对比玩法执行顺序与首个分歧 Tick。',
      orderA: '运行 A 玩法顺序',
      orderB: '运行 B 玩法顺序',
      firstDivergent: '首个分歧 Tick',
      noDivergence: '完全一致（无分歧）',
      diffHeading: '差异明细',
      // Modals
      muTitle: '存在未保存的更改',
      muDesc: '当前方案有未保存的编辑内容。切换前您希望如何处理？',
      muCancel: '取消',
      muDiscard: '放弃修改并切换',
      muSave: '保存并切换',
      mdTitle: '复制运行方案',
      mdSource: '源方案：',
      mdNameLbl: '新方案名称（可选，留空自动添加副本后缀）',
      mdCancel: '取消',
      mdConfirm: '确认复制',
      mrTitle: '重命名运行方案',
      mrTarget: '目标方案：',
      mrNameLbl: '新方案名称',
      mrCancel: '取消',
      mrConfirm: '确认重命名',
      mxTitle: '确认删除运行方案',
      mxDesc: '删除后该方案文件将从本地移除，此操作不可撤销。请确认以下方案信息：',
      mxPresetWarn: '注意：这是一个内置预设方案，删除后不会在下次启动时自动重新生成。',
      mxCancel: '取消',
      mxConfirm: '确认删除',
      miTitle: '导入运行方案 JSON',
      miFileLbl: '从本地选择 .json 文件（可选）',
      miJsonLbl: '或直接粘贴方案 JSON 内容',
      miErrTitle: '导入校验失败：',
      miCancel: '取消',
      miConfirm: '确认导入',
      // Toasts & Errors
      toastSaved: '方案已保存：',
      toastReverted: '已重置未保存的修改',
      toastDuplicated: '已复制生成新方案：',
      toastRenamed: '方案已重命名：',
      toastDeleted: '方案已删除：',
      toastExported: '已导出 JSON：',
      toastImported: '已成功导入方案：',
      toastImportedCopy: 'ID 冲突，已自动另存为副本：',
      toastRunDone: '离线模拟完成：',
      toastStopped: '已发送停止指令',
      toastNeed2Runs: '至少需要 2 次模拟运行记录才能进行对比',
      toastLoadFailed: '加载数据失败：',
      errInvalidNumber: '请输入有效数字',
      errInvalidInt: '请输入有效整数',
      statusLabels: {
        Completed: '已完成',
        Failed: '失败',
        BlockedUnknownZone: '未知区域拦截',
        Timeout: '超时',
        Cancelled: '已取消',
        Running: '运行中',
        Pending: '等待中',
        NotEncountered: '未发现',
        Disabled: '已禁用',
        Incompatible: '不兼容',
        Discovered: '已发现',
        InProgress: '进行中',
        Skipped: '已跳过',
        Expired: '已超时'
      },
      kindLabels: {
        Mode: '模式',
        Mechanic: '玩法',
        ZoneTransition: '切图',
        System: '系统'
      },
      sessionStateRunning: '模拟运行中',
      sessionStateIdle: '离线就绪',
      recommendedMode: '推荐模式',
      initialZone: '初始区域',
      defaultSeedLbl: '默认种子'
    },
    en: {
      pageTitle: 'POE2Radar · Modes, Mechanics & Run Profiles',
      hdrTitle: 'POE2Radar · Modes, Mechanics & Run Profiles',
      offlineBadge: '🔒 Offline Simulation · No Game Connection',
      navDashboard: '← Dashboard',
      navTree: '🌳 Passive Tree',
      corruptTitle: 'Corrupted or Unsupported Profile Files Detected (Preserved Untouched)',
      corruptDesc: 'The following files could not be parsed. Originals were preserved untouched for manual recovery:',
      profilesTitle: 'Run Profiles',
      btnNew: 'New',
      btnDup: 'Duplicate',
      btnRename: 'Rename',
      btnDelete: 'Delete',
      btnImport: 'Import JSON',
      btnExport: 'Export JSON',
      searchPlaceholder: 'Filter profile name or ID...',
      noProfiles: 'No matching run profiles',
      badgePreset: 'Preset',
      badgeActive: 'Active',
      badgeNewDraft: 'New Draft',
      editorTitle: 'Profile Editor',
      dirtyPill: '● Unsaved Changes',
      validationTitle: 'Validation failed. Please fix the issues below (all edits preserved):',
      basicTitle: 'Basic Settings',
      fieldId: 'Profile ID',
      fieldName: 'Display Name',
      fieldMode: 'Mode',
      fieldBuild: 'Build Profile',
      fieldCampaign: 'Campaign Route Profile',
      fieldNotes: 'Notes',
      completionRule: 'Completion Rule: ',
      coveredZones: 'Covered Zones: ',
      modeSettingsTitle: 'Mode Settings',
      resetModeDefaults: 'Reset Defaults',
      noModeSettings: 'No extra settings for this mode',
      mechanicsTitle: 'Composable Mechanics',
      sortByPriority: 'Sort: Enabled & Priority',
      sortByRegistry: 'Sort: Registry Order',
      disableAll: 'Disable All',
      incompatibleBadge: '⚠ Incompatible with mode',
      compatibleNote: 'Compatible',
      simulatedRuleBadge: '🧪 Simulated Rule',
      priorityLabel: 'Priority',
      settingsExpand: 'Settings',
      settingsCollapse: 'Hide',
      saveBarDirty: 'You have unsaved edits. Save to persist locally.',
      saveBarClean: 'Form matches saved profile.',
      saveBarNew: 'Creating a new profile. Fill in details and click Save.',
      btnRevert: 'Revert',
      btnSave: 'Save Profile',
      simTitle: 'Offline Simulation & Replay Compare',
      simScenario: 'Offline Scenario',
      simSeed: 'Seed',
      btnRunSim: '▶ Run Simulation',
      btnStopSim: '⏹ Stop',
      dirtySimWarn: '⚠ Unsaved edits exist: simulation runs the last saved profile. Click "Save Profile" first to test your latest changes.',
      newDraftSimWarn: '⚠ This is an unsaved new draft. Click "Save Profile" before running an offline simulation.',
      runSummaryTitle: 'Run Summary',
      realBackendCalls: 'Real Backend Calls',
      noRunYet: 'No offline simulation run yet. Pick a scenario and seed, then click "Run Simulation".',
      endReason: 'End Reason',
      modeProgress: 'Mode Progress',
      metricTicks: 'Ticks',
      metricDuration: 'Sim Duration',
      metricTransitions: 'Zone Changes',
      metricDuplicates: 'Dup Ignored',
      metricDigest: 'Digest',
      metricSeed: 'Seed',
      completedObjectives: 'Completed Objectives',
      unmetObjectives: 'Unmet Objectives',
      preservedGoals: 'Preserved Campaign Goals',
      mechOutcomesTitle: 'Per-Mechanic Status',
      noOutcomes: 'Run a simulation to inspect all 8 mechanic outcomes.',
      timelineTitle: 'Decision Timeline & Skip Reasons',
      noTimeline: 'Run a simulation to inspect tick-by-tick decisions and skipped candidate reasons.',
      thTick: 'Tick / Time',
      thZone: 'Zone',
      thSelected: 'Selected',
      thAction: 'Action & Outcome',
      thSkipped: 'Skipped Candidates & Reasons',
      compareTitle: 'Compare Two Runs',
      btnCompareLast2: '⚖ Compare Last 2 Runs',
      btnCompareSelected: 'Compare Selected',
      runALabel: 'Run A (Baseline)',
      runBLabel: 'Run B (Variant)',
      compareHint: 'Run at least 2 simulations to compare mechanic execution order and first divergent tick.',
      orderA: 'Run A Mechanic Order',
      orderB: 'Run B Mechanic Order',
      firstDivergent: 'First Divergent Tick',
      noDivergence: 'Identical (No Divergence)',
      diffHeading: 'Differences',
      muTitle: 'Unsaved Changes',
      muDesc: 'You have unsaved changes in the current profile. How would you like to proceed?',
      muCancel: 'Cancel',
      muDiscard: 'Discard & Switch',
      muSave: 'Save & Switch',
      mdTitle: 'Duplicate Run Profile',
      mdSource: 'Source Profile: ',
      mdNameLbl: 'New Profile Name (optional; defaults to "(Copy)")',
      mdCancel: 'Cancel',
      mdConfirm: 'Duplicate',
      mrTitle: 'Rename Run Profile',
      mrTarget: 'Target Profile: ',
      mrNameLbl: 'New Display Name',
      mrCancel: 'Cancel',
      mrConfirm: 'Rename',
      mxTitle: 'Confirm Delete Run Profile',
      mxDesc: 'This permanently removes the local profile file and cannot be undone. Confirm target:',
      mxPresetWarn: 'Note: This is a built-in preset. Once deleted, it will not be re-seeded automatically.',
      mxCancel: 'Cancel',
      mxConfirm: 'Delete',
      miTitle: 'Import Run Profile JSON',
      miFileLbl: 'Choose local .json file (optional)',
      miJsonLbl: 'Or paste profile JSON below',
      miErrTitle: 'Import validation failed:',
      miCancel: 'Cancel',
      miConfirm: 'Import',
      toastSaved: 'Profile saved: ',
      toastReverted: 'Unsaved edits reverted',
      toastDuplicated: 'Duplicated profile: ',
      toastRenamed: 'Profile renamed: ',
      toastDeleted: 'Profile deleted: ',
      toastExported: 'Exported JSON: ',
      toastImported: 'Imported profile: ',
      toastImportedCopy: 'ID collision — saved as copy: ',
      toastRunDone: 'Offline simulation finished: ',
      toastStopped: 'Stop request sent',
      toastNeed2Runs: 'At least 2 simulation runs are required to compare',
      toastLoadFailed: 'Failed to load data: ',
      errInvalidNumber: 'Must be a valid number',
      errInvalidInt: 'Must be a valid integer',
      statusLabels: {
        Completed: 'Completed',
        Failed: 'Failed',
        BlockedUnknownZone: 'Blocked (Unknown Zone)',
        Timeout: 'Timeout',
        Cancelled: 'Cancelled',
        Running: 'Running',
        Pending: 'Pending',
        NotEncountered: 'Not Encountered',
        Disabled: 'Disabled',
        Incompatible: 'Incompatible',
        Discovered: 'Discovered',
        InProgress: 'In Progress',
        Skipped: 'Skipped',
        Expired: 'Expired'
      },
      kindLabels: {
        Mode: 'Mode',
        Mechanic: 'Mechanic',
        ZoneTransition: 'Zone',
        System: 'System'
      },
      sessionStateRunning: 'Running',
      sessionStateIdle: 'Offline Ready',
      recommendedMode: 'Recommended',
      initialZone: 'Initial Zone',
      defaultSeedLbl: 'Default Seed'
    }
  };

  const state = {
    lang: (localStorage.getItem('poe2radar_modes_lang') === 'en') ? 'en' : 'zh',
    catalog: { modes: [], mechanics: [], campaignProfiles: [], buildProfiles: [], scenarios: [], offlineOnly: true },
    profiles: [],
    corruptedFiles: [],
    activeProfileId: null,
    selectedProfileId: null,
    isNewDraft: false,
    draft: null,
    savedSnapshot: '',
    validationErrors: [],
    sortMechsByPriority: false,
    expandedMechs: {},
    searchQuery: '',
    selectedScenarioId: '',
    seedValue: 42,
    userEditedSeed: false,
    session: null,
    currentResult: null,
    history: [],
    compareAIdx: '',
    compareBIdx: '',
    compareResult: null,
    pendingAction: null
  };

  const $ = (id) => document.getElementById(id);

  function t(key) {
    return (I18N[state.lang] && I18N[state.lang][key]) || I18N.zh[key] || key;
  }

  function bi(obj, enKey, zhKey) {
    if (!obj) return '';
    return state.lang === 'zh'
      ? (obj[zhKey] || obj[enKey] || '')
      : (obj[enKey] || obj[zhKey] || '');
  }

  function esc(str) {
    return String(str == null ? '' : str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function deepClone(v) {
    return JSON.parse(JSON.stringify(v));
  }

  function showToast(msg, kind) {
    const stack = $('toast-stack');
    const el = document.createElement('div');
    el.className = 'toast' + (kind ? (' ' + kind) : '');
    el.textContent = msg;
    stack.appendChild(el);
    setTimeout(() => {
      if (el.parentNode) el.parentNode.removeChild(el);
    }, 4200);
  }

  async function apiJson(url, opts) {
    const res = await fetch(url, opts);
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch (_) { data = { rawText: text }; }
    return { status: res.status, ok: res.ok, data, text };
  }

  function getModeDef(modeId) {
    return state.catalog.modes.find(m => m.id.toLowerCase() === String(modeId || '').toLowerCase()) || null;
  }

  function getMechDef(mechId) {
    return state.catalog.mechanics.find(m => m.id.toLowerCase() === String(mechId || '').toLowerCase()) || null;
  }

  function getCampaignDef(id) {
    return state.catalog.campaignProfiles.find(c => c.id.toLowerCase() === String(id || '').toLowerCase()) || null;
  }

  function getScenarioDef(id) {
    return state.catalog.scenarios.find(s => s.id.toLowerCase() === String(id || '').toLowerCase()) || null;
  }

  function defaultSettingsForSchemas(schemas) {
    const out = {};
    (schemas || []).forEach(s => {
      out[s.key] = deepClone(s.defaultValue);
    });
    return out;
  }

  function hydrateDraftFromProfile(profile) {
    const modeId = profile.modeId || (state.catalog.modes[0] ? state.catalog.modes[0].id : 'campaign');
    const modeDef = getModeDef(modeId);
    const modeSettings = defaultSettingsForSchemas(modeDef ? modeDef.settings : []);
    if (profile.modeSettings) {
      Object.keys(profile.modeSettings).forEach(k => {
        modeSettings[k] = deepClone(profile.modeSettings[k]);
      });
    }

    let campaignProfileId = profile.campaignProfileId || null;
    if (modeId.toLowerCase() === 'campaign') {
      if (!campaignProfileId && modeSettings.campaignProfileId) {
        campaignProfileId = String(modeSettings.campaignProfileId);
      }
      if (!campaignProfileId && state.catalog.campaignProfiles[0]) {
        campaignProfileId = state.catalog.campaignProfiles[0].id;
      }
      if (campaignProfileId) {
        modeSettings.campaignProfileId = campaignProfileId;
      }
    }

    const mechById = {};
    (profile.mechanics || []).forEach(m => {
      if (m && m.id) mechById[m.id.toLowerCase()] = m;
    });

    const mechanics = state.catalog.mechanics.map(def => {
      const existing = mechById[def.id.toLowerCase()];
      const settings = defaultSettingsForSchemas(def.settings);
      if (existing && existing.settings) {
        Object.keys(existing.settings).forEach(k => {
          settings[k] = deepClone(existing.settings[k]);
        });
      }
      return {
        id: def.id,
        enabled: existing ? Boolean(existing.enabled) : false,
        priority: existing ? existing.priority : def.defaultPriority,
        settings
      };
    });

    return {
      schemaVersion: profile.schemaVersion || 1,
      id: profile.id || '',
      name: profile.name || '',
      modeId,
      buildProfileId: profile.buildProfileId || (state.catalog.buildProfiles[0] ? state.catalog.buildProfiles[0].id : 'deadeye_leveling'),
      campaignProfileId,
      modeSettings,
      mechanics,
      isPreset: Boolean(profile.isPreset),
      notes: profile.notes || '',
      updatedAtUtc: profile.updatedAtUtc || new Date().toISOString()
    };
  }

  function createBlankDraft() {
    const defaultMode = 'endgame';
    const modeDef = getModeDef(defaultMode) || state.catalog.modes[0];
    const modeId = modeDef ? modeDef.id : 'endgame';
    const suffix = Math.floor(100 + Math.random() * 900);
    return hydrateDraftFromProfile({
      schemaVersion: 1,
      id: 'custom_profile_' + suffix,
      name: state.lang === 'zh' ? ('自定义方案 ' + suffix) : ('Custom Profile ' + suffix),
      modeId,
      buildProfileId: state.catalog.buildProfiles[0] ? state.catalog.buildProfiles[0].id : 'deadeye_leveling',
      campaignProfileId: modeId === 'campaign' && state.catalog.campaignProfiles[0] ? state.catalog.campaignProfiles[0].id : null,
      modeSettings: defaultSettingsForSchemas(modeDef ? modeDef.settings : []),
      mechanics: [],
      isPreset: false,
      notes: ''
    });
  }

  function canonicalSnapshot(draft) {
    if (!draft) return '';
    return JSON.stringify({
      schemaVersion: draft.schemaVersion,
      id: draft.id,
      name: draft.name,
      modeId: draft.modeId,
      buildProfileId: draft.buildProfileId,
      campaignProfileId: draft.modeId === 'campaign' ? (draft.campaignProfileId || null) : null,
      modeSettings: draft.modeSettings,
      mechanics: (draft.mechanics || []).map(m => ({
        id: m.id,
        enabled: Boolean(m.enabled),
        priority: m.priority,
        settings: m.settings
      })),
      notes: draft.notes
    });
  }

  function isDirty() {
    if (!state.draft) return false;
    if (state.isNewDraft) return true;
    return canonicalSnapshot(state.draft) !== state.savedSnapshot;
  }

  function updateDirtyUI() {
    const dirty = isDirty();
    $('dirty-pill').classList.toggle('show', dirty);
    $('btn-revert-profile').disabled = !dirty && !state.isNewDraft;
    if (state.isNewDraft) {
      $('save-bar-status').textContent = t('saveBarNew');
    } else if (dirty) {
      $('save-bar-status').textContent = t('saveBarDirty');
    } else {
      $('save-bar-status').textContent = t('saveBarClean');
    }

    const simWarn = $('dirty-sim-warn');
    if (state.isNewDraft) {
      simWarn.textContent = t('newDraftSimWarn');
      simWarn.classList.add('show');
    } else if (dirty) {
      simWarn.textContent = t('dirtySimWarn');
      simWarn.classList.add('show');
    } else {
      simWarn.classList.remove('show');
    }
    $('btn-run-sim').disabled = state.isNewDraft || !state.selectedProfileId || Boolean(state.session && state.session.running);
  }

  function loadProfileIntoEditor(profile, isNew) {
    state.isNewDraft = Boolean(isNew);
    state.selectedProfileId = isNew ? null : profile.id;
    state.draft = hydrateDraftFromProfile(profile);
    state.savedSnapshot = isNew ? '' : canonicalSnapshot(state.draft);
    state.validationErrors = [];
    state.expandedMechs = {};
    state.draft.mechanics.forEach(m => {
      if (m.enabled) state.expandedMechs[m.id] = true;
    });
    autoSelectScenarioForMode(state.draft.modeId);
    renderProfileList();
    renderEditor();
    updateDirtyUI();
    renderToolbarStates();
  }

  function autoSelectScenarioForMode(modeId) {
    if (!state.catalog.scenarios.length) return;
    const current = getScenarioDef(state.selectedScenarioId);
    if (current && current.recommendedModeId.toLowerCase() === String(modeId || '').toLowerCase()) {
      return;
    }
    const match = state.catalog.scenarios.find(s => s.recommendedModeId.toLowerCase() === String(modeId || '').toLowerCase())
      || state.catalog.scenarios[0];
    if (match) {
      state.selectedScenarioId = match.id;
      if (!state.userEditedSeed) {
        state.seedValue = match.defaultSeed;
      }
      renderScenarioControls();
    }
  }

  function guardUnsaved(nextAction) {
    if (!isDirty()) {
      nextAction();
      return;
    }
    state.pendingAction = nextAction;
    openModal('modal-unsaved');
  }

  function openModal(id) {
    $(id).classList.add('open');
  }

  function closeModal(id) {
    $(id).classList.remove('open');
  }

  function renderStaticTexts() {
    document.documentElement.lang = state.lang === 'zh' ? 'zh-CN' : 'en';
    document.title = t('pageTitle');
    $('hdr-title').textContent = t('hdrTitle');
    $('hdr-offline-badge').textContent = t('offlineBadge');
    $('nav-dashboard').textContent = t('navDashboard');
    $('nav-tree').textContent = t('navTree');
    $('lbl-profiles-title').textContent = t('profilesTitle');
    $('btn-new-profile').textContent = t('btnNew');
    $('btn-dup-profile').textContent = t('btnDup');
    $('btn-rename-profile').textContent = t('btnRename');
    $('btn-del-profile').textContent = t('btnDelete');
    $('btn-import-profile').textContent = t('btnImport');
    $('btn-export-profile').textContent = t('btnExport');
    $('profile-search').placeholder = t('searchPlaceholder');

    $('lbl-editor-title').textContent = t('editorTitle');
    $('dirty-pill').textContent = t('dirtyPill');
    $('lbl-basic-title').textContent = t('basicTitle');
    $('lbl-field-id').textContent = t('fieldId');
    $('lbl-field-name').textContent = t('fieldName');
    $('lbl-field-mode').textContent = t('fieldMode');
    $('lbl-field-build').textContent = t('fieldBuild');
    $('lbl-field-campaign').textContent = t('fieldCampaign');
    $('lbl-field-notes').textContent = t('fieldNotes');
    $('lbl-mode-settings-title').textContent = t('modeSettingsTitle');
    $('btn-reset-mode-defaults').textContent = t('resetModeDefaults');
    $('lbl-mechanics-title').textContent = t('mechanicsTitle');
    $('btn-sort-mechs').textContent = state.sortMechsByPriority ? t('sortByRegistry') : t('sortByPriority');
    $('btn-disable-all-mechs').textContent = t('disableAll');
    $('btn-revert-profile').textContent = t('btnRevert');
    $('btn-save-profile').textContent = t('btnSave');

    $('lbl-sim-title').textContent = t('simTitle');
    $('lbl-sim-scenario').textContent = t('simScenario');
    $('lbl-sim-seed').textContent = t('simSeed');
    $('btn-run-sim').textContent = t('btnRunSim');
    $('btn-stop-sim').textContent = t('btnStopSim');
    $('lbl-run-summary-title').textContent = t('runSummaryTitle');
    $('lbl-mech-outcomes-title').textContent = t('mechOutcomesTitle');
    $('lbl-timeline-title').textContent = t('timelineTitle');
    $('lbl-compare-title').textContent = t('compareTitle');
    $('btn-compare-last2').textContent = t('btnCompareLast2');
    $('btn-compare-selected').textContent = t('btnCompareSelected');
    $('lbl-run-a').textContent = t('runALabel');
    $('lbl-run-b').textContent = t('runBLabel');

    // Modal labels
    $('mu-title').textContent = t('muTitle');
    $('mu-desc').textContent = t('muDesc');
    $('mu-cancel').textContent = t('muCancel');
    $('mu-discard').textContent = t('muDiscard');
    $('mu-save').textContent = t('muSave');

    $('md-title').textContent = t('mdTitle');
    $('md-name-lbl').textContent = t('mdNameLbl');
    $('md-cancel').textContent = t('mdCancel');
    $('md-confirm').textContent = t('mdConfirm');

    $('mr-title').textContent = t('mrTitle');
    $('mr-name-lbl').textContent = t('mrNameLbl');
    $('mr-cancel').textContent = t('mrCancel');
    $('mr-confirm').textContent = t('mrConfirm');

    $('mx-title').textContent = t('mxTitle');
    $('mx-desc').textContent = t('mxDesc');
    $('mx-cancel').textContent = t('mxCancel');
    $('mx-confirm').textContent = t('mxConfirm');

    $('mi-title').textContent = t('miTitle');
    $('mi-file-lbl').textContent = t('miFileLbl');
    $('mi-json-lbl').textContent = t('miJsonLbl');
    $('mi-err-title').textContent = t('miErrTitle');
    $('mi-cancel').textContent = t('miCancel');
    $('mi-confirm').textContent = t('miConfirm');
  }

  function renderCorruptedBanner() {
    const banner = $('corrupt-banner');
    const files = state.corruptedFiles || [];
    if (!files.length) {
      banner.classList.remove('show');
      return;
    }
    $('corrupt-title').textContent = t('corruptTitle');
    $('corrupt-desc').textContent = t('corruptDesc');
    $('corrupt-list').innerHTML = files.map(f => {
      const msg = bi(f, 'errorEn', 'errorZh');
      return '<li><code>' + esc(f.fileName) + '</code> — ' + esc(msg) + '</li>';
    }).join('');
    banner.classList.add('show');
  }

  function renderToolbarStates() {
    const hasSaved = Boolean(state.selectedProfileId && !state.isNewDraft);
    $('btn-dup-profile').disabled = !hasSaved;
    $('btn-rename-profile').disabled = !hasSaved;
    $('btn-del-profile').disabled = !hasSaved;
    $('btn-export-profile').disabled = !hasSaved;
  }

  function renderProfileList() {
    const q = state.searchQuery.trim().toLowerCase();
    const list = state.profiles.filter(p => {
      if (!q) return true;
      return (p.name || '').toLowerCase().includes(q)
        || (p.id || '').toLowerCase().includes(q)
        || (p.modeId || '').toLowerCase().includes(q);
    });
    $('profiles-count').textContent = String(state.profiles.length);

    if (!list.length) {
      $('profile-list').innerHTML = '<div class="empty-state">' + esc(t('noProfiles')) + '</div>';
      return;
    }

    $('profile-list').innerHTML = list.map(p => {
      const isSelected = !state.isNewDraft && p.id === state.selectedProfileId;
      const isActive = p.id === state.activeProfileId;
      const modeDef = getModeDef(p.modeId);
      const modeLabel = modeDef ? bi(modeDef, 'nameEn', 'nameZh') : p.modeId;
      const enabledMechs = (p.mechanics || [])
        .filter(m => m && m.enabled)
        .sort((a, b) => (b.priority - a.priority) || a.id.localeCompare(b.id));

      const mechChips = enabledMechs.map(m => {
        const def = getMechDef(m.id);
        const label = def ? bi(def, 'nameEn', 'nameZh') : m.id;
        return '<span class="chip chip-mech">' + esc(label) + ' ' + esc(m.priority) + '</span>';
      }).join('');

      return '<div class="profile-card' + (isSelected ? ' selected' : '') + '" data-profile-id="' + esc(p.id) + '" data-testid="profile-item-' + esc(p.id) + '">'
        + '<div class="profile-card-top">'
        + '  <div style="min-width:0">'
        + '    <div class="profile-name">' + esc(p.name) + '</div>'
        + '    <div class="profile-id">' + esc(p.id) + '</div>'
        + '  </div>'
        + '</div>'
        + '<div class="chip-row">'
        + '  <span class="chip chip-mode">' + esc(modeLabel) + '</span>'
        + (p.isPreset ? '  <span class="chip chip-preset">' + esc(t('badgePreset')) + '</span>' : '')
        + (isActive ? '  <span class="chip chip-active">' + esc(t('badgeActive')) + '</span>' : '')
        + mechChips
        + '</div>'
        + '</div>';
    }).join('');
  }

  function renderEditor() {
    if (!state.draft) return;
    const d = state.draft;

    const statusBadge = $('editor-status-badge');
    if (state.isNewDraft) {
      statusBadge.style.display = 'inline-flex';
      statusBadge.textContent = t('badgeNewDraft');
    } else if (d.isPreset) {
      statusBadge.style.display = 'inline-flex';
      statusBadge.textContent = t('badgePreset');
    } else {
      statusBadge.style.display = 'none';
    }

    // Basic fields
    const idInput = $('field-id');
    idInput.value = d.id;
    idInput.readOnly = !state.isNewDraft;
    $('field-name').value = d.name;
    $('field-notes').value = d.notes;

    // Modes select
    $('field-modeId').innerHTML = state.catalog.modes.map(m => {
      const lbl = bi(m, 'nameEn', 'nameZh') + ' (' + m.id + ')';
      return '<option value="' + esc(m.id) + '"' + (m.id === d.modeId ? ' selected' : '') + '>' + esc(lbl) + '</option>';
    }).join('');

    // Build profiles select
    const builds = state.catalog.buildProfiles || [];
    let buildOpts = builds.map(b => {
      const name = state.lang === 'zh' ? (b.nameZh || b.name) : (b.name || b.nameZh);
      const asc = state.lang === 'zh' ? (b.ascendancyZh || b.ascendancy || b.classNameZh || b.className) : (b.ascendancy || b.className);
      const lbl = name + (asc ? (' · ' + asc) : '') + ' (' + b.id + ')';
      return '<option value="' + esc(b.id) + '"' + (b.id === d.buildProfileId ? ' selected' : '') + '>' + esc(lbl) + '</option>';
    }).join('');
    if (d.buildProfileId && !builds.some(b => b.id === d.buildProfileId)) {
      buildOpts += '<option value="' + esc(d.buildProfileId) + '" selected>' + esc(d.buildProfileId) + '</option>';
    }
    $('field-buildProfileId').innerHTML = buildOpts;

    renderModeInfoAndCampaign();
    renderModeSettings();
    renderMechanicsEditor();
    applyValidationErrorsToDOM();
    updateDirtyUI();
  }

  function renderModeInfoAndCampaign() {
    const d = state.draft;
    const modeDef = getModeDef(d.modeId);
    if (modeDef) {
      $('mode-info-box').innerHTML =
        '<div>' + esc(bi(modeDef, 'descriptionEn', 'descriptionZh')) + '</div>'
        + '<div><span class="rule-lbl">' + esc(t('completionRule')) + '</span>' + esc(bi(modeDef, 'completionRuleEn', 'completionRuleZh')) + '</div>';
    } else {
      $('mode-info-box').innerHTML = '';
    }

    const campSec = $('campaign-section');
    if (d.modeId === 'campaign') {
      campSec.style.display = 'flex';
      const profiles = state.catalog.campaignProfiles || [];
      if (!d.campaignProfileId && profiles[0]) {
        d.campaignProfileId = profiles[0].id;
        d.modeSettings.campaignProfileId = profiles[0].id;
      }
      $('field-campaignProfileId').innerHTML = profiles.map(c => {
        const lbl = bi(c, 'nameEn', 'nameZh') + ' (' + c.id + ')';
        return '<option value="' + esc(c.id) + '"' + (c.id === d.campaignProfileId ? ' selected' : '') + '>' + esc(lbl) + '</option>';
      }).join('');

      const activeCamp = getCampaignDef(d.campaignProfileId) || profiles[0];
      if (activeCamp) {
        const zonesHtml = (activeCamp.coveredZones || []).map(z => '<span class="chip chip-zone">' + esc(z) + '</span>').join('');
        $('campaign-info-box').innerHTML =
          '<div><span style="font-size:11.5px;color:var(--text-dim)">' + esc(t('coveredZones')) + '</span><div class="chip-row" style="margin-top:4px">' + zonesHtml + '</div></div>'
          + '<div class="campaign-note">' + esc(bi(activeCamp, 'noteEn', 'noteZh')) + '</div>';
      } else {
        $('campaign-info-box').innerHTML = '';
      }
    } else {
      campSec.style.display = 'none';
    }
  }

  function renderSettingControlHtml(fieldKey, schema, currentValue) {
    const label = bi(schema, 'labelEn', 'labelZh');
    const desc = bi(schema, 'descriptionEn', 'descriptionZh');
    const rangeHint = (schema.min != null || schema.max != null)
      ? ('[' + (schema.min != null ? schema.min : '-∞') + ' .. ' + (schema.max != null ? schema.max : '+∞') + ']')
      : '';
    const kind = String(schema.kind || 'String');
    let controlHtml = '';

    if (kind === 'Bool') {
      const checked = Boolean(currentValue);
      controlHtml = '<label class="toggle-row">'
        + '<input type="checkbox" data-setting-control="1" data-setting-kind="Bool" data-field="' + esc(fieldKey) + '"' + (checked ? ' checked' : '') + ' />'
        + '<span>' + esc(label) + '</span>'
        + '</label>';
    } else if (kind === 'Enum') {
      const opts = (schema.options || []).map(o => {
        const sel = String(currentValue) === String(o.value) ? ' selected' : '';
        return '<option value="' + esc(o.value) + '"' + sel + '>' + esc(bi(o, 'labelEn', 'labelZh')) + '</option>';
      }).join('');
      controlHtml = '<label class="form-label"><span>' + esc(label) + '</span></label>'
        + '<select class="select" data-setting-control="1" data-setting-kind="Enum" data-field="' + esc(fieldKey) + '">' + opts + '</select>';
    } else if (kind === 'Int' || kind === 'Double') {
      const step = kind === 'Double' ? 'any' : '1';
      const val = currentValue == null ? '' : String(currentValue);
      controlHtml = '<label class="form-label"><span>' + esc(label) + '</span>'
        + (rangeHint ? '<span class="form-hint mono">' + esc(rangeHint) + '</span>' : '')
        + '</label>'
        + '<input type="number" step="' + step + '" class="input mono" data-setting-control="1" data-setting-kind="' + esc(kind) + '" data-field="' + esc(fieldKey) + '" value="' + esc(val) + '" />';
    } else {
      const val = currentValue == null ? '' : String(currentValue);
      controlHtml = '<label class="form-label"><span>' + esc(label) + '</span></label>'
        + '<input type="text" class="input" data-setting-control="1" data-setting-kind="String" data-field="' + esc(fieldKey) + '" value="' + esc(val) + '" />';
    }

    return '<div class="setting-item" data-wrap-for="' + esc(fieldKey) + '">'
      + controlHtml
      + (desc ? '<div class="form-hint">' + esc(desc) + '</div>' : '')
      + '<div class="field-err-msg" data-err-for="' + esc(fieldKey) + '"></div>'
      + '</div>';
  }

  function renderModeSettings() {
    const d = state.draft;
    const modeDef = getModeDef(d.modeId);
    const schemas = (modeDef ? modeDef.settings : []).filter(s => !(d.modeId === 'campaign' && s.key === 'campaignProfileId'));
    const grid = $('mode-settings-grid');
    if (!schemas.length) {
      grid.innerHTML = '<div class="empty-state" style="grid-column:1/-1">' + esc(t('noModeSettings')) + '</div>';
      return;
    }
    grid.innerHTML = schemas.map(s => {
      const val = Object.prototype.hasOwnProperty.call(d.modeSettings, s.key) ? d.modeSettings[s.key] : s.defaultValue;
      return renderSettingControlHtml('modeSettings.' + s.key, s, val);
    }).join('');
  }

  function renderMechanicsEditor() {
    const d = state.draft;
    const enabledCount = d.mechanics.filter(m => m.enabled).length;
    $('mech-enabled-count').textContent = enabledCount + ' / ' + d.mechanics.length;
    $('btn-sort-mechs').textContent = state.sortMechsByPriority ? t('sortByRegistry') : t('sortByPriority');

    let ordered = d.mechanics.slice();
    if (state.sortMechsByPriority) {
      ordered.sort((a, b) => {
        if (a.enabled !== b.enabled) return a.enabled ? -1 : 1;
        const pa = Number(a.priority) || 0;
        const pb = Number(b.priority) || 0;
        if (pa !== pb) return pb - pa;
        return a.id.localeCompare(b.id);
      });
    }

    $('mechanics-list').innerHTML = ordered.map(m => {
      const def = getMechDef(m.id);
      if (!def) return '';
      const compatible = (def.compatibleModeIds || []).some(id => id.toLowerCase() === d.modeId.toLowerCase());
      const compatModesText = (def.compatibleModeIds || []).map(mid => {
        const md = getModeDef(mid);
        return md ? bi(md, 'nameEn', 'nameZh') : mid;
      }).join(', ');
      const expanded = Boolean(state.expandedMechs[m.id]);
      const cardClasses = ['mech-card'];
      if (m.enabled) cardClasses.push('enabled');
      if (m.enabled && !compatible) cardClasses.push('incompatible-enabled');

      const settingsHtml = (def.settings || []).map(s => {
        const val = m.settings && Object.prototype.hasOwnProperty.call(m.settings, s.key) ? m.settings[s.key] : s.defaultValue;
        return renderSettingControlHtml('mechanics[' + m.id + '].settings.' + s.key, s, val);
      }).join('');

      const simNote = bi(def, 'simulationRuleNoteEn', 'simulationRuleNoteZh');

      return '<div class="' + cardClasses.join(' ') + '" data-mechanic-card="' + esc(m.id) + '" data-testid="mech-card-' + esc(m.id) + '">'
        + '<div class="mech-head">'
        + '  <div class="mech-head-left">'
        + '    <input type="checkbox" class="mech-check" data-mech-toggle="' + esc(m.id) + '" data-field="mechanics[' + esc(m.id) + '].enabled"' + (m.enabled ? ' checked' : '') + ' />'
        + '    <span class="mech-name">' + esc(bi(def, 'nameEn', 'nameZh')) + '</span>'
        + '    <span class="mech-id-tag">' + esc(m.id) + '</span>'
        + (!compatible ? '<span class="chip ' + (m.enabled ? 'chip-err' : 'chip-warn') + '" title="' + esc(compatModesText) + '">' + esc(t('incompatibleBadge')) + ' (' + esc(compatModesText) + ')</span>' : '')
        + (def.isSimulatedLocalRule ? '<span class="chip chip-sim" title="' + esc(simNote) + '">' + esc(t('simulatedRuleBadge')) + '</span>' : '')
        + '  </div>'
        + '  <div class="mech-head-right">'
        + '    <span class="form-hint">' + esc(t('priorityLabel')) + '</span>'
        + '    <input type="number" class="prio-input mono" data-mech-prio="' + esc(m.id) + '" data-field="mechanics[' + esc(m.id) + '].priority" value="' + esc(m.priority) + '" />'
        + '    <button type="button" class="btn btn-xs" data-mech-step="' + esc(m.id) + '" data-delta="10" title="+10">↑</button>'
        + '    <button type="button" class="btn btn-xs" data-mech-step="' + esc(m.id) + '" data-delta="-10" title="-10">↓</button>'
        + '    <button type="button" class="btn btn-xs" data-mech-expand="' + esc(m.id) + '">' + esc(expanded ? t('settingsCollapse') : t('settingsExpand')) + '</button>'
        + '  </div>'
        + '</div>'
        + '<div class="mech-sub">'
        + '  <div>' + esc(bi(def, 'descriptionEn', 'descriptionZh')) + '</div>'
        + (def.isSimulatedLocalRule && simNote ? '<div style="color:#d8b4fe;font-size:11px">' + esc(simNote) + '</div>' : '')
        + '  <div class="field-err-msg" data-err-for="mechanics[' + esc(m.id) + '].enabled"></div>'
        + '  <div class="field-err-msg" data-err-for="mechanics[' + esc(m.id) + '].priority"></div>'
        + '  <div class="field-err-msg" data-err-for="mechanics[' + esc(m.id) + ']"></div>'
        + '</div>'
        + '<div class="mech-settings' + (expanded ? '' : ' collapsed') + '" data-mech-settings-box="' + esc(m.id) + '">'
        + '  <div class="settings-grid">' + settingsHtml + '</div>'
        + '</div>'
        + '</div>';
    }).join('');
  }

  function findFieldElement(fieldKey) {
    if (!fieldKey) return null;
    const lower = fieldKey.toLowerCase();
    const all = document.querySelectorAll('[data-field],[data-field-alt]');
    for (let i = 0; i < all.length; i++) {
      const el = all[i];
      const f1 = (el.getAttribute('data-field') || '').toLowerCase();
      const f2 = (el.getAttribute('data-field-alt') || '').toLowerCase();
      if (f1 === lower || f2 === lower) return el;
    }
    return null;
  }

  function applyValidationErrorsToDOM(shouldFocusFirst) {
    document.querySelectorAll('.field-invalid').forEach(el => el.classList.remove('field-invalid'));
    document.querySelectorAll('.invalid-wrap').forEach(el => el.classList.remove('invalid-wrap'));
    document.querySelectorAll('.mech-card.has-error').forEach(el => el.classList.remove('has-error'));
    document.querySelectorAll('.field-err-msg').forEach(el => {
      if (!el.closest('.modal-backdrop')) el.textContent = '';
    });

    const errors = state.validationErrors || [];
    const banner = $('validation-banner');
    if (!errors.length) {
      banner.classList.remove('show');
      return;
    }

    // Expand any mechanic card referenced by an error so the invalid control is visible & focusable
    let expandedAny = false;
    errors.forEach(err => {
      const match = /^mechanics\[([^\]]+)\]/i.exec(err.field || '');
      if (match && !state.expandedMechs[match[1]]) {
        state.expandedMechs[match[1]] = true;
        expandedAny = true;
      }
    });
    if (expandedAny) {
      renderMechanicsEditor();
    }

    $('validation-title').textContent = t('validationTitle');
    $('validation-list').innerHTML = errors.map((err, idx) => {
      const msg = bi(err, 'messageEn', 'messageZh');
      return '<li><button type="button" class="validation-link" data-focus-err-idx="' + idx + '">[' + esc(err.field || 'profile') + '] ' + esc(msg) + '</button></li>';
    }).join('');
    banner.classList.add('show');

    let firstEl = null;
    errors.forEach(err => {
      const field = err.field || '';
      const lower = field.toLowerCase();
      const msg = bi(err, 'messageEn', 'messageZh');

      const inputEl = findFieldElement(field);
      if (inputEl) {
        inputEl.classList.add('field-invalid');
        if (!firstEl) firstEl = inputEl;
      }

      document.querySelectorAll('[data-err-for]').forEach(slot => {
        if ((slot.getAttribute('data-err-for') || '').toLowerCase() === lower) {
          slot.textContent = slot.textContent ? (slot.textContent + ' ' + msg) : msg;
        }
      });

      document.querySelectorAll('[data-wrap-for]').forEach(wrap => {
        if ((wrap.getAttribute('data-wrap-for') || '').toLowerCase() === lower) {
          wrap.classList.add('invalid-wrap');
        }
      });

      const mechMatch = /^mechanics\[([^\]]+)\]/i.exec(field);
      if (mechMatch) {
        const card = document.querySelector('[data-mechanic-card="' + mechMatch[1] + '"]');
        if (card) card.classList.add('has-error');
      }
    });

    if (shouldFocusFirst) {
      if (firstEl) {
        firstEl.scrollIntoView({ behavior: 'smooth', block: 'center' });
        try { firstEl.focus(); } catch (_) {}
      } else {
        banner.scrollIntoView({ behavior: 'smooth', block: 'start' });
      }
    }
  }

  function buildPayloadAndClientErrors() {
    const d = state.draft;
    const clientErrors = [];

    const modeDef = getModeDef(d.modeId);
    const modeSettingsOut = {};
    if (modeDef) {
      (modeDef.settings || []).forEach(s => {
        let raw = d.modeSettings[s.key];
        if (d.modeId === 'campaign' && s.key === 'campaignProfileId') {
          raw = d.campaignProfileId || '';
        }
        modeSettingsOut[s.key] = coerceSettingValue(raw, s, 'modeSettings.' + s.key, clientErrors);
      });
    }

    const mechanicsOut = d.mechanics.map(m => {
      const def = getMechDef(m.id);
      const rawPrio = m.priority;
      let prioNum = Number(rawPrio);
      if (rawPrio === '' || rawPrio === null || rawPrio === undefined || !Number.isInteger(prioNum)) {
        clientErrors.push({
          field: 'mechanics[' + m.id + '].priority',
          code: 'invalid_type',
          messageEn: 'Mechanic "' + m.id + '" priority must be an integer (0..1000).',
          messageZh: '玩法「' + (def ? def.nameZh : m.id) + '」优先级必须为整数（0..1000）。'
        });
        prioNum = 0;
      }

      const settingsOut = {};
      if (def) {
        (def.settings || []).forEach(s => {
          const raw = m.settings ? m.settings[s.key] : s.defaultValue;
          settingsOut[s.key] = coerceSettingValue(raw, s, 'mechanics[' + m.id + '].settings.' + s.key, clientErrors);
        });
      }

      return {
        id: m.id,
        enabled: Boolean(m.enabled),
        priority: prioNum,
        settings: settingsOut
      };
    });

    const payload = {
      schemaVersion: d.schemaVersion || 1,
      id: String(d.id || ''),
      name: String(d.name || ''),
      modeId: String(d.modeId || ''),
      buildProfileId: String(d.buildProfileId || ''),
      campaignProfileId: d.modeId === 'campaign' ? (d.campaignProfileId || null) : null,
      modeSettings: modeSettingsOut,
      mechanics: mechanicsOut,
      isPreset: Boolean(d.isPreset),
      notes: String(d.notes || ''),
      updatedAtUtc: d.updatedAtUtc || new Date().toISOString()
    };

    return { payload, clientErrors };
  }

  function coerceSettingValue(raw, schema, fieldPath, clientErrors) {
    const kind = String(schema.kind || 'String');
    if (kind === 'Bool') return Boolean(raw);
    if (kind === 'Int') {
      const n = Number(raw);
      if (raw === '' || raw === null || raw === undefined || !Number.isInteger(n)) {
        clientErrors.push({
          field: fieldPath,
          code: 'invalid_type',
          messageEn: 'Setting "' + schema.labelEn + '" (' + schema.key + ') must be an integer.',
          messageZh: '配置项「' + schema.labelZh + '」（' + schema.key + '）必须为整数。'
        });
        return raw;
      }
      return n;
    }
    if (kind === 'Double') {
      const n = Number(raw);
      if (raw === '' || raw === null || raw === undefined || !Number.isFinite(n)) {
        clientErrors.push({
          field: fieldPath,
          code: 'invalid_type',
          messageEn: 'Setting "' + schema.labelEn + '" (' + schema.key + ') must be a finite number.',
          messageZh: '配置项「' + schema.labelZh + '」（' + schema.key + '）必须为有效数值。'
        });
        return raw;
      }
      return n;
    }
    return String(raw == null ? '' : raw);
  }

  async function saveCurrentProfile() {
    if (!state.draft) return false;
    const { payload, clientErrors } = buildPayloadAndClientErrors();
    if (clientErrors.length) {
      state.validationErrors = clientErrors;
      applyValidationErrorsToDOM(true);
      return false;
    }

    const url = '/api/modes/profile' + (state.isNewDraft ? '?create=true' : '');
    const res = await apiJson(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify(payload)
    });

    if (res.ok && res.data && res.data.ok && res.data.profile) {
      const saved = res.data.profile;
      state.activeProfileId = res.data.activeProfileId || state.activeProfileId;
      await refreshProfilesFromServer(saved.id);
      if (state.activeProfileId !== saved.id) {
        await setActiveProfile(saved.id);
      }
      showToast(t('toastSaved') + saved.name, 'ok');
      return true;
    }

    const errs = (res.data && Array.isArray(res.data.errors) && res.data.errors.length)
      ? res.data.errors
      : [{ field: 'profile', code: 'save_failed', messageEn: 'Failed to save profile (HTTP ' + res.status + ').', messageZh: '保存方案失败（HTTP ' + res.status + '）。' }];
    state.validationErrors = errs;
    applyValidationErrorsToDOM(true);
    return false;
  }

  async function setActiveProfile(profileId) {
    const res = await apiJson('/api/modes/active', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ id: profileId })
    });
    if (res.ok && res.data && res.data.ok) {
      state.activeProfileId = res.data.activeProfileId || profileId;
      renderProfileList();
    }
  }

  async function refreshProfilesFromServer(selectId) {
    const res = await apiJson('/api/modes/profiles');
    if (!res.ok || !res.data) {
      showToast(t('toastLoadFailed') + res.status, 'err');
      return;
    }
    state.profiles = res.data.profiles || [];
    state.activeProfileId = res.data.activeProfileId || null;
    state.corruptedFiles = res.data.corruptedFiles || [];
    renderCorruptedBanner();

    const targetId = selectId || state.selectedProfileId || state.activeProfileId || (state.profiles[0] ? state.profiles[0].id : null);
    const target = state.profiles.find(p => p.id === targetId) || state.profiles[0] || null;
    if (target) {
      loadProfileIntoEditor(target, false);
    } else {
      loadProfileIntoEditor(createBlankDraft(), true);
    }
  }

  // --- Simulation & Compare rendering ---
  function renderScenarioControls() {
    const scenarios = state.catalog.scenarios || [];
    if (!state.selectedScenarioId && scenarios[0]) {
      state.selectedScenarioId = scenarios[0].id;
      state.seedValue = scenarios[0].defaultSeed;
    }
    $('sim-scenario').innerHTML = scenarios.map(s => {
      const mDef = getModeDef(s.recommendedModeId);
      const mName = mDef ? bi(mDef, 'nameEn', 'nameZh') : s.recommendedModeId;
      const lbl = '[' + mName + '] ' + bi(s, 'nameEn', 'nameZh');
      return '<option value="' + esc(s.id) + '"' + (s.id === state.selectedScenarioId ? ' selected' : '') + '>' + esc(lbl) + '</option>';
    }).join('');
    $('sim-seed').value = String(state.seedValue);

    const sc = getScenarioDef(state.selectedScenarioId);
    if (sc) {
      const mDef = getModeDef(sc.recommendedModeId);
      const mName = mDef ? bi(mDef, 'nameEn', 'nameZh') : sc.recommendedModeId;
      $('sim-scenario-desc').innerHTML =
        '<div>' + esc(bi(sc, 'descriptionEn', 'descriptionZh')) + '</div>'
        + '<div class="chip-row" style="margin-top:5px">'
        + '<span class="chip chip-mode">' + esc(t('recommendedMode')) + ': ' + esc(mName) + '</span>'
        + '<span class="chip chip-zone">' + esc(t('initialZone')) + ': ' + esc(sc.initialZoneCode) + '</span>'
        + '<span class="chip chip-mech">' + esc(t('defaultSeedLbl')) + ': ' + esc(sc.defaultSeed) + '</span>'
        + '</div>';
    } else {
      $('sim-scenario-desc').textContent = '';
    }
  }

  function statusLabel(st) {
    const map = I18N[state.lang].statusLabels || {};
    return map[st] || st || '-';
  }

  function kindLabel(k) {
    const map = I18N[state.lang].kindLabels || {};
    return map[k] || k || '-';
  }

  function renderSimulationPanel() {
    const running = Boolean(state.session && state.session.running);
    const badge = $('sim-session-badge');
    badge.textContent = running ? t('sessionStateRunning') : t('sessionStateIdle');
    badge.className = 'chip ' + (running ? 'chip-warn' : 'chip-active');
    $('btn-stop-sim').disabled = !running;
    updateDirtyUI();

    const r = state.currentResult;
    const accessPill = $('backend-access-pill');
    const backendCount = r ? (r.realBackendAccessCount || 0) : 0;
    accessPill.textContent = t('realBackendCalls') + ': ' + backendCount;
    accessPill.className = 'backend-zero-pill' + (backendCount > 0 ? ' violated' : '');

    if (!r) {
      $('sim-summary-body').innerHTML = '<div class="empty-state">' + esc(t('noRunYet')) + '</div>';
      $('sim-outcomes-body').innerHTML = '<div class="empty-state">' + esc(t('noOutcomes')) + '</div>';
      $('sim-timeline-body').innerHTML = '<div class="empty-state">' + esc(t('noTimeline')) + '</div>';
      $('timeline-count').textContent = '0';
      return;
    }

    const pct = Math.max(0, Math.min(100, Math.round(Number(r.modeProgressPct || 0))));
    const digestShort = (r.normalizedDigest || '').slice(0, 12) || '-';

    let objHtml = '';
    if (r.completedModeObjectives && r.completedModeObjectives.length) {
      objHtml += '<div style="margin-top:7px"><span class="form-hint">' + esc(t('completedObjectives')) + ':</span><div class="obj-list">'
        + r.completedModeObjectives.map(o => '<span class="chip chip-active">✓ ' + esc(o) + '</span>').join('')
        + '</div></div>';
    }
    if (r.unmetModeObjectives && r.unmetModeObjectives.length) {
      objHtml += '<div style="margin-top:6px"><span class="form-hint">' + esc(t('unmetObjectives')) + ':</span><div class="obj-list">'
        + r.unmetModeObjectives.map(o => '<span class="chip chip-err">✕ ' + esc(o) + '</span>').join('')
        + '</div></div>';
    }
    if (r.preservedCampaignGoals && r.preservedCampaignGoals.length) {
      objHtml += '<div style="margin-top:6px"><span class="form-hint">' + esc(t('preservedGoals')) + ':</span><div class="obj-list">'
        + r.preservedCampaignGoals.map(o => '<span class="chip chip-zone">' + esc(o) + '</span>').join('')
        + '</div></div>';
    }

    $('sim-summary-body').innerHTML =
      '<div style="display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap">'
      + '  <div style="font-weight:700;color:#fff">' + esc(r.runProfileName) + ' · <span style="color:var(--accent)">' + esc(bi(r, 'scenarioNameEn', 'scenarioNameZh')) + '</span></div>'
      + '  <span class="st-pill st-' + esc(r.status) + '" data-testid="run-status-pill">' + esc(statusLabel(r.status)) + '</span>'
      + '</div>'
      + '<div style="margin-top:5px;font-size:12px;color:var(--text-dim)"><strong>' + esc(t('endReason')) + ':</strong> '
      + esc(bi(r, 'endReasonEn', 'endReasonZh')) + (r.endReasonCode ? ' <span class="mono" style="color:var(--text-muted)">(' + esc(r.endReasonCode) + ')</span>' : '')
      + '</div>'
      + '<div style="margin-top:7px;display:flex;justify-content:space-between;font-size:11.5px;color:var(--text-dim)">'
      + '  <span>' + esc(t('modeProgress')) + '</span><span class="mono">' + pct + '%</span>'
      + '</div>'
      + '<div class="progress-track"><div class="progress-fill" style="width:' + pct + '%"></div></div>'
      + '<div class="metric-grid">'
      + '  <div class="metric-box"><div class="metric-k">' + esc(t('metricTicks')) + '</div><div class="metric-v">' + esc(r.totalTicks) + '</div></div>'
      + '  <div class="metric-box"><div class="metric-k">' + esc(t('metricDuration')) + '</div><div class="metric-v">' + esc(Number(r.simulatedDurationSec || 0).toFixed(1)) + 's</div></div>'
      + '  <div class="metric-box"><div class="metric-k">' + esc(t('metricTransitions')) + '</div><div class="metric-v">' + esc(r.zoneTransitions) + '</div></div>'
      + '  <div class="metric-box"><div class="metric-k">' + esc(t('metricDuplicates')) + '</div><div class="metric-v">' + esc(r.duplicateEventsIgnored) + '</div></div>'
      + '  <div class="metric-box"><div class="metric-k">' + esc(t('metricSeed')) + '</div><div class="metric-v">' + esc(r.seed) + '</div></div>'
      + '  <div class="metric-box" title="' + esc(r.normalizedDigest || '') + '"><div class="metric-k">' + esc(t('metricDigest')) + '</div><div class="metric-v">' + esc(digestShort) + '</div></div>'
      + '</div>'
      + objHtml;

    // Mechanic outcomes
    const outcomes = r.mechanicOutcomes || [];
    if (!outcomes.length) {
      $('sim-outcomes-body').innerHTML = '<div class="empty-state">' + esc(t('noOutcomes')) + '</div>';
    } else {
      $('sim-outcomes-body').innerHTML = '<div class="outcome-grid">' + outcomes.map(o => {
        const metricsEntries = o.metrics ? Object.entries(o.metrics) : [];
        const metricsHtml = metricsEntries.length
          ? '<div class="chip-row">' + metricsEntries.map(([k, v]) => '<span class="chip chip-mech mono">' + esc(k) + '=' + esc(v) + '</span>').join('') + '</div>'
          : '';
        return '<div class="outcome-card" data-testid="outcome-' + esc(o.mechanicId) + '">'
          + '<div class="outcome-top">'
          + '  <span style="font-weight:700;color:#fff">' + esc(bi(o, 'nameEn', 'nameZh')) + '</span>'
          + '  <span class="st-pill st-' + esc(o.status) + '">' + esc(statusLabel(o.status)) + '</span>'
          + '</div>'
          + '<div class="outcome-meta">'
          + '  <span>P:' + esc(o.priority) + '</span>'
          + '  <span>' + esc(o.progressCurrent) + '/' + esc(o.progressTarget) + '</span>'
          + '  <span>ev:' + esc(o.eventsProcessed) + '</span>'
          + '</div>'
          + '<div class="outcome-sum">' + esc(bi(o, 'summaryEn', 'summaryZh')) + '</div>'
          + metricsHtml
          + '</div>';
      }).join('') + '</div>';
    }

    // Timeline
    const timeline = r.timeline || [];
    $('timeline-count').textContent = String(timeline.length);
    if (!timeline.length) {
      $('sim-timeline-body').innerHTML = '<div class="empty-state">' + esc(t('noTimeline')) + '</div>';
    } else {
      const rowsHtml = timeline.map(row => {
        const skippedHtml = (row.skipped && row.skipped.length)
          ? row.skipped.map(s =>
              '<div class="skipped-item">'
              + '<strong>' + esc(bi(s, 'nameEn', 'nameZh')) + '</strong>'
              + ' <span class="mono">(P:' + esc(s.priority) + ', ' + esc(s.reasonCode) + ')</span>: '
              + esc(bi(s, 'reasonEn', 'reasonZh'))
              + '</div>'
            ).join('')
          : '<span style="color:var(--text-muted)">—</span>';

        return '<tr>'
          + '<td class="mono" style="white-space:nowrap">#' + esc(row.tick) + '<br><span style="color:var(--text-muted)">' + esc(Number(row.virtualTimeSec || 0).toFixed(1)) + 's</span></td>'
          + '<td class="mono">' + esc(row.zoneCode || '-') + '</td>'
          + '<td><span class="kind-tag">' + esc(kindLabel(row.selectedKind)) + '</span><strong>' + esc(bi(row, 'selectedNameEn', 'selectedNameZh') || row.selectedId) + '</strong></td>'
          + '<td><div class="mono" style="color:#a5f3fc">' + esc(row.action) + ' → ' + esc(row.outcome) + '</div>'
          + '<div style="color:var(--text-dim);margin-top:2px">' + esc(bi(row, 'reasonEn', 'reasonZh')) + '</div></td>'
          + '<td>' + skippedHtml + '</td>'
          + '</tr>';
      }).join('');

      $('sim-timeline-body').innerHTML =
        '<div class="table-wrap"><table class="timeline" data-testid="timeline-table">'
        + '<thead><tr>'
        + '<th>' + esc(t('thTick')) + '</th>'
        + '<th>' + esc(t('thZone')) + '</th>'
        + '<th>' + esc(t('thSelected')) + '</th>'
        + '<th>' + esc(t('thAction')) + '</th>'
        + '<th>' + esc(t('thSkipped')) + '</th>'
        + '</tr></thead><tbody>' + rowsHtml + '</tbody></table></div>';
    }
  }

  function formatRunOptionLabel(r, idx) {
    const sc = bi(r, 'scenarioNameEn', 'scenarioNameZh') || r.scenarioId;
    return '#' + (r.sessionId || (idx + 1)) + ' · ' + r.runProfileName + ' · ' + sc + ' (seed ' + r.seed + ', ' + statusLabel(r.status) + ')';
  }

  function renderCompareSelectors() {
    const hist = state.history || [];
    const selA = $('compare-a');
    const selB = $('compare-b');
    const canCompare = hist.length >= 2;
    $('btn-compare-last2').disabled = !canCompare;
    $('btn-compare-selected').disabled = !canCompare;

    if (!hist.length) {
      selA.innerHTML = '<option value="">—</option>';
      selB.innerHTML = '<option value="">—</option>';
      $('compare-result-body').innerHTML = '<div class="empty-state" style="margin-top:8px">' + esc(t('compareHint')) + '</div>';
      return;
    }

    if (state.compareAIdx === '' || Number(state.compareAIdx) >= hist.length) {
      state.compareAIdx = hist.length >= 2 ? String(hist.length - 2) : '0';
    }
    if (state.compareBIdx === '' || Number(state.compareBIdx) >= hist.length) {
      state.compareBIdx = String(hist.length - 1);
    }

    const opts = hist.map((r, i) => '<option value="' + i + '">' + esc(formatRunOptionLabel(r, i)) + '</option>').join('');
    selA.innerHTML = opts;
    selB.innerHTML = opts;
    selA.value = state.compareAIdx;
    selB.value = state.compareBIdx;

    renderCompareResult();
  }

  function renderCompareResult() {
    const box = $('compare-result-body');
    const c = state.compareResult;
    if (!c) {
      box.innerHTML = '<div class="empty-state" style="margin-top:8px">' + esc(t('compareHint')) + '</div>';
      return;
    }
    const orderA = (c.mechanicOrderA || []).map(id => {
      const def = getMechDef(id);
      return '<span class="chip chip-mode">' + esc(def ? bi(def, 'nameEn', 'nameZh') : id) + '</span>';
    }).join(' → ') || '<span class="form-hint">—</span>';
    const orderB = (c.mechanicOrderB || []).map(id => {
      const def = getMechDef(id);
      return '<span class="chip chip-sim">' + esc(def ? bi(def, 'nameEn', 'nameZh') : id) + '</span>';
    }).join(' → ') || '<span class="form-hint">—</span>';

    const divBadge = (c.firstDivergentTick != null && c.firstDivergentTick >= 0)
      ? '<span class="chip chip-warn mono">Tick #' + esc(c.firstDivergentTick) + '</span>'
      : '<span class="chip chip-active">' + esc(t('noDivergence')) + '</span>';

    const divSummary = bi(c, 'divergenceSummaryEn', 'divergenceSummaryZh');
    const diffs = state.lang === 'zh' ? (c.differencesZh || c.differencesEn || []) : (c.differencesEn || c.differencesZh || []);

    box.innerHTML = '<div class="compare-result" data-testid="compare-result">'
      + '<div style="display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap">'
      + '  <strong style="color:#fff">' + esc(t('firstDivergent')) + '</strong>' + divBadge
      + '</div>'
      + (divSummary ? '<div style="font-size:12px;color:#fde68a">' + esc(divSummary) + '</div>' : '')
      + '<div><div class="form-hint">' + esc(t('orderA')) + ' (' + esc(c.runALabel) + '):</div><div class="chip-row" style="margin-top:3px">' + orderA + '</div></div>'
      + '<div><div class="form-hint">' + esc(t('orderB')) + ' (' + esc(c.runBLabel) + '):</div><div class="chip-row" style="margin-top:3px">' + orderB + '</div></div>'
      + (diffs.length
          ? '<div><div class="form-hint">' + esc(t('diffHeading')) + ':</div><ul class="diff-list">' + diffs.map(d => '<li>' + esc(d) + '</li>').join('') + '</ul></div>'
          : '')
      + '</div>';
  }

  async function runSimulation() {
    if (state.isNewDraft || !state.selectedProfileId) return;
    const scenarioId = $('sim-scenario').value;
    const seed = parseInt($('sim-seed').value, 10);
    const seedVal = Number.isFinite(seed) ? seed : 42;

    $('btn-run-sim').disabled = true;
    const res = await apiJson('/api/modes/run', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({
        profileId: state.selectedProfileId,
        scenarioId,
        seed: seedVal
      })
    });

    if (res.ok && res.data && res.data.ok && res.data.result) {
      state.session = res.data.session || null;
      const result = res.data.result;
      state.currentResult = result;
      if (!state.history.some(h => h.sessionId === result.sessionId)) {
        state.history.push(result);
      }
      if (state.history.length >= 2) {
        state.compareAIdx = String(state.history.length - 2);
        state.compareBIdx = String(state.history.length - 1);
      }
      renderSimulationPanel();
      renderCompareSelectors();
      showToast(t('toastRunDone') + statusLabel(result.status), result.status === 'Completed' ? 'ok' : 'warn');
    } else {
      const errs = (res.data && res.data.errors) || [];
      const msg = errs.length ? bi(errs[0], 'messageEn', 'messageZh') : ('HTTP ' + res.status);
      showToast(msg, 'err');
      updateDirtyUI();
    }
  }

  async function stopSimulation() {
    const res = await apiJson('/api/modes/stop', { method: 'POST' });
    if (res.ok && res.data) {
      state.session = res.data.session || null;
      renderSimulationPanel();
      showToast(t('toastStopped'), 'warn');
    }
  }

  async function compareRuns(idxA, idxB) {
    const hist = state.history || [];
    if (hist.length < 2) {
      showToast(t('toastNeed2Runs'), 'warn');
      return;
    }
    const runA = hist[idxA];
    const runB = hist[idxB];
    if (!runA || !runB) return;

    const labelA = formatRunOptionLabel(runA, idxA);
    const labelB = formatRunOptionLabel(runB, idxB);

    const res = await apiJson('/api/modes/compare', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ runA, runB, labelA, labelB })
    });
    if (res.ok && res.data) {
      state.compareResult = res.data;
      renderCompareResult();
    } else {
      showToast('Compare failed (HTTP ' + res.status + ')', 'err');
    }
  }

  // --- Profile CRUD Modals ---
  function openDuplicateModal() {
    const p = state.profiles.find(x => x.id === state.selectedProfileId);
    if (!p) return;
    $('md-source').textContent = t('mdSource') + p.name + ' (' + p.id + ')';
    $('md-name-input').value = p.name + ' (Copy)';
    $('md-err').textContent = '';
    openModal('modal-duplicate');
    $('md-name-input').focus();
  }

  async function confirmDuplicate() {
    const p = state.profiles.find(x => x.id === state.selectedProfileId);
    if (!p) return;
    const newName = $('md-name-input').value.trim();
    const res = await apiJson('/api/modes/profile/duplicate', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ id: p.id, newName: newName || null })
    });
    if (res.ok && res.data && res.data.ok && res.data.profile) {
      closeModal('modal-duplicate');
      await refreshProfilesFromServer(res.data.profile.id);
      await setActiveProfile(res.data.profile.id);
      showToast(t('toastDuplicated') + res.data.profile.name, 'ok');
    } else {
      const errs = (res.data && res.data.errors) || [];
      $('md-err').textContent = errs.length ? bi(errs[0], 'messageEn', 'messageZh') : ('HTTP ' + res.status);
    }
  }

  function openRenameModal() {
    const p = state.profiles.find(x => x.id === state.selectedProfileId);
    if (!p) return;
    $('mr-target').textContent = t('mrTarget') + p.name + ' (' + p.id + ')';
    $('mr-name-input').value = p.name;
    $('mr-err').textContent = '';
    openModal('modal-rename');
    $('mr-name-input').focus();
  }

  async function confirmRename() {
    const p = state.profiles.find(x => x.id === state.selectedProfileId);
    if (!p) return;
    const name = $('mr-name-input').value;
    const res = await apiJson('/api/modes/profile/rename', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: JSON.stringify({ id: p.id, name })
    });
    if (res.ok && res.data && res.data.ok && res.data.profile) {
      closeModal('modal-rename');
      await refreshProfilesFromServer(res.data.profile.id);
      showToast(t('toastRenamed') + res.data.profile.name, 'ok');
    } else {
      const errs = (res.data && res.data.errors) || [];
      $('mr-err').textContent = errs.length ? bi(errs[0], 'messageEn', 'messageZh') : ('HTTP ' + res.status);
    }
  }

  function openDeleteModal() {
    const p = state.profiles.find(x => x.id === state.selectedProfileId);
    if (!p) return;
    $('mx-details').innerHTML =
      '<div style="font-weight:700;color:#fff">' + esc(p.name) + '</div>'
      + '<div class="mono" style="font-size:12px;color:var(--text-muted);margin-top:3px">ID: ' + esc(p.id) + '</div>'
      + (p.isPreset ? '<div style="margin-top:6px;font-size:12px;color:#fcd34d">' + esc(t('mxPresetWarn')) + '</div>' : '');
    openModal('modal-delete');
  }

  async function confirmDelete() {
    const p = state.profiles.find(x => x.id === state.selectedProfileId);
    if (!p) return;
    const res = await apiJson('/api/modes/profile?id=' + encodeURIComponent(p.id), { method: 'DELETE' });
    if (res.ok && res.data && res.data.ok) {
      closeModal('modal-delete');
      const deletedName = p.name;
      state.selectedProfileId = res.data.activeProfileId || null;
      await refreshProfilesFromServer(res.data.activeProfileId || null);
      showToast(t('toastDeleted') + deletedName, 'ok');
    } else {
      showToast('Delete failed (HTTP ' + res.status + ')', 'err');
    }
  }

  async function exportCurrentProfile() {
    if (!state.selectedProfileId || state.isNewDraft) return;
    const id = state.selectedProfileId;
    const res = await fetch('/api/modes/profile/export?id=' + encodeURIComponent(id));
    if (!res.ok) {
      showToast('Export failed (HTTP ' + res.status + ')', 'err');
      return;
    }
    const text = await res.text();
    const blob = new Blob([text], { type: 'application/json;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = id + '.json';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    setTimeout(() => URL.revokeObjectURL(url), 1000);
    showToast(t('toastExported') + id + '.json', 'ok');
  }

  function openImportModal() {
    $('mi-file').value = '';
    $('mi-json').value = '';
    $('mi-err-banner').classList.remove('show');
    $('mi-err-list').innerHTML = '';
    openModal('modal-import');
    $('mi-json').focus();
  }

  async function confirmImport() {
    const raw = $('mi-json').value;
    const res = await apiJson('/api/modes/profile/import', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8' },
      body: raw
    });

    if (res.ok && res.data && res.data.ok && res.data.profile) {
      closeModal('modal-import');
      const imp = res.data.profile;
      await refreshProfilesFromServer(imp.id);
      await setActiveProfile(imp.id);
      if (res.data.savedAsCopy) {
        showToast(t('toastImportedCopy') + imp.id + ' (from ' + (res.data.originalId || '') + ')', 'warn');
      } else {
        showToast(t('toastImported') + imp.name + ' (' + imp.id + ')', 'ok');
      }
      return;
    }

    const errs = (res.data && Array.isArray(res.data.errors) && res.data.errors.length)
      ? res.data.errors
      : [{ field: 'json', messageEn: 'Import failed (HTTP ' + res.status + ').', messageZh: '导入失败（HTTP ' + res.status + '）。' }];
    $('mi-err-list').innerHTML = errs.map(e => '<li>[' + esc(e.field || 'json') + '] ' + esc(bi(e, 'messageEn', 'messageZh')) + '</li>').join('');
    $('mi-err-banner').classList.add('show');
  }

  // --- Event wiring ---
  function bindEvents() {
    $('btn-lang').addEventListener('click', () => {
      state.lang = state.lang === 'zh' ? 'en' : 'zh';
      localStorage.setItem('poe2radar_modes_lang', state.lang);
      renderStaticTexts();
      renderCorruptedBanner();
      renderProfileList();
      renderEditor();
      renderScenarioControls();
      renderSimulationPanel();
      renderCompareSelectors();
    });

    $('profile-search').addEventListener('input', (e) => {
      state.searchQuery = e.target.value;
      renderProfileList();
    });

    $('profile-list').addEventListener('click', (e) => {
      const card = e.target.closest('[data-profile-id]');
      if (!card) return;
      const id = card.getAttribute('data-profile-id');
      if (!state.isNewDraft && id === state.selectedProfileId) return;
      const target = state.profiles.find(p => p.id === id);
      if (!target) return;
      guardUnsaved(async () => {
        loadProfileIntoEditor(target, false);
        await setActiveProfile(target.id);
      });
    });

    $('btn-new-profile').addEventListener('click', () => {
      guardUnsaved(() => {
        loadProfileIntoEditor(createBlankDraft(), true);
        $('field-id').focus();
      });
    });

    $('btn-dup-profile').addEventListener('click', () => {
      guardUnsaved(() => openDuplicateModal());
    });

    $('btn-rename-profile').addEventListener('click', () => {
      guardUnsaved(() => openRenameModal());
    });

    $('btn-del-profile').addEventListener('click', () => {
      openDeleteModal();
    });

    $('btn-import-profile').addEventListener('click', () => {
      guardUnsaved(() => openImportModal());
    });

    $('btn-export-profile').addEventListener('click', () => {
      exportCurrentProfile();
    });

    // Basic form inputs
    $('field-id').addEventListener('input', (e) => {
      if (!state.draft || !state.isNewDraft) return;
      state.draft.id = e.target.value;
      updateDirtyUI();
    });

    $('field-name').addEventListener('input', (e) => {
      if (!state.draft) return;
      state.draft.name = e.target.value;
      updateDirtyUI();
    });

    $('field-notes').addEventListener('input', (e) => {
      if (!state.draft) return;
      state.draft.notes = e.target.value;
      updateDirtyUI();
    });

    $('field-buildProfileId').addEventListener('change', (e) => {
      if (!state.draft) return;
      state.draft.buildProfileId = e.target.value;
      updateDirtyUI();
    });

    $('field-modeId').addEventListener('change', (e) => {
      if (!state.draft) return;
      const newMode = e.target.value;
      state.draft.modeId = newMode;
      const modeDef = getModeDef(newMode);
      state.draft.modeSettings = defaultSettingsForSchemas(modeDef ? modeDef.settings : []);
      if (newMode === 'campaign') {
        const defaultCamp = state.draft.campaignProfileId || (state.catalog.campaignProfiles[0] ? state.catalog.campaignProfiles[0].id : null);
        state.draft.campaignProfileId = defaultCamp;
        if (defaultCamp) state.draft.modeSettings.campaignProfileId = defaultCamp;
      } else {
        state.draft.campaignProfileId = null;
      }
      renderModeInfoAndCampaign();
      renderModeSettings();
      renderMechanicsEditor();
      applyValidationErrorsToDOM(false);
      updateDirtyUI();
    });

    $('field-campaignProfileId').addEventListener('change', (e) => {
      if (!state.draft) return;
      state.draft.campaignProfileId = e.target.value;
      state.draft.modeSettings.campaignProfileId = e.target.value;
      renderModeInfoAndCampaign();
      updateDirtyUI();
    });

    $('btn-reset-mode-defaults').addEventListener('click', () => {
      if (!state.draft) return;
      const modeDef = getModeDef(state.draft.modeId);
      state.draft.modeSettings = defaultSettingsForSchemas(modeDef ? modeDef.settings : []);
      if (state.draft.modeId === 'campaign' && state.draft.modeSettings.campaignProfileId) {
        state.draft.campaignProfileId = String(state.draft.modeSettings.campaignProfileId);
        renderModeInfoAndCampaign();
      }
      renderModeSettings();
      updateDirtyUI();
    });

    // Delegated Mode Settings changes
    $('mode-settings-grid').addEventListener('input', handleDynamicSettingChange);
    $('mode-settings-grid').addEventListener('change', handleDynamicSettingChange);

    // Delegated Mechanics Editor changes
    $('mechanics-list').addEventListener('change', (e) => {
      if (!state.draft) return;
      const tEl = e.target;
      if (tEl.hasAttribute('data-mech-toggle')) {
        const mid = tEl.getAttribute('data-mech-toggle');
        const mech = state.draft.mechanics.find(m => m.id === mid);
        if (mech) {
          mech.enabled = tEl.checked;
          if (mech.enabled) state.expandedMechs[mid] = true;
          renderMechanicsEditor();
          applyValidationErrorsToDOM(false);
          updateDirtyUI();
        }
        return;
      }
      if (tEl.hasAttribute('data-setting-control')) {
        handleDynamicSettingChange(e);
      }
    });

    $('mechanics-list').addEventListener('input', (e) => {
      if (!state.draft) return;
      const tEl = e.target;
      if (tEl.hasAttribute('data-mech-prio')) {
        const mid = tEl.getAttribute('data-mech-prio');
        const mech = state.draft.mechanics.find(m => m.id === mid);
        if (mech) {
          const val = tEl.value;
          mech.priority = val === '' ? '' : (Number.isInteger(Number(val)) ? Number(val) : val);
          updateDirtyUI();
        }
        return;
      }
      if (tEl.hasAttribute('data-setting-control')) {
        handleDynamicSettingChange(e);
      }
    });

    $('mechanics-list').addEventListener('click', (e) => {
      if (!state.draft) return;
      const stepBtn = e.target.closest('[data-mech-step]');
      if (stepBtn) {
        const mid = stepBtn.getAttribute('data-mech-step');
        const delta = parseInt(stepBtn.getAttribute('data-delta'), 10);
        const mech = state.draft.mechanics.find(m => m.id === mid);
        if (mech) {
          const cur = Number.isFinite(Number(mech.priority)) ? Number(mech.priority) : 0;
          mech.priority = Math.max(0, Math.min(1000, cur + delta));
          renderMechanicsEditor();
          applyValidationErrorsToDOM(false);
          updateDirtyUI();
        }
        return;
      }
      const expBtn = e.target.closest('[data-mech-expand]');
      if (expBtn) {
        const mid = expBtn.getAttribute('data-mech-expand');
        state.expandedMechs[mid] = !state.expandedMechs[mid];
        renderMechanicsEditor();
      }
    });

    $('btn-sort-mechs').addEventListener('click', () => {
      state.sortMechsByPriority = !state.sortMechsByPriority;
      renderMechanicsEditor();
      applyValidationErrorsToDOM(false);
    });

    $('btn-disable-all-mechs').addEventListener('click', () => {
      if (!state.draft) return;
      state.draft.mechanics.forEach(m => { m.enabled = false; });
      renderMechanicsEditor();
      applyValidationErrorsToDOM(false);
      updateDirtyUI();
    });

    // Clickable validation error links
    $('validation-list').addEventListener('click', (e) => {
      const btn = e.target.closest('[data-focus-err-idx]');
      if (!btn) return;
      const idx = parseInt(btn.getAttribute('data-focus-err-idx'), 10);
      const err = state.validationErrors[idx];
      if (!err) return;
      const el = findFieldElement(err.field);
      if (el) {
        el.scrollIntoView({ behavior: 'smooth', block: 'center' });
        try { el.focus(); } catch (_) {}
      }
    });

    // Save / Revert
    $('btn-save-profile').addEventListener('click', () => {
      saveCurrentProfile();
    });

    $('btn-revert-profile').addEventListener('click', () => {
      if (state.isNewDraft) {
        const fallback = state.profiles.find(p => p.id === state.activeProfileId) || state.profiles[0];
        if (fallback) loadProfileIntoEditor(fallback, false);
        else loadProfileIntoEditor(createBlankDraft(), true);
      } else {
        const saved = state.profiles.find(p => p.id === state.selectedProfileId);
        if (saved) loadProfileIntoEditor(saved, false);
      }
      showToast(t('toastReverted'), 'warn');
    });

    // Simulation controls
    $('sim-scenario').addEventListener('change', (e) => {
      state.selectedScenarioId = e.target.value;
      const sc = getScenarioDef(state.selectedScenarioId);
      if (sc) {
        state.seedValue = sc.defaultSeed;
        state.userEditedSeed = false;
      }
      renderScenarioControls();
    });

    $('sim-seed').addEventListener('input', (e) => {
      state.seedValue = e.target.value;
      state.userEditedSeed = true;
    });

    $('btn-run-sim').addEventListener('click', () => runSimulation());
    $('btn-stop-sim').addEventListener('click', () => stopSimulation());

    // Compare controls
    $('compare-a').addEventListener('change', (e) => { state.compareAIdx = e.target.value; });
    $('compare-b').addEventListener('change', (e) => { state.compareBIdx = e.target.value; });
    $('btn-compare-last2').addEventListener('click', () => {
      const len = state.history.length;
      if (len < 2) { showToast(t('toastNeed2Runs'), 'warn'); return; }
      state.compareAIdx = String(len - 2);
      state.compareBIdx = String(len - 1);
      $('compare-a').value = state.compareAIdx;
      $('compare-b').value = state.compareBIdx;
      compareRuns(len - 2, len - 1);
    });
    $('btn-compare-selected').addEventListener('click', () => {
      compareRuns(parseInt($('compare-a').value, 10), parseInt($('compare-b').value, 10));
    });

    // Modal: Unsaved Changes Guard
    $('mu-cancel').addEventListener('click', () => {
      state.pendingAction = null;
      closeModal('modal-unsaved');
    });
    $('mu-discard').addEventListener('click', () => {
      const fn = state.pendingAction;
      state.pendingAction = null;
      closeModal('modal-unsaved');
      if (fn) fn();
    });
    $('mu-save').addEventListener('click', async () => {
      const fn = state.pendingAction;
      state.pendingAction = null;
      closeModal('modal-unsaved');
      const ok = await saveCurrentProfile();
      if (ok && fn) fn();
    });

    // Modal: Duplicate
    $('md-cancel').addEventListener('click', () => closeModal('modal-duplicate'));
    $('md-confirm').addEventListener('click', () => confirmDuplicate());

    // Modal: Rename
    $('mr-cancel').addEventListener('click', () => closeModal('modal-rename'));
    $('mr-confirm').addEventListener('click', () => confirmRename());

    // Modal: Delete
    $('mx-cancel').addEventListener('click', () => closeModal('modal-delete'));
    $('mx-confirm').addEventListener('click', () => confirmDelete());

    // Modal: Import
    $('mi-cancel').addEventListener('click', () => closeModal('modal-import'));
    $('mi-confirm').addEventListener('click', () => confirmImport());
    $('mi-file').addEventListener('change', (e) => {
      const file = e.target.files && e.target.files[0];
      if (!file) return;
      const reader = new FileReader();
      reader.onload = () => {
        $('mi-json').value = String(reader.result || '');
      };
      reader.readAsText(file, 'utf-8');
    });

    // Escape closes any open modal
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') {
        document.querySelectorAll('.modal-backdrop.open').forEach(m => m.classList.remove('open'));
        state.pendingAction = null;
      }
    });
  }

  function handleDynamicSettingChange(e) {
    if (!state.draft) return;
    const el = e.target;
    if (!el || !el.hasAttribute('data-setting-control')) return;
    const field = el.getAttribute('data-field') || '';
    const kind = el.getAttribute('data-setting-kind') || 'String';
    let val;
    if (kind === 'Bool') {
      val = el.checked;
    } else if (kind === 'Int' || kind === 'Double') {
      const raw = el.value;
      if (raw === '') val = '';
      else {
        const num = Number(raw);
        val = Number.isFinite(num) ? num : raw;
      }
    } else {
      val = el.value;
    }

    if (field.startsWith('modeSettings.')) {
      const key = field.slice('modeSettings.'.length);
      state.draft.modeSettings[key] = val;
      updateDirtyUI();
      return;
    }

    const mMatch = /^mechanics\[([^\]]+)\]\.settings\.(.+)$/.exec(field);
    if (mMatch) {
      const mech = state.draft.mechanics.find(m => m.id === mMatch[1]);
      if (mech) {
        if (!mech.settings) mech.settings = {};
        mech.settings[mMatch[2]] = val;
        updateDirtyUI();
      }
    }
  }

  async function init() {
    renderStaticTexts();
    bindEvents();

    const [catRes, profRes, sessRes] = await Promise.all([
      apiJson('/api/modes/catalog'),
      apiJson('/api/modes/profiles'),
      apiJson('/api/modes/session')
    ]);

    if (catRes.ok && catRes.data) {
      state.catalog = catRes.data;
    } else {
      showToast(t('toastLoadFailed') + 'catalog (' + catRes.status + ')', 'err');
    }

    if (profRes.ok && profRes.data) {
      state.profiles = profRes.data.profiles || [];
      state.activeProfileId = profRes.data.activeProfileId || null;
      state.corruptedFiles = profRes.data.corruptedFiles || [];
    } else {
      showToast(t('toastLoadFailed') + 'profiles (' + profRes.status + ')', 'err');
    }

    if (sessRes.ok && sessRes.data) {
      state.session = sessRes.data.session || null;
      state.history = Array.isArray(sessRes.data.history) ? sessRes.data.history : [];
      if (state.session && state.session.lastResult) {
        state.currentResult = state.session.lastResult;
      } else if (state.history.length) {
        state.currentResult = state.history[state.history.length - 1];
      }
    }

    renderCorruptedBanner();
    renderScenarioControls();

    const initial = state.profiles.find(p => p.id === state.activeProfileId) || state.profiles[0] || null;
    if (initial) {
      loadProfileIntoEditor(initial, false);
    } else {
      loadProfileIntoEditor(createBlankDraft(), true);
    }

    renderSimulationPanel();
    renderCompareSelectors();
  }

  init();
})();
</script>
</body>
</html>
""";
}
