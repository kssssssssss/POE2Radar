namespace POE2Radar.Overlay.Web;

public static class DashboardHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8"><title>雷达控制台</title>
<style>
*{box-sizing:border-box;margin:0;padding:0}
body{background:#1a1a24;color:#e0e0e0;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;padding:16px;max-width:1180px;margin:0 auto}
.topbar{display:flex;align-items:center;justify-content:space-between;margin-bottom:8px}
h1{font-size:18px;color:#78b4ff;margin:0}
.lang-btn{padding:4px 12px;background:#2a3a5a;border:1px solid #5577aa;color:#cfe4ff;border-radius:5px;cursor:pointer;font-size:12px}
.lang-btn:hover{background:#3a4f7a}
h2{font-size:14px;color:#78b4ff;margin:12px 0 6px}
.status{background:#252530;padding:8px 12px;border-radius:6px;margin-bottom:12px;font-size:13px;color:#aaa}
.status span{color:#fff}
.telemetry-bar{background:#212332;border:1px solid #32374d;border-radius:6px;padding:7px 12px;margin:-6px 0 12px;display:flex;align-items:center;gap:12px;flex-wrap:wrap;font-size:12px;color:#c8d4e8}
.tel-group{display:flex;align-items:center;gap:6px;flex-wrap:wrap}
.tel-lbl{color:#8a99b5;font-size:11px}
.tel-val{color:#eef4ff;font-weight:bold;font-family:Consolas,'Cascadia Code',monospace}
.tel-xp-wrap{display:flex;align-items:center;gap:7px}
.tel-xp-track{width:96px;height:8px;background:#141622;border:1px solid #38405a;border-radius:4px;overflow:hidden;flex-shrink:0}
.tel-xp-fill{height:100%;width:0%;background:linear-gradient(90deg,#3b82f6,#38bdf8);transition:width 0.25s ease}
.tel-sep{color:#3c435c}
.tel-dead{color:#ff7b86}
.tel-ok{color:#7ee8a8}
.tel-reset{margin-left:auto;padding:2px 9px;background:#2f3448;border:1px solid #495272;color:#b8c9e6;border-radius:4px;cursor:pointer;font-size:11px}
.tel-reset:hover{background:#404866;color:#fff}
.tabs{display:flex;gap:4px;margin-bottom:8px;flex-wrap:wrap}
.tab{padding:6px 16px;background:#252530;border:none;color:#aaa;cursor:pointer;border-radius:6px 6px 0 0;font-size:13px}
.tab.active{background:#2a2a3a;color:#78b4ff}
.panel{display:none;background:#2a2a3a;border-radius:0 6px 6px 6px;padding:12px}
.panel.active{display:block}
input[type=text]{background:#1e1e28;border:1px solid #444;color:#fff;padding:4px 8px;border-radius:4px;font-size:13px}
input[type=color]{width:36px;height:24px;border:1px solid #555;background:#1e1e28;cursor:pointer;vertical-align:middle;border-radius:3px}
input[type=number]{background:#1e1e28;border:1px solid #444;color:#fff;padding:4px 8px;border-radius:4px;width:80px;font-size:13px}
input[type=range]{width:150px;vertical-align:middle}
.search{margin-bottom:8px;display:flex;gap:8px;align-items:center}
.search input[type=text]{width:250px}
.filter-btns{display:flex;gap:4px;flex-wrap:wrap;margin-bottom:8px}
.filter-btn{padding:3px 10px;background:#333;border:1px solid #555;color:#ccc;cursor:pointer;border-radius:4px;font-size:12px}
.filter-btn.active{background:#3a5080;border-color:#78b4ff;color:#fff}
table{width:100%;border-collapse:collapse;font-size:12px}
th{text-align:left;padding:4px 8px;background:#1e1e28;color:#78b4ff;position:sticky;top:0}
td{padding:4px 8px;border-bottom:1px solid #333}
tr:hover{background:#333}
tr.watched{background:#2a3a2a}
.scrollbox{max-height:450px;overflow-y:auto}
.btn{padding:3px 10px;border:none;border-radius:4px;cursor:pointer;font-size:12px}
.btn-add{background:#2a5a2a;color:#8f8}.btn-add:hover{background:#3a7a3a}
.btn-rm{background:#5a2a2a;color:#f88}.btn-rm:hover{background:#7a3a3a}
.btn-save{background:#3a5080;color:#9cf;padding:6px 20px;font-size:13px}.btn-save:hover{background:#4a60a0}
.watched-item{display:flex;align-items:center;gap:8px;padding:6px 8px;background:#252530;border-radius:4px;margin-bottom:4px}
.watched-item .pattern{flex:1;font-family:monospace;font-size:11px;color:#999;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.watched-item .label{color:#afc;font-size:13px;font-weight:bold;min-width:100px}
.watched-item .swatch{width:20px;height:20px;border-radius:3px;border:1px solid #555;flex-shrink:0}
.add-form{display:flex;gap:6px;align-items:center;padding:8px;background:#252530;border-radius:6px;margin-bottom:8px;flex-wrap:wrap}
.meta-short{max-width:300px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;font-family:monospace;font-size:11px}
.cat{padding:2px 6px;border-radius:3px;font-size:11px;font-weight:bold}
.cat-Monster{background:#4a2020;color:#f55}.cat-Player{background:#1a3a4a;color:#5cf}
.cat-Npc{background:#4a4a10;color:#fd5}.cat-Chest{background:#4a3010;color:#f90}
.cat-Transition{background:#1a4a2a;color:#6f9}.cat-Other{background:#333;color:#aaa}
.rarity-Magic{color:#79a8ff}.rarity-Rare{color:#ffd926}.rarity-Unique{color:#ff7300}
.auto-refresh{font-size:12px;color:#666;margin-left:auto}
.db-path{font-family:monospace;font-size:11px;color:#bbb}
.db-cat{color:#78b4ff;font-size:11px}
.count{background:#333;padding:2px 6px;border-radius:10px;font-size:11px;color:#aaa;margin-left:4px}
.setting-row{display:flex;align-items:center;gap:10px;margin-bottom:6px;min-height:28px}
.setting-row label{width:200px;font-size:13px;color:#ccc;flex-shrink:0}
.setting-row .val{font-size:12px;color:#78b4ff;width:50px;text-align:right}
.section{background:#252530;border-radius:6px;padding:10px 14px;margin-bottom:10px}
.section h3{font-size:13px;color:#78b4ff;margin-bottom:8px}
.saved{color:#5f5;font-size:12px;opacity:0;transition:opacity 0.3s}
.saved.show{opacity:1}
.script-layout{display:flex;gap:12px;align-items:flex-start}
.script-sidebar{width:210px;flex-shrink:0;background:#22222e;border-radius:6px;padding:8px}
.script-item{padding:6px 8px;border-radius:4px;cursor:pointer;margin-bottom:4px;background:#2a2a38;border-left:3px solid transparent}
.script-item:hover{background:#343448}
.script-item.active{background:#304060;border-left-color:#78b4ff}
.script-item .sname{font-size:12px;font-weight:bold;color:#e8f0ff;word-break:break-all}
.script-item .sdesc{font-size:10px;color:#889;margin-top:2px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.script-main{flex:1;min-width:0}
.ide-wrap{display:flex;border:1px solid #444;border-radius:6px;background:#12121a;overflow:hidden;height:360px;position:relative}
.ide-gutter{width:48px;background:#181822;border-right:1px solid #2e2e3e;color:#667;font-family:Consolas,'Cascadia Code',monospace;font-size:12px;line-height:20px;padding:8px 0;overflow:hidden;user-select:none;flex-shrink:0}
.ide-ln{height:20px;padding:0 6px 0 4px;display:flex;align-items:center;justify-content:space-between;cursor:pointer}
.ide-ln:hover{background:#252536;color:#aac}
.ide-ln.bp .bp-dot{background:#f44;box-shadow:0 0 4px #f44}
.ide-ln.cur{background:#4a3d14;color:#ffea80;font-weight:bold}
.ide-ln.err{background:#551c1c;color:#ff8888;font-weight:bold}
.bp-dot{width:8px;height:8px;border-radius:50%;display:inline-block;background:transparent}
.ide-code-box{position:relative;flex:1;overflow:hidden}
.ide-highlight,.ide-textarea{position:absolute;inset:0;margin:0;padding:8px 10px;font-family:Consolas,'Cascadia Code',monospace;font-size:12px;line-height:20px;tab-size:2;white-space:pre;overflow:auto;border:none;outline:none;width:100%;height:100%}
.ide-highlight{pointer-events:none;color:#d8e4f8;z-index:1}
.ide-textarea{background:transparent;color:transparent;caret-color:#fff;resize:none;z-index:2}
.ide-textarea::selection{background:rgba(90,140,255,0.35)}
.tok-com{color:#6a9955}.tok-str{color:#ce9178}.tok-kw{color:#c586c0;font-weight:bold}.tok-api{color:#4ec9b0;font-weight:bold}.tok-num{color:#b5cea8}.tok-dbg{background:#5a2222;color:#ff9999;border-radius:2px;padding:0 2px}
.hl-line-cur{display:inline-block;min-width:100%;background:rgba(255,210,60,0.16)}
.hl-line-err{display:inline-block;min-width:100%;background:rgba(255,60,60,0.20)}
.ide-statusbar{display:flex;gap:14px;align-items:center;background:#181822;border:1px solid #333;border-top:none;border-radius:0 0 6px 6px;padding:3px 10px;font-size:11px;color:#889;margin-bottom:8px}
.snippet-bar{display:flex;gap:4px;flex-wrap:wrap;align-items:center;margin-bottom:6px;padding:6px 8px;background:#20202c;border-radius:6px;font-size:11px}
.snippet-bar .btn{padding:2px 8px;font-size:11px;background:#2c3246;color:#bcd}
.snippet-bar .btn:hover{background:#3c4666;color:#fff}
.dbg-grid{display:grid;grid-template-columns:1fr 1fr;gap:10px;margin-top:8px}
.dbg-card{background:#181822;border:1px solid #333;border-radius:6px;padding:8px}
.dbg-card h4{font-size:12px;color:#78b4ff;margin-bottom:6px;display:flex;align-items:center;justify-content:space-between}
.script-logs{height:150px;overflow-y:auto;background:#121218;border:1px solid #2a2a38;border-radius:4px;padding:6px;font-family:Consolas,monospace;font-size:11px;color:#bcd;white-space:pre-wrap}
.repl-out{height:110px;overflow-y:auto;background:#121218;border:1px solid #2a2a38;border-radius:4px;padding:6px;font-family:Consolas,monospace;font-size:11px;color:#9fd;white-space:pre-wrap;margin-bottom:6px}
.script-badge{display:inline-block;padding:2px 8px;border-radius:10px;font-size:11px;font-weight:bold}
.input-exec-bar{background:#1d2230;border:1px solid #354563;border-left:4px solid #56b4ff;border-radius:6px;padding:8px 10px;margin-bottom:10px}
.input-exec-row{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
.input-cap-badges{display:flex;gap:5px;align-items:center;flex-wrap:wrap}
.input-exec-hint{margin-top:6px;font-size:11px;color:#9cb2cc;line-height:1.45}
.input-exec-hint code{background:#121520;color:#9fe8ff;padding:1px 5px;border-radius:3px;font-family:Consolas,'Cascadia Code',monospace}
.badge-run{background:#1f5a2e;color:#7f9}
.badge-dry{background:#5a481a;color:#fd6}
.badge-pause{background:#664400;color:#ffdd55}
.badge-stop{background:#3a3a48;color:#aaa}
.btn-dbg{background:#4a3a70;color:#dcf}.btn-dbg:hover{background:#5e4a8c}
.btn-step{background:#2d4a66;color:#9df}.btn-step:hover{background:#3b6085}
.btn-step:disabled{opacity:0.4;cursor:not-allowed}
.build-banner{display:inline-flex;align-items:center;gap:6px;padding:3px 10px;border-radius:12px;background:#1c3528;border:1px solid #356e50;color:#8fe8b0;font-size:11px;font-weight:bold}
.build-toolbar{background:#22222e;border:1px solid #343448;border-radius:6px;padding:10px;margin-bottom:10px;display:flex;flex-direction:column;gap:8px}
.build-row{display:flex;gap:6px;align-items:center;flex-wrap:wrap}
.build-grid{display:grid;grid-template-columns:430px 1fr;gap:12px;align-items:start}
@media(max-width:980px){.build-grid{grid-template-columns:1fr}}
.build-card{background:#22222e;border:1px solid #343448;border-radius:6px;padding:10px 12px;margin-bottom:10px}
.build-card h3{font-size:13px;color:#78b4ff;margin-bottom:8px;display:flex;align-items:center;justify-content:space-between;gap:6px;flex-wrap:wrap}
.build-card h4{font-size:12px;color:#9cc4ff;margin:8px 0 5px;display:flex;align-items:center;justify-content:space-between}
.build-form{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:6px 10px}
.build-form-3{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:6px 8px}
.build-field{display:flex;flex-direction:column;gap:2px}
.build-field label{font-size:11px;color:#9aa}
.build-field input,.build-field select{width:100%;background:#181822;border:1px solid #445;color:#eee;padding:4px 6px;border-radius:4px;font-size:12px}
.build-select{background:#181822;border:1px solid #445;color:#eee;padding:4px 8px;border-radius:4px;font-size:12px}
.build-stat-grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(112px,1fr));gap:6px}
.bstat{background:#181822;border:1px solid #2e2e40;border-radius:5px;padding:6px 8px}
.bstat .blbl{font-size:10px;color:#889;margin-bottom:2px}
.bstat .bval{font-size:13px;font-weight:bold;color:#e8f0ff}
.b-badge{display:inline-block;padding:1px 7px;border-radius:10px;font-size:11px;font-weight:bold;white-space:nowrap}
.b-ok{background:#1d4d2f;color:#7ff0a4;border:1px solid #2f7a4b}
.b-warn{background:#4d3c16;color:#ffd266;border:1px solid #8a6a24}
.b-err{background:#521f24;color:#ff8f96;border:1px solid #8f353d}
.b-info{background:#1f3858;color:#8ec8ff;border:1px solid #396294}
.b-muted{background:#303040;color:#aab;border:1px solid #48485c}
.build-node-list{display:flex;flex-wrap:wrap;gap:5px;max-height:190px;overflow-y:auto;padding:2px}
.pnode{padding:3px 7px;border-radius:4px;font-size:11px;cursor:pointer;border:1px solid #445;background:#1a1a26;color:#ccd;display:inline-flex;align-items:center;gap:4px;user-select:none;transition:border-color 0.15s,background 0.15s}
.pnode:hover{border-color:#78b4ff;background:#262a3e}
.pnode.alloc{background:#1c422c;border-color:#44aa6e;color:#d6ffe4}
.pnode.pending-add{background:#1e3a60;border-color:#78b4ff;color:#dff0ff;box-shadow:0 0 0 1px #78b4ff inset}
.pnode.pending-rm{background:#522026;border-color:#ff7780;color:#ffd8db;text-decoration:line-through}
.pnode.rec{border-style:dashed;border-color:#e8b948}
.pnode .pk{font-size:9px;padding:0 4px;border-radius:3px;background:rgba(255,255,255,0.09);color:#aac}
.build-sim-box{margin-top:8px;background:#161620;border:1px solid #35354a;border-radius:6px;padding:8px;font-size:12px}
.build-skill-cols{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px}
@media(max-width:760px){.build-skill-cols{grid-template-columns:1fr}}
.build-skill-col{background:#181822;border:1px solid #2e2e40;border-radius:5px;padding:8px}
.build-skill-col h4{margin:0 0 6px;font-size:12px}
.bskill-item{background:#222230;border:1px solid #323246;border-radius:4px;padding:6px 7px;margin-bottom:5px;font-size:11px}
.bskill-item .bsk-name{font-weight:bold;color:#e8f0ff;display:flex;align-items:center;justify-content:space-between;gap:4px}
.bskill-item .bsk-sub{color:#9ab;margin-top:3px;line-height:1.4}
.bdiff-list{list-style:none;padding:0;margin:4px 0;font-size:12px;line-height:1.5}
.bdiff-list li{padding:3px 6px;background:#181822;border-radius:4px;margin-bottom:3px;border-left:2px solid #4a6a9a}
.bdiff-list.warn li{border-left-color:#e5a93c;color:#ffe2a8}
.bdiff-list.err li{border-left-color:#e55c65;color:#ffb8bd}
.bdiff-list.ok li{border-left-color:#4ec97b;color:#c8f7d9}
.bchip{display:inline-block;padding:1px 6px;margin:2px 3px 2px 0;border-radius:3px;font-size:11px;background:#262c3e;color:#cfe2ff;border:1px solid #3a4664}
.bchip.add{background:#1b3e2b;color:#a8f5c4;border-color:#2e6f4c}
.bchip.rm{background:#4a2024;color:#ffb0b6;border-color:#7d333a}
.bchip.gold{background:#3d3218;color:#ffe08a;border-color:#735d28}
.build-import-box{background:#181822;border:1px solid #445577;border-radius:6px;padding:8px;margin-top:4px}
.build-import-box textarea{width:100%;height:110px;background:#111118;color:#cde;border:1px solid #38384c;border-radius:4px;padding:6px;font-family:Consolas,monospace;font-size:11px;resize:vertical}
.build-gear-strip{display:flex;flex-wrap:wrap;gap:4px;margin-top:6px}
.bgear-pill{padding:2px 7px;border-radius:4px;background:#181822;border:1px solid #343448;color:#bcd;font-size:11px;cursor:pointer}
.bgear-pill:hover{border-color:#78b4ff;color:#fff}
input[type=password]{background:#1e1e28;border:1px solid #444;color:#fff;padding:4px 8px;border-radius:4px;font-size:13px}
.al-banner{background:#1b2838;border:1px solid #3c628f;border-left:4px solid #78b4ff;border-radius:6px;padding:10px 12px;margin-bottom:12px;font-size:12px;line-height:1.55;color:#cfe2ff}
.al-banner strong{color:#8ec8ff;display:block;margin-bottom:2px;font-size:13px}
.al-grid{display:grid;grid-template-columns:minmax(0,1.15fr) minmax(0,0.85fr);gap:12px;align-items:start}
@media(max-width:920px){.al-grid{grid-template-columns:1fr}}
.al-field{display:flex;flex-direction:column;gap:3px;margin-bottom:8px}
.al-field label{font-size:11px;color:#aab;display:flex;align-items:center;justify-content:space-between;gap:6px}
.al-field input[type=text],.al-field input[type=password],.al-field input[type=number]{width:100%;background:#181822;border:1px solid #445;color:#eee;padding:5px 8px;border-radius:4px;font-size:12px}
.al-field input:focus{outline:none;border-color:#78b4ff}
.al-inline{display:flex;gap:6px;align-items:center}
.al-inline input{flex:1;min-width:0}
.al-row-2{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:8px}
.al-row-3{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:6px 8px}
.al-checks{display:flex;flex-direction:column;gap:6px;margin:8px 0;padding:8px 10px;background:#1a1a26;border:1px solid #2f2f44;border-radius:5px;font-size:12px;color:#d6e0f0}
.al-checks label{display:flex;align-items:center;gap:8px;cursor:pointer}
.al-details{margin-top:8px;background:#1a1a26;border:1px solid #323248;border-radius:6px;padding:8px 10px}
.al-details summary{cursor:pointer;color:#8ec8ff;font-size:12px;font-weight:bold;user-select:none}
.al-details h4{font-size:11px;color:#9cc4ff;margin:8px 0 5px}
.al-progress-track{width:100%;height:12px;background:#14141e;border:1px solid #343448;border-radius:6px;overflow:hidden;margin:6px 0}
.al-progress-fill{height:100%;width:0%;background:linear-gradient(90deg,#3a6fb8,#56c28b);transition:width 0.25s ease}
.al-progress-fill.dry{background:linear-gradient(90deg,#9b7822,#e2bd4a)}
.al-progress-fill.err{background:linear-gradient(90deg,#8f2c34,#e25862)}
.al-step-box{background:#181822;border:1px solid #2e2e42;border-radius:5px;padding:8px 10px;font-size:12px;color:#dce8ff;min-height:36px;margin-bottom:8px;line-height:1.45}
.al-err-box{background:#3a191e;border:1px solid #8f353d;border-radius:5px;padding:8px 10px;font-size:12px;color:#ffb4ba;margin-bottom:8px;word-break:break-word}
.al-logs{height:270px;overflow-y:auto;background:#121218;border:1px solid #2a2a38;border-radius:5px;padding:8px;font-family:Consolas,'Cascadia Code',monospace;font-size:11px;line-height:1.45;color:#bcd;white-space:pre-wrap;word-break:break-word}
.al-hint{font-size:11px;color:#8a99ad;margin-top:3px}
.al-btn-dry{background:#5a481a;color:#ffe07d;padding:6px 12px;font-size:12px;font-weight:bold}.al-btn-dry:hover{background:#735c22}
.al-btn-start{background:#1f5a32;color:#8ff5ab;padding:6px 14px;font-size:12px;font-weight:bold}.al-btn-start:hover{background:#297542}
.al-btn-stop{background:#5a2429;color:#ff9aa2;padding:6px 12px;font-size:12px;font-weight:bold}.al-btn-stop:hover{background:#7a3037}
.al-btn-dry:disabled,.al-btn-start:disabled,.al-btn-stop:disabled{opacity:0.45;cursor:not-allowed}
.al-win-banner{background:linear-gradient(135deg,#33260e,#241b0b);border:2px solid #e5a93c;border-left:5px solid #ffd24d;border-radius:7px;padding:12px 14px;margin-bottom:12px;color:#fff0cc;box-shadow:0 0 14px rgba(229,169,60,0.18)}
.al-win-hdr{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;margin-bottom:6px}
.al-win-title{color:#ffd86b;font-size:14px;font-weight:bold;letter-spacing:0.2px}
.al-win-badge{display:inline-flex;align-items:center;padding:3px 12px;border-radius:14px;background:#593f10;border:1px solid #ffd24d;color:#ffe694;font-size:15px;font-weight:800;font-family:Consolas,'Cascadia Code',monospace;letter-spacing:0.5px}
.al-win-desc{font-size:12px;line-height:1.55;color:#f7e2b2;margin-bottom:9px}
.al-win-desc strong{color:#ffe48a;font-family:Consolas,'Cascadia Code',monospace;font-size:13px}
.al-win-bar{display:flex;align-items:center;gap:8px;flex-wrap:wrap;padding:8px 10px;background:rgba(16,14,10,0.58);border:1px solid #6b5222;border-radius:5px}
.al-win-pill{font-size:12px;padding:3px 10px}
.al-win-actions{display:flex;align-items:center;gap:6px;flex-wrap:wrap;margin-left:auto}
.al-btn-win-check{background:#2a3e5a;color:#c8e8ff;padding:4px 10px;font-size:12px;font-weight:bold}.al-btn-win-check:hover{background:#385278}
.al-btn-win-resize{background:#6b4c12;color:#ffe694;border:1px solid #c9922c;padding:4px 11px;font-size:12px;font-weight:bold}.al-btn-win-resize:hover{background:#855f17}
.al-btn-win-check:disabled,.al-btn-win-resize:disabled{opacity:0.45;cursor:not-allowed}
.al-win-msg{margin-top:6px;font-size:12px;line-height:1.4;padding:5px 8px;border-radius:4px;background:rgba(16,14,10,0.55);border:1px solid #4a3c20}
.al-win-cfg{background:#1b1a24;border:1px solid #4e4228;border-radius:6px;padding:8px 10px;margin:8px 0}
.al-win-cfg-title{font-size:12px;color:#ffd266;font-weight:bold;margin-bottom:6px;display:flex;align-items:center;justify-content:space-between;gap:6px;flex-wrap:wrap}
.al-presets{display:flex;gap:5px;flex-wrap:wrap;margin-top:4px}
.al-preset-btn{padding:2px 8px;background:#272736;border:1px solid #484862;color:#ccd;border-radius:4px;font-size:11px;cursor:pointer}
.al-preset-btn:hover{border-color:#e5a93c;color:#ffe694}
.al-preset-btn.active{background:#4d3c16;border-color:#ffd24d;color:#ffe694;font-weight:bold}
.al-px-preview{margin-top:8px;padding:6px 8px;background:#14141e;border:1px solid #303a52;border-radius:4px;font-family:Consolas,'Cascadia Code',monospace;font-size:11px;color:#9cd4ff;line-height:1.5;word-break:break-word}
.al-calib-card{background:linear-gradient(135deg,#13242c,#161b26);border:1px solid #2d6c7d;border-left:4px solid #44d4c8;border-radius:7px;padding:11px 13px;margin-bottom:12px;color:#d6f1f5}
.al-calib-hdr{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;margin-bottom:5px}
.al-calib-title{color:#6ff2e6;font-size:14px;font-weight:bold;letter-spacing:0.2px}
.al-calib-badge{display:inline-flex;align-items:center;padding:2px 9px;border-radius:12px;background:#193844;border:1px solid #378399;color:#a8eef5;font-size:11px;font-weight:bold}
.al-calib-desc{font-size:12px;line-height:1.5;color:#bde3ea;margin-bottom:8px}
.al-pick-banner{margin-bottom:9px;padding:7px 10px;border-radius:5px;font-size:12px;line-height:1.45;font-weight:bold;display:none}
.al-pick-banner.picking{display:block;background:#35270c;border:1px solid #e5a93c;color:#ffe694}
.al-pick-banner.ok{display:block;background:#153322;border:1px solid #3ca36a;color:#8ff5ab}
.al-pick-banner.info{display:block;background:#162b3e;border:1px solid #3e82bf;color:#b2e2ff}
.al-pick-banner.warn{display:block;background:#312511;border:1px solid #a87b28;color:#ffd266}
.al-pick-banner.err{display:block;background:#3a191e;border:1px solid #a33d47;color:#ffb4ba}
.al-calib-grid{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px}
@media(max-width:980px){.al-calib-grid{grid-template-columns:repeat(2,minmax(0,1fr))}}
@media(max-width:620px){.al-calib-grid{grid-template-columns:1fr}}
.al-calib-item{background:#151a24;border:1px solid #2b3a4c;border-radius:6px;padding:8px 9px;display:flex;flex-direction:column;gap:6px;transition:border-color 0.15s,background 0.15s}
.al-calib-item.picking{border-color:#ffd24d;background:#2b2312;box-shadow:0 0 10px rgba(255,210,77,0.22)}
.al-calib-top{display:flex;align-items:center;justify-content:space-between;gap:6px}
.al-calib-name{font-size:12px;font-weight:bold;color:#e4f2ff;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.al-calib-px{font-family:Consolas,'Cascadia Code',monospace;font-size:11px;color:#8cd8ff;background:#10141c;border:1px solid #2a374a;border-radius:4px;padding:1px 6px;white-space:nowrap}
.al-calib-acts{display:flex;gap:6px;align-items:center}
.al-btn-pick{flex:1;background:#1d4e5e;color:#9ff7ef;border:1px solid #348499;padding:4px 8px;font-size:12px;font-weight:bold}.al-btn-pick:hover{background:#26677b}
.al-btn-test{background:#27344a;color:#cbe0ff;border:1px solid #445a80;padding:4px 9px;font-size:12px;font-weight:bold}.al-btn-test:hover{background:#344766}
.al-btn-pick:disabled,.al-btn-test:disabled{opacity:0.45;cursor:not-allowed}
</style></head><body>
<div class="topbar">
  <h1 data-i18n="title">雷达控制台</h1>
  <button class="lang-btn" id="langToggle" onclick="toggleLang()">EN / 中文</button>
</div>
<div class="status" id="status" data-i18n="connecting">正在连接...</div>
<div class="telemetry-bar" id="telemetryBar" style="display:none">
  <div class="tel-group tel-xp-wrap">
    <span class="tel-lbl" data-i18n="tel_xp">经验</span>
    <span class="tel-val" id="telLv">Lv-</span>
    <div class="tel-xp-track"><div class="tel-xp-fill" id="telXpFill"></div></div>
    <span class="tel-val" id="telXpPct">0.0%</span>
    <span id="telXpMeta" style="color:#9eb5d6"></span>
  </div>
  <span class="tel-sep">|</span>
  <div class="tel-group">
    <span class="tel-lbl" data-i18n="tel_deaths">死亡</span>
    <span class="tel-val" id="telDeaths">0 / 0</span>
    <span id="telDeathMeta" style="color:#9aa"></span>
  </div>
  <span class="tel-sep">|</span>
  <div class="tel-group">
    <span class="tel-lbl" data-i18n="tel_online">在线</span>
    <span class="tel-val" id="telOnline">00:00:00</span>
    <span id="telOnlineMeta" style="color:#9eb5d6"></span>
  </div>
  <button class="tel-reset" id="telResetBtn" data-i18n="tel_reset" onclick="resetTelemetrySession()">重置本次</button>
</div>

<div class="tabs">
  <button class="tab active" data-tab="entities" data-i18n="tab_entities" onclick="showTab('entities')">实时实体</button>
  <button class="tab" data-tab="watched" data-i18n="tab_watched" onclick="showTab('watched')">关注列表</button>
  <button class="tab" data-tab="database" data-i18n="tab_database" onclick="showTab('database')">实体数据库</button>
  <button class="tab" data-tab="settings" data-i18n="tab_settings" onclick="showTab('settings')">雷达设置</button>
  <button class="tab" data-tab="rules" data-i18n="tab_rules" onclick="showTab('rules')">自动技能</button>
  <button class="tab" data-tab="scripts" data-i18n="tab_scripts" onclick="showTab('scripts')" style="color:#7f9">脚本模式</button>
  <button class="tab" data-tab="pathing" data-i18n="tab_pathing" onclick="showTab('pathing')">自动寻路</button>
  <button class="tab" data-tab="minimap" data-i18n="tab_minimap" onclick="showTab('minimap')">小地图</button>
  <button class="tab" data-tab="landmarks" data-i18n="tab_landmarks" onclick="showTab('landmarks')">地形地标</button>
  <button class="tab" data-tab="gamedata" data-i18n="tab_gamedata" onclick="showTab('gamedata')">游戏数据</button>
  <button class="tab" data-tab="hidden" data-i18n="tab_hidden" onclick="showTab('hidden')">隐藏规则</button>
  <button class="tab" data-tab="keybinds" data-i18n="tab_keybinds" onclick="showTab('keybinds')">快捷键</button>
  <button class="tab" data-tab="devtest" data-i18n="tab_devtest" onclick="showTab('devtest')" style="color:#f88">实验功能</button>
  <button class="tab" data-tab="inspector" data-i18n="tab_inspector" onclick="showTab('inspector')">实体检查器</button>
  <button class="tab" data-tab="build" data-i18n="tab_build" onclick="showTab('build')" style="color:#ffd966">构筑引擎</button>
  <button class="tab" data-tab="autologin" data-i18n="tab_autologin" onclick="showTab('autologin')" style="color:#8cf">🔑 自动登录</button>
  <a class="tab" href="/passive-tree" target="_blank" style="text-decoration:none;color:#edc58a" data-i18n="tab_passive_tree">🌳 天赋树模拟器 ↗</a>
  <a class="tab" href="/modes" target="_blank" style="text-decoration:none;color:#8de6c5" data-i18n="tab_modes_runs">🧭 模式与方案 ↗</a>
  <a class="tab" href="/combat" target="_blank" style="text-decoration:none;color:#ff9e7d" data-i18n="tab_combat_module">⚔ 战斗模块 ↗</a>
  <a class="tab" href="/boss-lab" target="_blank" style="text-decoration:none;color:#ffd166">🏟 模拟Boss房 ↗</a>
</div>

<!-- LIVE ENTITIES -->
<div class="panel active" id="tab-entities">
  <div class="search">
    <input type="text" id="search" data-i18n-ph="ph_search_meta" placeholder="搜索元数据路径..." oninput="filterEntities()">
    <label><input type="checkbox" id="aliveOnly" onchange="refresh()"> <span data-i18n="alive_only">仅存活</span></label>
    <span class="auto-refresh" data-i18n="auto_refresh">每 2 秒自动刷新</span>
  </div>
  <div class="filter-btns" id="catFilters"></div>
  <div class="scrollbox"><table><thead>
    <tr><th data-i18n="col_cat">分类</th><th data-i18n="col_rarity">稀有度</th><th data-i18n="col_meta">元数据路径</th><th data-i18n="col_hp">生命</th><th data-i18n="col_dist">距离</th><th></th></tr>
  </thead><tbody id="entityBody"></tbody></table></div>
</div>

<!-- WATCHED -->
<div class="panel" id="tab-watched">
  <h2 data-i18n="add_custom_watch">添加自定义关注</h2>
  <div class="add-form">
    <input type="text" id="addPattern" data-i18n-ph="ph_meta_pattern" placeholder="元数据匹配关键词" style="width:220px">
    <input type="text" id="addLabel" data-i18n-ph="ph_radar_nick" placeholder="雷达显示名称" style="width:130px">
    <input type="color" id="addColor" value="#ff5555">
    <button class="btn btn-add" data-i18n="btn_add" onclick="addWatched()">添加</button>
  </div>
  <p style="font-size:11px;color:#666;margin-bottom:8px" data-i18n="watch_hint">自定义名称将直接显示在雷达覆盖层的实体圆点旁。</p>
  <div style="display:flex;gap:8px;margin-bottom:10px;align-items:center">
    <h2 style="margin:0" data-i18n="current_watched">当前关注列表</h2>
    <button class="btn btn-save" data-i18n="btn_export_json" onclick="exportWatched()" style="margin-left:auto">导出 JSON</button>
    <button class="btn btn-add" data-i18n="btn_import_json" onclick="$('importFile').click()">导入 JSON</button>
    <input type="file" id="importFile" accept=".json" style="display:none" onchange="importWatched(this)">
    <span class="saved" id="importMsg" data-i18n="msg_imported">导入成功！</span>
  </div>
  <div id="watchedList"></div>
</div>

<!-- DATABASE -->
<div class="panel" id="tab-database">
  <div class="search">
    <input type="text" id="dbSearch" data-i18n-ph="ph_search_db" placeholder="搜索全部游戏实体..." style="width:350px" oninput="filterDb()">
    <label style="font-size:12px;color:#aaa"><input type="checkbox" id="dbHideJunk" checked onchange="filterDb()"> <span data-i18n="hide_junk">过滤杂项</span></label>
    <span id="dbCount" class="count"></span>
  </div>
  <div class="filter-btns" id="dbCatFilters"></div>
  <div class="scrollbox"><table><thead>
    <tr><th data-i18n="col_category">分类</th><th data-i18n="col_path">路径</th><th></th></tr>
  </thead><tbody id="dbBody"></tbody></table></div>
</div>

<!-- RADAR SETTINGS -->
<div class="panel" id="tab-settings">
  <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:10px">
    <h2 style="margin:0" data-i18n="tab_settings">雷达设置</h2>
    <div><span class="saved" id="savedMsg" data-i18n="msg_saved">已保存！</span> <button class="btn btn-save" data-i18n="btn_save" onclick="saveSettings()">保存</button> <button class="btn" style="background:#2a3a5a;color:#8cf" data-i18n="btn_export" onclick="exportSettings()">导出</button> <button class="btn" style="background:#2a5a3a;color:#8f8" data-i18n="btn_import" onclick="$('importSettingsFile').click()">导入</button><input type="file" id="importSettingsFile" accept=".json" style="display:none" onchange="importSettings(event)"> <button class="btn" style="background:#5a2a2a;color:#f88" data-i18n="btn_reset" onclick="resetSettings()">重置</button></div>
  </div>
  <div id="settingsBody"></div>
</div>

<!-- AUTO-SKILLS -->
<div class="panel" id="tab-rules">
  <div style="display:flex;align-items:center;gap:10px;margin-bottom:10px">
    <h2 style="margin:0" data-i18n="rules_title">自动技能 / 药剂规则</h2>
    <button class="btn btn-save" id="rulesToggle" onclick="toggleRules()">...</button>
    <span style="font-size:11px;color:#888" data-i18n="rules_f8_hint">游戏内按 F8 也可切换总开关</span>
  </div>
  <p style="font-size:12px;color:#aaa;margin-bottom:10px" data-i18n="rules_desc">
    每条规则：当所有已设条件同时满足时自动按下对应按键。每帧检测，冷却时间用于防连发。
  </p>
  <div id="rulesList"></div>
  <div class="section" style="margin-top:10px">
    <h3 data-i18n="add_rule">添加规则</h3>
    <div style="display:flex;gap:6px;flex-wrap:wrap;align-items:center">
      <input type="text" id="ruleAddName" data-i18n-ph="ph_rule_name" placeholder="规则名称" style="width:100px">
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_key">按键:</label>
      <input type="text" id="ruleAddKey" placeholder="Q, 1, R" style="width:55px">
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_cd">冷却(秒):</label>
      <input type="number" id="ruleAddCd" value="2" min="0.1" max="30" step="0.5" style="width:50px">
      <label style="font-size:12px;color:#ccc">HP&lt;</label>
      <input type="number" id="ruleAddHp" placeholder="-" min="0" max="100" style="width:50px">
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_mana_lt">魔力&lt;</label>
      <input type="number" id="ruleAddMana" placeholder="-" min="0" max="100" style="width:50px">
      <label style="font-size:12px;color:#ccc">ES&lt;</label>
      <input type="number" id="ruleAddEs" placeholder="-" min="0" max="100" style="width:50px">
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_enemies_ge">附近敌人&ge;</label>
      <input type="number" id="ruleAddEnemies" placeholder="-" min="0" max="50" style="width:50px">
      <label style="font-size:12px;color:#ccc">Boss:</label>
      <select id="ruleAddBoss" style="width:60px"><option value="">-</option><option value="true" data-i18n="opt_yes">是</option><option value="false" data-i18n="opt_no">否</option></select>
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_wait">延迟(秒):</label>
      <input type="number" id="ruleAddWait" placeholder="-" min="0" max="10" step="0.1" style="width:50px">
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_moving">移动中:</label>
      <select id="ruleAddMoving" style="width:60px"><option value="">-</option><option value="true" data-i18n="opt_yes">是</option><option value="false" data-i18n="opt_no">否</option></select>
      <label style="font-size:12px;color:#ccc" data-i18n="lbl_hold_key">需按住键:</label>
      <input type="text" id="ruleAddHoldKey" placeholder="-" style="width:40px">
      <button class="btn btn-add" data-i18n="btn_add" onclick="addRule()">添加</button>
    </div>
  </div>
</div>

<!-- SCRIPTS -->
<div class="panel" id="tab-scripts">
  <div style="display:flex;align-items:center;gap:10px;margin-bottom:8px;flex-wrap:wrap">
    <h2 style="margin:0" data-i18n="scripts_title">脚本编辑器与调试器 (JavaScript 自动过剧情)</h2>
    <span id="scriptBadge" class="script-badge badge-stop" data-i18n="script_stopped">已停止</span>
    <span id="scriptStepText" style="font-size:12px;color:#9cf"></span>
    <span style="font-size:11px;color:#888;margin-left:auto" data-i18n="script_f6_hint">F6 启停 · 点击行号设断点 · Ctrl+S 保存 · F5 继续 · F10 单步</span>
  </div>
  <!-- Input Execution Mode Control Bar -->
  <div class="input-exec-bar" id="inputExecBar">
    <div class="input-exec-row">
      <strong style="color:#78b4ff;font-size:12px" data-i18n="input_exec_title">⌨ 输入执行模式</strong>
      <select id="inputExecMode" onchange="onInputExecModeChange()" style="background:#181822;color:#eef;border:1px solid #485878;border-radius:4px;padding:3px 8px;font-size:12px;min-width:260px">
        <option value="HybridBackgroundKeys" data-i18n="input_mode_hybrid">混合: 后台按键零占用 + 协作鼠标</option>
        <option value="BackgroundMessage" data-i18n="input_mode_bg">纯后台 PostMessage 零占用</option>
        <option value="ForegroundShared" data-i18n="input_mode_fg">前台协作 + 自动让权</option>
        <option value="RemoteWorker" data-i18n="input_mode_remote">远程隔离会话/虚拟机 0% 键鼠占用</option>
      </select>
      <label style="font-size:12px;color:#cde;display:inline-flex;align-items:center;gap:4px;cursor:pointer">
        <input type="checkbox" id="inputRestoreCursor" checked onchange="applyInputExecutionMode(false)">
        <span data-i18n="input_restore_cursor">点击后还原光标</span>
      </label>
      <label style="font-size:12px;color:#cde;display:inline-flex;align-items:center;gap:4px;cursor:pointer">
        <input type="checkbox" id="inputAutoFocus" onchange="applyInputExecutionMode(false)">
        <span data-i18n="input_auto_focus">启动时自动聚焦</span>
      </label>
      <span class="saved" id="inputExecSaved" data-i18n="msg_saved">已保存！</span>
    </div>
    <div class="input-exec-row" style="margin-top:6px">
      <div class="input-cap-badges" id="inputCapBadges"></div>
      <span id="inputExecSummary" style="font-size:11px;color:#9ab;margin-left:auto"></span>
    </div>
    <div class="input-exec-row" id="inputRemoteRow" style="display:none;margin-top:6px;padding-top:6px;border-top:1px solid #2d3850">
      <label style="font-size:11px;color:#9cc4ff" data-i18n="input_remote_ep">远程 Worker 地址:</label>
      <input type="text" id="inputRemoteEndpoint" value="http://127.0.0.1:7788" placeholder="http://127.0.0.1:7788" style="width:220px;font-size:12px">
      <label style="font-size:11px;color:#9cc4ff" data-i18n="input_remote_token">Token:</label>
      <input type="password" id="inputRemoteToken" data-i18n-ph="ph_remote_token" placeholder="可选 (X-Worker-Token)" style="width:160px;font-size:12px" autocomplete="off">
      <button class="btn btn-save" style="padding:3px 12px;font-size:11px" data-i18n="btn_apply_test" onclick="applyInputExecutionMode(true)">应用并检测</button>
      <span id="inputRemoteHealth" class="b-badge b-muted">-</span>
    </div>
    <div class="input-exec-hint" data-i18n="input_exec_hint">
      实测 PoE2 行为：纯后台 PostMessage 支持后台键盘快捷键（不抢焦点）；后台世界鼠标点击受游戏客户端限制。如需 0% 宿主机物理键鼠占用，请在虚拟机 (Hyper-V/VMware) 或独立桌面会话运行 <code>Overlay.exe --input-worker --port 7788</code> 并切换至「远程隔离会话」。
    </div>
  </div>
  <div class="script-layout">
    <div class="script-sidebar">
      <div style="display:flex;gap:6px;margin-bottom:8px">
        <button class="btn btn-add" style="flex:1" data-i18n="btn_new_script" onclick="newScript()">+ 新建</button>
        <button class="btn btn-rm" data-i18n="btn_del_script" onclick="deleteCurrentScript()">删除</button>
      </div>
      <div id="scriptList" style="max-height:240px;overflow-y:auto"></div>
      <div style="margin-top:10px;padding-top:8px;border-top:1px solid #333;font-size:11px">
        <div style="color:#78b4ff;font-weight:bold;margin-bottom:6px" data-i18n="live_picker_title">实时游戏数据拾取</div>
        <div id="pickerInfo" style="color:#9ab;margin-bottom:6px;line-height:1.4">-</div>
        <div style="display:flex;flex-direction:column;gap:4px">
          <button class="btn" style="background:#2a3a52;color:#aef;text-align:left" data-i18n="pick_area" onclick="insertLiveArea()">+ 插入当前区域判断</button>
          <button class="btn" style="background:#2a3a52;color:#aef;text-align:left" data-i18n="pick_pos" onclick="insertLivePos()">+ 插入当前坐标寻路</button>
          <select id="pickerEntity" style="background:#181822;color:#ddd;border:1px solid #444;border-radius:4px;padding:3px;font-size:11px"></select>
          <button class="btn" style="background:#2a4a3a;color:#9f9;text-align:left" data-i18n="pick_interact" onclick="insertSelectedEntity()">+ 插入选中实体交互</button>
        </div>
      </div>
    </div>
    <div class="script-main">
      <!-- Primary toolbar -->
      <div style="display:flex;gap:5px;align-items:center;margin-bottom:6px;flex-wrap:wrap">
        <input type="text" id="scriptName" data-i18n-ph="ph_script_name" placeholder="脚本名 (如 act1_quest.js)" style="width:170px">
        <button class="btn btn-save" data-i18n="btn_save" onclick="saveCurrentScript()">保存</button>
        <button class="btn" style="background:#2b3e4f;color:#9df" data-i18n="btn_validate" onclick="validateCurrentScript()">✓ 语法检查</button>
        <button class="btn btn-add" data-i18n="btn_run_script" onclick="runCurrentScript(false,false)">▶ 运行</button>
        <button class="btn" style="background:#5a4a1a;color:#fd6" data-i18n="btn_dry_run" onclick="runCurrentScript(true,false)">🧪 模拟运行</button>
        <button class="btn btn-dbg" data-i18n="btn_debug_run" onclick="runCurrentScript($('dbgDryCheck').checked,true)">🐞 调试运行</button>
        <button class="btn btn-rm" data-i18n="btn_stop_script" onclick="stopScript()">■ 停止</button>
        <span class="saved" id="scriptSavedMsg" data-i18n="msg_saved">已保存！</span>
      </div>
      <!-- Debugger step controls -->
      <div style="display:flex;gap:6px;align-items:center;margin-bottom:6px;padding:5px 8px;background:#1f1f2c;border-radius:6px;flex-wrap:wrap;font-size:11px">
        <label style="color:#ccc"><input type="checkbox" id="dbgDryCheck" checked> <span data-i18n="dbg_dry_opt">调试时模拟输入(安全)</span></label>
        <label style="color:#ccc"><input type="checkbox" id="dbgPauseEntry"> <span data-i18n="dbg_pause_entry">首行暂停</span></label>
        <span style="color:#445">|</span>
        <button class="btn btn-step" id="btnDbgPause" onclick="dbgAction('pause')" disabled>⏸ <span data-i18n="dbg_pause">暂停</span></button>
        <button class="btn btn-step" id="btnDbgCont" onclick="dbgAction('continue')" disabled>▶ <span data-i18n="dbg_cont">继续</span></button>
        <button class="btn btn-step" id="btnDbgOver" onclick="dbgAction('step-over')" disabled>⤵ <span data-i18n="dbg_over">单步跳过</span></button>
        <button class="btn btn-step" id="btnDbgInto" onclick="dbgAction('step-into')" disabled>↘ <span data-i18n="dbg_into">单步进入</span></button>
        <button class="btn btn-step" id="btnDbgOut" onclick="dbgAction('step-out')" disabled>↗ <span data-i18n="dbg_out">步出</span></button>
        <button class="btn" style="background:#3a2828;color:#f99;margin-left:auto" data-i18n="btn_clear_bp" onclick="clearBreakpoints()">清除断点</button>
      </div>
      <!-- Campaign snippet palette -->
      <div class="snippet-bar">
        <span style="color:#889" data-i18n="snippets_lbl">快捷插入:</span>
        <button class="btn" data-i18n="snip_plan" onclick="insertSnippet('plan')">+ 区域剧情模板</button>
        <button class="btn" data-i18n="snip_combat" onclick="insertSnippet('combat')">+ 清怪</button>
        <button class="btn" data-i18n="snip_landmark" onclick="insertSnippet('landmark')">+ 寻路地标</button>
        <button class="btn" data-i18n="snip_interact" onclick="insertSnippet('interact')">+ 交互过图</button>
        <button class="btn" data-i18n="snip_explore" onclick="insertSnippet('explore')">+ 探索未知</button>
        <button class="btn" data-i18n="snip_wait" onclick="insertSnippet('wait')">+ 等待条件</button>
        <button class="btn" style="color:#f99" onclick="insertSnippet('debugger')">+ debugger;</button>
      </div>
      <!-- Custom syntax-highlighted editor with line-number breakpoint gutter -->
      <div class="ide-wrap">
        <div id="scriptGutter" class="ide-gutter"></div>
        <div class="ide-code-box">
          <pre id="scriptHighlight" class="ide-highlight" aria-hidden="true"></pre>
          <textarea id="scriptEditor" class="ide-textarea" spellcheck="false" autocomplete="off" autocorrect="off" autocapitalize="off"></textarea>
        </div>
      </div>
      <div class="ide-statusbar">
        <span id="ideCursor">Ln 1, Col 1</span>
        <span id="ideBpCount">断点: 0</span>
        <span id="ideSyntaxMsg" style="color:#7f9"></span>
        <span id="scriptErrorText" style="color:#f77;margin-left:auto"></span>
      </div>

      <!-- Debugger workspace: Variables/CallStack + REPL Eval + Logs -->
      <div class="dbg-grid">
        <div class="dbg-card">
          <h4><span data-i18n="dbg_vars_title">局部变量 &amp; 调用栈</span><span id="dbgLineBadge" style="color:#fd6;font-weight:normal"></span></h4>
          <div id="dbgCallStack" style="font-size:11px;color:#9cf;margin-bottom:6px;font-family:Consolas,monospace"></div>
          <div style="max-height:140px;overflow-y:auto">
            <table><thead><tr><th data-i18n="dbg_col_var">变量</th><th data-i18n="dbg_col_type">类型</th><th data-i18n="dbg_col_val">值</th></tr></thead>
            <tbody id="dbgVarsBody"></tbody></table>
          </div>
        </div>
        <div class="dbg-card">
          <h4><span data-i18n="repl_title">交互式调试控制台 (REPL)</span><button class="btn" style="background:#333;color:#ccc;padding:1px 6px;font-size:10px" data-i18n="btn_clear_logs" onclick="$('replOut').textContent=''">清空</button></h4>
          <div id="replOut" class="repl-out"></div>
          <div style="display:flex;gap:4px">
            <input type="text" id="replInput" data-i18n-ph="ph_repl" placeholder="输入表达式按 Enter (如 world.findTransitions() 或暂停时变量名)" style="flex:1;font-family:Consolas,monospace;font-size:11px">
            <button class="btn btn-save" style="padding:3px 10px;font-size:11px" data-i18n="btn_eval" onclick="evalRepl()">求值</button>
          </div>
          <div style="display:flex;gap:4px;flex-wrap:wrap;margin-top:5px">
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('game.areaCode()')">areaCode</button>
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('player.vitals()')">vitals</button>
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('world.findMonsters(80)')">monsters</button>
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('world.findTransitions()')">exits</button>
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('world.landmarks()')">landmarks</button>
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('quest.list()')">quests</button>
            <button class="btn" style="background:#262a3a;color:#9cf;font-size:10px;padding:1px 6px" onclick="quickEval('ui.dialogOptions()')">dialog</button>
          </div>
        </div>
      </div>

      <!-- Strategy Runner & Offline Simulator -->
      <div class="dbg-card" style="margin-top:8px">
        <h4>
          <span data-i18n="strat_title">策略引擎 &amp; 离线模拟</span>
          <span id="stratBadge" class="script-badge badge-stop" data-i18n="script_stopped">已停止</span>
        </h4>
        <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap;font-size:11px">
          <button class="btn btn-add" data-i18n="strat_start" onclick="startStrategy()">▶ 启动策略</button>
          <button class="btn btn-rm" data-i18n="strat_stop" onclick="stopStrategy()">■ 停止策略</button>
          <span id="stratInfo" style="color:#9cf;font-family:Consolas,monospace">-</span>
          <span style="color:#445;margin-left:auto">|</span>
          <label style="color:#aaa" data-i18n="sim_scenario_lbl">场景:</label>
          <select id="simScenario" style="background:#181822;color:#ddd;border:1px solid #444;border-radius:4px;padding:3px 6px;font-size:11px">
            <option value="ClearfellCampaign" data-i18n="sim_sc_clearfell">Clearfell 战役流程</option>
            <option value="MultiPhaseBoss" data-i18n="sim_sc_boss">多阶段 Boss 战</option>
            <option value="NarrowCorridorMaze" data-i18n="sim_sc_maze">窄道迷宫寻路</option>
            <option value="HighDpiTownDialog" data-i18n="sim_sc_dialog">高DPI 城镇对话</option>
          </select>
          <button class="btn" id="btnRunSim" style="background:#3a2f5a;color:#c9f" data-i18n="sim_run_btn" onclick="runOfflineSim()">⚡ 运行离线模拟</button>
        </div>
        <div id="simResult" style="margin-top:5px;font-size:11px;color:#9ab;font-family:Consolas,monospace"></div>
        <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap;margin-top:6px;padding-top:6px;border-top:1px solid #2b2b3d;font-size:11px">
          <label style="color:#cde;display:inline-flex;align-items:center;gap:4px;cursor:pointer">
            <input type="checkbox" id="progPluginEnabled" checked onchange="toggleProgressionPlugin(this.checked)">
            <span data-i18n="prog_plugin_lbl">自动成长插件 (天赋/装备/技能)</span>
          </label>
          <span id="progPluginStatus" style="color:#9cf;font-family:Consolas,monospace">-</span>
        </div>
        <div id="combatAutoPanel" style="margin-top:8px;padding-top:8px;border-top:1px solid #2b2b3d;font-size:11px">
          <div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-bottom:6px">
            <strong style="color:#ffd08a" data-i18n="ca_title">⚙ 战斗引擎可选自动化（勾选即刻生效）</strong>
            <span id="caMeta" style="color:#8ea6c8;font-family:Consolas,monospace"></span>
            <span class="saved" id="caSaved" data-i18n="msg_saved">已保存！</span>
          </div>
          <div style="display:flex;gap:10px;flex-wrap:wrap;margin-bottom:5px;color:#dce5f5">
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_townFullBag" checked onchange="saveCombatAutomation()"><span data-i18n="ca_town_fullbag">满包回城</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_sellTown" checked onchange="saveCombatAutomation()"><span data-i18n="ca_sell_town">回城卖装</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_disenchantTown" checked onchange="saveCombatAutomation()"><span data-i18n="ca_disenchant_town">回城分解蓝/黄装</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_openChests" checked onchange="saveCombatAutomation()"><span data-i18n="ca_open_chests">自动开安全宝箱</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_passives" checked onchange="saveCombatAutomation()"><span data-i18n="ca_passives">自动加天赋</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_equip" checked onchange="saveCombatAutomation()"><span data-i18n="ca_equip">自动换装</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_cutGems" checked onchange="saveCombatAutomation()"><span data-i18n="ca_cut_gems">自动切宝石/绑定</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_consumables" checked onchange="saveCombatAutomation()"><span data-i18n="ca_consumables">自动用属性奖励品</span></label>
          </div>
          <div style="display:flex;gap:10px;flex-wrap:wrap;margin-bottom:6px;color:#cfe2ff">
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootEnabled" checked onchange="saveCombatAutomation()"><b data-i18n="ca_loot_enabled">自动拾取</b></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootQuest" checked onchange="saveCombatAutomation()"><span data-i18n="ca_loot_quest">任务物品</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootCurrency" checked onchange="saveCombatAutomation()"><span data-i18n="ca_loot_currency">通货</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootGems" checked onchange="saveCombatAutomation()"><span data-i18n="ca_loot_gems">宝石</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootGold" checked onchange="saveCombatAutomation()"><span data-i18n="ca_loot_gold">金币</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootEquip" checked onchange="saveCombatAutomation()"><span data-i18n="ca_loot_equip">装备</span></label>
            <label style="display:inline-flex;align-items:center;gap:4px;cursor:pointer"><input type="checkbox" id="ca_lootFlasks" checked onchange="saveCombatAutomation()"><span data-i18n="ca_loot_flasks">药剂/护符</span></label>
          </div>
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <label style="color:#8ff5b0" data-i18n="ca_wl_lbl">白名单:</label>
            <input type="text" id="ca_whitelist" data-i18n-ph="ca_wl_ph" placeholder="逗号分隔，命中强制拾取 (如 崇高石, Divine)" style="flex:1;min-width:170px;font-size:11px" onchange="saveCombatAutomation()">
            <label style="color:#ff9b9b" data-i18n="ca_bl_lbl">黑名单:</label>
            <input type="text" id="ca_blacklist" data-i18n-ph="ca_bl_ph" placeholder="逗号分隔，命中跳过 (如 知識卷軸, Iron Ring)" style="flex:1;min-width:170px;font-size:11px" onchange="saveCombatAutomation()">
            <button class="btn btn-save" style="padding:2px 10px;font-size:11px" data-i18n="ca_save_lists" onclick="saveCombatAutomation()">保存名单</button>
          </div>
        </div>
      </div>

      <div class="dbg-card" style="margin-top:8px">
        <h4><span data-i18n="ops_title">⚡ 底层内存直读与原子操作（零 Ctrl+C 闭环）</span><button class="btn" style="background:#2c3e55;color:#cfe7ff;padding:1px 8px;font-size:11px" data-i18n="ops_refresh" onclick="loadMemOpsState()">刷新内存状态</button></h4>
        <div id="opsSummary" style="font-size:11px;color:#9fc5e8;margin-bottom:6px;line-height:1.5">-</div>
        <div style="display:flex;flex-direction:column;gap:5px;font-size:11px">
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span style="min-width:68px;color:#ffd08a" data-i18n="ops_lbl_skill">更换技能:</span>
            <select id="ops_skillKey" style="width:68px;font-size:11px"><option>Q</option><option>W</option><option>E</option><option>R</option><option>T</option><option>RMB</option><option>MMB</option></select>
            <input type="text" id="ops_skillQuery" data-i18n-ph="ops_skill_ph" placeholder="技能名/别名 (如 Essence Drain, 瘟疫)" style="flex:1;min-width:160px;font-size:11px">
            <button class="btn btn-save" style="padding:2px 10px;font-size:11px" data-i18n="ops_btn_run" onclick="runMemOp('swap-skill')">执行</button>
          </div>
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span style="min-width:68px;color:#8ff5b0" data-i18n="ops_lbl_equip">更换装备:</span>
            <input type="text" id="ops_equipItem" data-i18n-ph="ops_equip_ph" placeholder="背包物品名 (如 邊緣之盔, 中型生命藥劑)" style="flex:1;min-width:150px;font-size:11px">
            <select id="ops_equipSlot" style="width:110px;font-size:11px"><option value="">Auto</option><option>MainHand</option><option>OffHand</option><option>Helm</option><option>BodyArmour</option><option>Gloves</option><option>Boots</option><option>Belt</option><option>Amulet</option><option>Ring1</option><option>Ring2</option><option>LifeFlask</option><option>ManaFlask</option><option>Charm1</option></select>
            <button class="btn btn-save" style="padding:2px 10px;font-size:11px" data-i18n="ops_btn_run" onclick="runMemOp('equip-item')">执行</button>
          </div>
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span style="min-width:68px;color:#78b4ff" data-i18n="ops_lbl_gem">装备/镶嵌:</span>
            <input type="text" id="ops_gemName" data-i18n-ph="ops_gem_ph" placeholder="背包宝石名 (如 瘟疫, 極速苦痛)" style="flex:1;min-width:130px;font-size:11px">
            <input type="text" id="ops_gemTarget" data-i18n-ph="ops_gem_target_ph" placeholder="辅助目标技能 (留空则装主动技能)" style="flex:1;min-width:130px;font-size:11px">
            <button class="btn btn-save" style="padding:2px 10px;font-size:11px" data-i18n="ops_btn_run" onclick="runMemOp('gem')">执行</button>
          </div>
          <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span style="min-width:68px;color:#d8a6ff" data-i18n="ops_lbl_engrave">铭刻宝石:</span>
            <input type="text" id="ops_engraveTarget" data-i18n-ph="ops_engrave_ph" placeholder="目标技能/辅助名 (如 精華吸取, Contagion)" style="flex:1;min-width:150px;font-size:11px">
            <select id="ops_engraveKind" style="width:92px;font-size:11px"><option value="">Auto</option><option value="Skill">Skill</option><option value="Support">Support</option><option value="Spirit">Spirit</option></select>
            <button class="btn btn-save" style="padding:2px 10px;font-size:11px" data-i18n="ops_btn_run" onclick="runMemOp('engrave-gem')">执行</button>
          </div>
          <div id="opsResult" style="font-family:Consolas,monospace;font-size:11px;color:#cfd8e3;background:#161722;padding:4px 6px;border-radius:4px;min-height:18px"></div>
        </div>
      </div>

      <div class="dbg-card" style="margin-top:8px">
        <h4><span data-i18n="script_logs_title">运行日志</span><button class="btn" style="background:#333;color:#ccc;padding:1px 8px;font-size:11px" data-i18n="btn_clear_logs" onclick="clearScriptLogs()">清空</button></h4>
        <div id="scriptLogs" class="script-logs"></div>
      </div>

      <details style="margin-top:8px;background:#22222e;border-radius:6px;padding:8px;font-size:11px;color:#bbb">
        <summary style="cursor:pointer;color:#78b4ff;font-weight:bold" data-i18n="script_api_ref">脚本 API 速查（点击展开）</summary>
        <pre style="margin-top:6px;white-space:pre-wrap;font-family:Consolas,monospace;line-height:1.5">Global / 全局: log(msg) | sleep(ms) | waitUntil(() =&gt; cond, timeoutMs, pollMs) | isRunning() | debugger;
game:     inGame() | isFocused() | areaCode() | areaLevel() | areaHash() | isMapOpen() | windowRect()
          waitInGame(ms) | waitForZoneChange(fromHash, ms) | waitForArea(pattern, ms)
player:   grid() | world() | hpPct() | manaPct() | esPct() | vitals() | name() | level() | experience() | xpPct() | telemetry() | distanceTo(x, y)
          stats() | buffs() | hasBuff(f) | isLifeFlaskActive() | isManaFlaskActive() | hasDangerousAilment() | deployedObjects() | flasks() | skills() | deployedMinions()
world:    entities(filter?) | findNearest(patOrFilter) | findMonsters(maxDist) | findTransitions(pat?)
          findNpcs(pat?) | findQuestNpcs(pat?) | findBosses(maxDist) | findChests(onlyClosed) | landmarks(pat?) | nearestLandmark(pat?) | terrainInfo()
          worldToScreen(wx, wy, wz) | gridToScreen(gx, gy) | entityToScreen(ent)
nav:      findPath(x, y) | stepToward(x, y, opts?) | moveTo(x, y, opts?) | moveToEntity(pat, opts?)
          moveToLandmark(pat, opts?) | findUnexploredPoint(minD, maxD) | exploreNext(opts?)
          interact(pat, { expectZoneChange, arriveDist, retries, combatRadius }) | setHighlight(x, y, label)
combat:   aimAt(ent) | attack(ent, skillKey, holdMs) | clearNearby({ radius, skills, kiteHpPct, timeoutMs })
          setAutoRules(bool) | isAutoRulesEnabled()
input:    tap(key, holdMs) | keyDown(key) | keyUp(key) | moveMouse(sx, sy) | click(sx, sy, btn) | releaseAll()
ui:       isDialogOpen() | dialogTitle() | dialogOptions() | selectDialog(patOrIdx, waitMs?) | closeDialog(force?, waitMs?)
          opsState() | equipItem(c, r, slot?) | equipItemByName(q, slot?) | swapSkill(key, skill, replace?)
          equipSkillGem(c, r) | equipSkillGemByName(q) | socketSupportGem(c, r, target) | socketSupportGemByName(q, target) | engraveGem(c, r, target) | engraveGemByName(target, kind?)
quest:    isAvailable() | list() | active() | find(pat) | has(pat) | isCompleted(pat)
script:   setStep(text) | get(key, def) | set(key, val) | clearState() | isDryRun()</pre>
      </details>
    </div>
  </div>
</div>

<!-- PATHING -->
<div class="panel" id="tab-pathing">
  <p style="font-size:12px;color:#aaa;margin-bottom:10px" data-i18n="pathing_desc">
    雷达会自动向下方已启用目标中<b>最近</b>的实体规划 A* 寻路。游戏内按 <b>F7</b> 手动切换目标，按 <b>Esc</b> 恢复自动最近。
  </p>
  <div class="add-form">
    <input type="text" id="pathAddPattern" data-i18n-ph="ph_meta_pattern" placeholder="元数据匹配关键词" style="width:200px">
    <input type="text" id="pathAddLabel" data-i18n-ph="ph_label" placeholder="显示名称" style="width:120px">
    <button class="btn btn-add" data-i18n="btn_add" onclick="addPathTarget()">添加</button>
    <button class="btn" style="background:#2a4a5a;color:#5cf;margin-left:auto" data-i18n="btn_cycle_next" onclick="cyclePathTarget()">切换下一个 (F7)</button>
  </div>
  <div id="pathingList" style="margin-top:8px"></div>
</div>

<!-- MINIMAP -->
<div class="panel" id="tab-minimap">
  <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:10px">
    <h2 style="margin:0" data-i18n="minimap_title">小地图设置</h2>
    <div><span class="saved" id="mmSavedMsg" data-i18n="msg_saved">已保存！</span> <button class="btn btn-save" data-i18n="btn_save" onclick="saveSettings();$('mmSavedMsg').classList.add('show');setTimeout(()=>$('mmSavedMsg').classList.remove('show'),1500)">保存</button></div>
  </div>
  <div id="minimapSettingsBody"></div>
</div>

<!-- LANDMARKS -->
<div class="panel" id="tab-landmarks">
  <div class="search"><input type="text" id="lmSearch" data-i18n-ph="ph_search_lm" placeholder="搜索地标..." style="width:300px" oninput="filterLandmarks()"></div>
  <div class="scrollbox"><table><thead>
    <tr><th data-i18n="col_name">名称</th><th data-i18n="col_path">路径</th><th data-i18n="col_tiles">瓦片数</th><th data-i18n="col_dist">距离</th><th></th></tr>
  </thead><tbody id="lmBody"></tbody></table></div>
</div>

<!-- DEVTEST -->
<div class="panel" id="tab-devtest">
  <div style="background:#3a1a1a;border:1px solid #f44;border-radius:6px;padding:10px;margin-bottom:12px">
    <h2 style="margin:0;color:#f88" data-i18n="devtest_warn_title">⚠ 实验功能 — 游戏内存写入</h2>
    <p style="color:#faa;font-size:12px;margin:6px 0 0" data-i18n="devtest_warn_desc">这些选项会直接写入游戏实体内存，<b>极有可能导致游戏崩溃</b>——部分组件字节偏移尚未在当前版本完成重新验证，请谨慎使用。</p>
  </div>
  <div id="devtestBody"></div>
  <div style="margin-top:10px"><button class="btn btn-save" data-i18n="btn_save" onclick="saveSettings()">保存</button></div>
</div>

<!-- GAME DATA -->
<div class="panel" id="tab-gamedata">
  <div style="display:flex;gap:8px;margin-bottom:10px">
    <button class="btn btn-save" data-i18n="btn_gd_areas" onclick="loadGdAreas()">世界区域</button>
    <button class="btn btn-save" data-i18n="btn_gd_buffs" onclick="loadGdBuffs()">增益效果</button>
    <button class="btn btn-save" data-i18n="btn_gd_pins" onclick="loadGdPins()">地图标记 (当前区域)</button>
  </div>
  <div class="search"><input type="text" id="gdSearch" data-i18n-ph="ph_search" placeholder="搜索..." style="width:300px" oninput="searchGameData()"></div>
  <div class="scrollbox" id="gdResults" style="font-size:12px"></div>
</div>

<!-- HIDDEN ENTITIES -->
<div class="panel" id="tab-hidden">
  <h2 data-i18n="hidden_title">隐藏实体 / 地标</h2>
  <p style="font-size:12px;color:#aaa;margin-bottom:10px" data-i18n="hidden_desc">
    下方列表中的匹配规则将从雷达覆盖层隐藏。支持通配符 <code>*</code>（任意字符）和 <code>?</code>（单个字符），无通配符时按子串匹配。
  </p>
  <div class="add-form">
    <input type="text" id="hiddenAddPattern" data-i18n-ph="ph_hidden_pat" placeholder="匹配规则 (如 AbyssCrack, *StrongBox)" style="width:280px">
    <button class="btn btn-add" data-i18n="btn_add" onclick="addHidden()">添加</button>
  </div>
  <div style="margin-top:8px" id="hiddenList"></div>
</div>

<!-- KEYBINDS -->
<div class="panel" id="tab-keybinds">
  <h2 data-i18n="keybinds_title">快捷键绑定</h2>
  <p style="font-size:12px;color:#aaa;margin-bottom:10px" data-i18n="keybinds_desc">
    点击按键输入框并按下目标键即可修改，点击<b>保存</b>后立即生效并持久化。
  </p>
  <div id="keybindsBody"></div>
  <div style="margin-top:10px">
    <button class="btn btn-save" data-i18n="btn_save" onclick="saveKeybinds()">保存</button>
    <span class="saved" id="kbSavedMsg" data-i18n="msg_saved">已保存！</span>
  </div>
</div>

<!-- INSPECTOR -->
<div class="panel" id="tab-inspector">
  <div style="display:flex;gap:10px;align-items:center;margin-bottom:10px;flex-wrap:wrap">
    <select id="inspEntity" onchange="inspectEntity()" style="flex:1;min-width:200px;padding:4px;background:#1e1e1e;color:#eee;border:1px solid #555"></select>
    <button data-i18n="btn_refresh" onclick="loadInspectorEntities()" style="padding:4px 12px;cursor:pointer">刷新</button>
    <label style="font-size:12px"><input type="checkbox" id="inspAutoRefresh" checked> <span data-i18n="lbl_auto_refresh">自动刷新</span></label>
    <span style="font-size:12px;color:#888" id="inspStatus"></span>
  </div>
  <div id="inspComponents" style="display:flex;flex-wrap:wrap;gap:4px;margin-bottom:10px"></div>
  <div class="scrollbox" id="inspResults" style="font-size:12px"></div>
</div>

<!-- BUILD ENGINE -->
<div class="panel" id="tab-build">
  <div class="build-toolbar">
    <div class="build-row" style="justify-content:space-between">
      <div class="build-row">
        <h2 style="margin:0" data-i18n="build_title">POE2 构筑引擎</h2>
        <span class="build-banner" data-i18n="build_local_badge">仅作用于本地构筑方案 · 不修改游戏内存</span>
      </div>
      <span id="buildStatusMsg" style="font-size:12px;color:#9cf"></span>
    </div>
    <div class="build-row">
      <label style="font-size:12px;color:#bbb" data-i18n="build_lbl_profile">构筑方案:</label>
      <select id="buildProfileSelect" class="build-select" style="min-width:240px" onchange="onBuildProfileChange()"></select>
      <span id="buildProfileMeta" style="font-size:11px;color:#889"></span>
    </div>
    <div class="build-row">
      <span style="font-size:11px;color:#9aa" data-i18n="build_lbl_presets">预设模拟角色:</span>
      <button class="btn" style="background:#2a3e5a;color:#aee" data-i18n="build_demo_act1" onclick="loadBuildDemo('act1_starter',5,'Clear')">Act 1 开荒 Lv5</button>
      <button class="btn" style="background:#3a3258;color:#d6b8ff" data-i18n="build_demo_act2" onclick="loadBuildDemo('act2_midgame',24,'Boss')">Act 2 首领 Lv24</button>
      <button class="btn" style="background:#26463a;color:#9ff0c8" data-i18n="build_demo_act5" onclick="loadBuildDemo('act5_endgame_prep',56,'Survival')">Act 5 补抗 Lv56</button>
      <button class="btn" style="background:#38384a;color:#ddd" data-i18n="build_demo_generic" onclick="loadBuildDemo('',null,null)">通用模拟角色</button>
      <span style="color:#445">|</span>
      <button class="btn btn-save" style="padding:3px 12px;font-size:12px" data-i18n="build_btn_eval" onclick="evaluateBuild()">重新评估</button>
      <button class="btn btn-add" data-i18n="build_btn_import" onclick="toggleBuildImport()">导入角色或旧助手JSON</button>
      <button class="btn" style="background:#2a4a5a;color:#8df" data-i18n="build_btn_export_plan" onclick="exportBuildPlan()">导出本地方案</button>
      <button class="btn" style="background:#3a4a2a;color:#cf8" data-i18n="build_btn_export_char" onclick="exportBuildCharacter()">导出角色数据</button>
    </div>
    <div id="buildImportBox" class="build-import-box" style="display:none">
      <div class="build-row" style="margin-bottom:6px;justify-content:space-between">
        <span style="font-size:11px;color:#9cf" data-i18n="build_import_hint">支持标准 CharacterState JSON 或旧版 deadeye-plan.json（自动迁移）</span>
        <div class="build-row">
          <button class="btn" style="background:#2a3a5a;color:#aef" data-i18n="build_btn_pick_file" onclick="$('buildImportFile').click()">选择 JSON 文件</button>
          <input type="file" id="buildImportFile" accept=".json" style="display:none" onchange="onBuildImportFile(this)">
        </div>
      </div>
      <textarea id="buildImportText" data-i18n-ph="build_import_ph" placeholder="粘贴 CharacterState 或 deadeye-plan.json 内容..."></textarea>
      <div class="build-row" style="margin-top:6px">
        <button class="btn btn-add" data-i18n="build_btn_confirm_import" onclick="importBuildJson()">确认导入并评估</button>
        <button class="btn btn-rm" data-i18n="build_btn_cancel" onclick="toggleBuildImport(false)">取消</button>
      </div>
    </div>
  </div>

  <div class="build-grid">
    <!-- LEFT COLUMN: Character State + Passive Simulator + Equipment Swap -->
    <div>
      <div class="build-card">
        <h3>
          <span data-i18n="build_char_title">角色状态（本地模拟）</span>
          <span id="bcCharBadge" class="b-badge b-info">-</span>
        </h3>
        <div class="build-form">
          <div class="build-field" style="grid-column:span 2">
            <label data-i18n="build_lbl_char_name">角色名称</label>
            <input type="text" id="bcName" oninput="onBuildCharInput(true)">
          </div>
          <div class="build-field">
            <label data-i18n="build_lbl_level">等级</label>
            <input type="number" id="bcLevel" min="1" max="100" value="5" oninput="onBuildCharInput(true)">
          </div>
          <div class="build-field">
            <label data-i18n="build_lbl_act">章节 (Act 1-6)</label>
            <select id="bcAct" onchange="onBuildCharInput(false)">
              <option value="1">Act 1</option><option value="2">Act 2</option><option value="3">Act 3</option>
              <option value="4">Act 4</option><option value="5">Act 5</option><option value="6">Act 6</option>
            </select>
          </div>
          <div class="build-field">
            <label data-i18n="build_lbl_goal">当前目标</label>
            <select id="bcGoal" onchange="onBuildCharInput(false)">
              <option value="Clear" data-i18n="build_goal_clear">清图 (Clear)</option>
              <option value="Boss" data-i18n="build_goal_boss">首领 (Boss)</option>
              <option value="Survival" data-i18n="build_goal_survival">生存 (Survival)</option>
            </select>
          </div>
          <div class="build-field">
            <label data-i18n="build_lbl_spirit">最大精魂</label>
            <input type="number" id="bcSpirit" min="0" max="500" value="30" oninput="onBuildCharInput(true)">
          </div>
          <div class="build-field">
            <label data-i18n="build_lbl_avail_pass">可用普通天赋点</label>
            <input type="number" id="bcAvailPass" min="0" max="200" value="0" oninput="onBuildCharInput(true)">
          </div>
          <div class="build-field">
            <label data-i18n="build_lbl_avail_asc">可用升华天赋点</label>
            <input type="number" id="bcAvailAsc" min="0" max="20" value="0" oninput="onBuildCharInput(true)">
          </div>
          <div class="build-field" style="grid-column:span 2">
            <label data-i18n="build_lbl_gold">金币 (用于洗点预算模拟)</label>
            <input type="number" id="bcGold" min="0" max="10000000" step="100" value="1800" oninput="onBuildCharInput(true)">
          </div>
        </div>
        <div style="margin-top:8px">
          <div style="font-size:11px;color:#889" data-i18n="build_equipped_summary">已装备槽位（点击可填入下方对比表单）:</div>
          <div id="bcGearStrip" class="build-gear-strip"></div>
        </div>
      </div>

      <!-- Virtual Passive Tree Allocate / Respec Simulator -->
      <div class="build-card">
        <h3>
          <span data-i18n="build_passive_title">虚拟天赋树加点 / 洗点模拟器</span>
          <span id="bpTreeBadge" class="b-badge b-muted">-</span>
        </h3>
        <div class="build-row" style="margin-bottom:6px;font-size:11px">
          <label style="color:#bbb"><input type="checkbox" id="bpIgnoreGold" onchange="simulatePassives()"> <span data-i18n="build_ignore_gold">忽略洗点金币</span></label>
          <button class="btn" style="background:#333;color:#ccc;margin-left:auto" data-i18n="build_btn_clear_sel" onclick="clearPassiveSelection()">清除待预览节点</button>
        </div>
        <div style="font-size:11px;color:#889;margin-bottom:4px" data-i18n="build_passive_hint">点击未分配节点预览【+加点】，点击已分配节点预览【-洗点】；虚线金框为当前构筑推荐节点。</div>
        <h4><span data-i18n="build_normal_nodes">普通天赋节点</span><span id="bpNormalCount" style="color:#889;font-weight:normal"></span></h4>
        <div id="bpNormalNodes" class="build-node-list"></div>
        <h4><span data-i18n="build_asc_nodes">升华天赋节点</span><span id="bpAscCount" style="color:#889;font-weight:normal"></span></h4>
        <div id="bpAscNodes" class="build-node-list"></div>
        <div id="bpAttrChoices" style="margin-top:6px"></div>
        <div id="bpSimResult" class="build-sim-box" style="display:none"></div>
      </div>

      <!-- Equipment Swap Comparison Panel -->
      <div class="build-card">
        <h3>
          <span data-i18n="build_equip_title">装备更换收益对比</span>
          <button class="btn" style="background:#2a3a52;color:#aef;font-size:11px" data-i18n="build_btn_fill_cur" onclick="prefillEqFromCurrent()">载入当前槽位</button>
        </h3>
        <div id="eqCurrentInfo" style="font-size:11px;color:#9ab;margin-bottom:6px"></div>
        <div class="build-form">
          <div class="build-field">
            <label data-i18n="build_eq_slot">装备槽位</label>
            <select id="eqSlot" onchange="onEqSlotChange()"></select>
          </div>
          <div class="build-field">
            <label data-i18n="build_eq_name">候选装备名称</label>
            <input type="text" id="eqName" data-i18n-ph="build_eq_name_ph" placeholder="如：新底材长弓 / 抗性靴">
          </div>
        </div>
        <div class="build-form-3" style="margin-top:6px">
          <div class="build-field"><label data-i18n="build_eq_ilvl">物品等级</label><input type="number" id="eqIlvl" value="10" min="1" max="100"></div>
          <div class="build-field"><label data-i18n="build_eq_reqlvl">需求等级</label><input type="number" id="eqReqLvl" value="1" min="1" max="100"></div>
          <div class="build-field"><label data-i18n="build_eq_type">物品类型</label><input type="text" id="eqItemType" placeholder="Bow / Boots"></div>
          <div class="build-field"><label data-i18n="build_eq_reqstr">需求力量</label><input type="number" id="eqReqStr" value="0" min="0"></div>
          <div class="build-field"><label data-i18n="build_eq_reqdex">需求敏捷</label><input type="number" id="eqReqDex" value="0" min="0"></div>
          <div class="build-field"><label data-i18n="build_eq_reqint">需求智慧</label><input type="number" id="eqReqInt" value="0" min="0"></div>
        </div>
        <div id="eqWeaponFields" style="margin-top:6px;padding:6px;background:#181824;border-radius:4px;border:1px solid #2e2e44">
          <div style="font-size:11px;color:#9cc4ff;margin-bottom:4px" data-i18n="build_eq_weapon_hdr">主手武器伤害面板 (MainHand)</div>
          <div class="build-form-3">
            <div class="build-field"><label data-i18n="build_eq_pmin">物理最小</label><input type="number" id="eqPhysMin" value="0" min="0" step="1"></div>
            <div class="build-field"><label data-i18n="build_eq_pmax">物理最大</label><input type="number" id="eqPhysMax" value="0" min="0" step="1"></div>
            <div class="build-field"><label data-i18n="build_eq_aps">攻击速度(APS)</label><input type="number" id="eqAps" value="1.3" min="0.1" max="5" step="0.05"></div>
            <div class="build-field"><label data-i18n="build_eq_emin">元素最小</label><input type="number" id="eqElemMin" value="0" min="0" step="1"></div>
            <div class="build-field"><label data-i18n="build_eq_emax">元素最大</label><input type="number" id="eqElemMax" value="0" min="0" step="1"></div>
            <div class="build-field"><label data-i18n="build_eq_flatatk">点伤(+Attack)</label><input type="number" id="eqFlatAtk" value="0" min="0" step="1"></div>
          </div>
        </div>
        <div class="build-form-3" style="margin-top:6px">
          <div class="build-field"><label data-i18n="build_eq_life">+生命</label><input type="number" id="eqLife" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_fres">+火抗%</label><input type="number" id="eqFireRes" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_cres">+冰抗%</label><input type="number" id="eqColdRes" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_lres">+电抗%</label><input type="number" id="eqLightRes" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_ms">+移速%</label><input type="number" id="eqMs" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_as">+攻速%</label><input type="number" id="eqAs" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_projspd">+投射物速度%</label><input type="number" id="eqProjSpd" value="0"></div>
          <div class="build-field"><label data-i18n="build_eq_skilllvl">+技能等级</label><input type="number" id="eqSkillLvls" value="0" min="0" max="10"></div>
          <div class="build-field"><label data-i18n="build_eq_evasion">+闪避</label><input type="number" id="eqEvasion" value="0" min="0"></div>
        </div>
        <div class="build-row" style="margin-top:8px">
          <button class="btn btn-save" style="padding:4px 14px;font-size:12px" data-i18n="build_btn_compare" onclick="compareEquipmentSwap()">对比更换收益</button>
          <button class="btn btn-add" id="btnApplyEqSwap" data-i18n="build_btn_equip_local" onclick="applyEquipmentSwap()" disabled>应用装备到本地</button>
        </div>
        <div id="eqCompareResult" class="build-sim-box" style="display:none"></div>
      </div>
    </div>

    <!-- RIGHT COLUMN: AI Build Adjustment Plan & Diff -->
    <div>
      <div class="build-card">
        <h3>
          <span id="bpStageTitle" data-i18n="build_plan_loading">等待评估构筑方案...</span>
          <span id="bpNextStageBadge" class="b-badge b-info" style="display:none"></span>
        </h3>
        <div id="bpStatsGrid" class="build-stat-grid"></div>
      </div>

      <div class="build-card">
        <h3>
          <span data-i18n="build_skills_title">技能评估与辅助配置</span>
        </h3>
        <div id="bpActiveSkillSummary" style="margin-bottom:8px;font-size:11px;line-height:1.6"></div>
        <div class="build-skill-cols">
          <div class="build-skill-col">
            <h4 style="color:#7ff0a4" data-i18n="build_col_avail">现在可用</h4>
            <div id="bpSkillsAvail"></div>
          </div>
          <div class="build-skill-col">
            <h4 style="color:#ffd266" data-i18n="build_col_next">下一次获取</h4>
            <div id="bpSkillsNext"></div>
          </div>
          <div class="build-skill-col">
            <h4 style="color:#ff9aa2" data-i18n="build_col_defer">暂缓及原因</h4>
            <div id="bpSkillsDefer"></div>
          </div>
        </div>
      </div>

      <div class="build-card">
        <h3 data-i18n="build_diff_title">当前 vs 目标构筑差异 (Diff)</h3>
        <div id="bpDiffBody" style="font-size:12px"></div>
      </div>

      <div class="build-card">
        <h3 data-i18n="build_paths_title">天赋与升华最短路径规划</h3>
        <div id="bpPathsBody" style="font-size:12px"></div>
      </div>

      <div class="build-card">
        <h3 data-i18n="build_notes_title">装备检查点 · 玩法提示 · 待核实项 &amp; 警告</h3>
        <div id="bpNotesBody" style="font-size:12px"></div>
      </div>
    </div>
  </div>
</div>

<!-- AUTO LOGIN -->
<div class="panel" id="tab-autologin">
  <div class="al-win-banner" id="alObsStrip" style="border-color:#2d6cdf;background:linear-gradient(135deg,rgba(45,108,223,0.14),rgba(18,28,48,0.88));margin-bottom:10px">
    <div class="al-win-hdr">
      <span class="al-win-title" data-i18n="al_obs_title">📡 当前游戏实时状态（状态驱动，不重复输账密）</span>
      <span class="b-badge b-muted" id="alObsScreenBadge">检测中…</span>
    </div>
    <div class="al-win-bar" style="margin-top:6px">
      <span id="alObsNextText" style="font-size:12px;color:#cdd9f0">将根据当前所处画面自动决定下一步操作（已登录/选角色界面会自动跳过输账密）。</span>
      <div class="al-win-actions">
        <button class="btn al-btn-win-check" type="button" data-i18n="al_obs_btn_refresh" onclick="pollAutoLoginStatus();checkAutoLoginWindow();">🔄 刷新状态</button>
      </div>
    </div>
  </div>
  <div class="al-win-banner" id="alWinBanner">
    <div class="al-win-hdr">
      <span class="al-win-title" data-i18n="al_win_req_title">📐 固定窗口尺寸要求</span>
      <span class="al-win-badge" id="alWinReqBadge">1920 × 1080</span>
    </div>
    <div class="al-win-desc" id="alWinReqBody">使用自动登录前，必须将《流放之路 2》游戏窗口客户区设为 <strong>1920 × 1080</strong>（16:9 窗口化或无边框全屏，Windows 显示缩放 100%），否则点击坐标会偏移。</div>
    <div class="al-win-bar">
      <span id="alWinStatusPill" class="b-badge b-muted al-win-pill">⚪ 未检测到运行中的游戏窗口（要求 1920 × 1080）</span>
      <div class="al-win-actions">
        <button class="btn al-btn-win-check" id="alBtnCheckWin" data-i18n="al_win_btn_check" onclick="checkAutoLoginWindow()">🔄 检测当前窗口</button>
        <button class="btn al-btn-win-resize" id="alBtnResizeWin" onclick="resizeAutoLoginWindow()">📐 一键调整为 1920×1080</button>
      </div>
    </div>
    <div id="alWinActionMsg" class="al-win-msg" style="display:none"></div>
  </div>

  <div class="al-calib-card" id="alCalibCard">
    <div class="al-calib-hdr">
      <span class="al-calib-title" data-i18n="al_calib_card_title">🎯 一键精准坐标校准（10秒搞定）</span>
      <span class="al-calib-badge" data-i18n="al_calib_card_badge">F2 / 中键确认 · Esc 取消</span>
    </div>
    <div class="al-calib-desc" data-i18n="al_calib_card_desc">不同客户端（官网/Steam/国服）按钮位置不同。点「🎯 拾取」后把鼠标移到游戏对应按钮上按 F2（或鼠标中键）即可自动保存精确坐标，点「👁 测试」可验证鼠标落点（不点击）。</div>
    <div id="alPickBanner" class="al-pick-banner"></div>
    <div class="al-calib-grid">
      <div class="al-calib-item" id="alCalibItem_email">
        <div class="al-calib-top">
          <span class="al-calib-name">📧 <span data-i18n="al_calib_tgt_email">邮箱输入框</span></span>
          <span class="al-calib-px" id="alCalibPx_email">960, 626 px</span>
        </div>
        <div class="al-calib-acts">
          <button type="button" class="btn al-btn-pick" data-al-calib-btn="1" data-i18n="al_btn_pick" onclick="pickAutoLoginPoint('email')">🎯 拾取</button>
          <button type="button" class="btn al-btn-test" data-al-calib-btn="1" data-i18n="al_btn_test" onclick="testAutoLoginPoint('email')">👁 测试</button>
        </div>
      </div>
      <div class="al-calib-item" id="alCalibItem_password">
        <div class="al-calib-top">
          <span class="al-calib-name">🔒 <span data-i18n="al_calib_tgt_password">密码输入框</span></span>
          <span class="al-calib-px" id="alCalibPx_password">960, 691 px</span>
        </div>
        <div class="al-calib-acts">
          <button type="button" class="btn al-btn-pick" data-al-calib-btn="1" data-i18n="al_btn_pick" onclick="pickAutoLoginPoint('password')">🎯 拾取</button>
          <button type="button" class="btn al-btn-test" data-al-calib-btn="1" data-i18n="al_btn_test" onclick="testAutoLoginPoint('password')">👁 测试</button>
        </div>
      </div>
      <div class="al-calib-item" id="alCalibItem_login">
        <div class="al-calib-top">
          <span class="al-calib-name">🚀 <span data-i18n="al_calib_tgt_login">登录按钮</span></span>
          <span class="al-calib-px" id="alCalibPx_login">960, 778 px</span>
        </div>
        <div class="al-calib-acts">
          <button type="button" class="btn al-btn-pick" data-al-calib-btn="1" data-i18n="al_btn_pick" onclick="pickAutoLoginPoint('login')">🎯 拾取</button>
          <button type="button" class="btn al-btn-test" data-al-calib-btn="1" data-i18n="al_btn_test" onclick="testAutoLoginPoint('login')">👁 测试</button>
        </div>
      </div>
      <div class="al-calib-item" id="alCalibItem_char1">
        <div class="al-calib-top">
          <span class="al-calib-name">👤 <span data-i18n="al_calib_tgt_char1">第1个角色</span></span>
          <span class="al-calib-px" id="alCalibPx_char1">1574, 238 px</span>
        </div>
        <div class="al-calib-acts">
          <button type="button" class="btn al-btn-pick" data-al-calib-btn="1" data-i18n="al_btn_pick" onclick="pickAutoLoginPoint('char1')">🎯 拾取</button>
          <button type="button" class="btn al-btn-test" data-al-calib-btn="1" data-i18n="al_btn_test" onclick="testAutoLoginPoint('char1')">👁 测试</button>
        </div>
      </div>
      <div class="al-calib-item" id="alCalibItem_char2">
        <div class="al-calib-top">
          <span class="al-calib-name">👥 <span data-i18n="al_calib_tgt_char2">第2个角色（算行距）</span></span>
          <span class="al-calib-px" id="alCalibPx_char2">1574, 308 px</span>
        </div>
        <div class="al-calib-acts">
          <button type="button" class="btn al-btn-pick" data-al-calib-btn="1" data-i18n="al_btn_pick" onclick="pickAutoLoginPoint('char2')">🎯 拾取</button>
          <button type="button" class="btn al-btn-test" data-al-calib-btn="1" data-i18n="al_btn_test" onclick="testAutoLoginPoint('char2')">👁 测试</button>
        </div>
      </div>
      <div class="al-calib-item" id="alCalibItem_play">
        <div class="al-calib-top">
          <span class="al-calib-name">▶ <span data-i18n="al_calib_tgt_play">进入游戏按钮</span></span>
          <span class="al-calib-px" id="alCalibPx_play">1574, 950 px</span>
        </div>
        <div class="al-calib-acts">
          <button type="button" class="btn al-btn-pick" data-al-calib-btn="1" data-i18n="al_btn_pick" onclick="pickAutoLoginPoint('play')">🎯 拾取</button>
          <button type="button" class="btn al-btn-test" data-al-calib-btn="1" data-i18n="al_btn_test" onclick="testAutoLoginPoint('play')">👁 测试</button>
        </div>
      </div>
    </div>
  </div>

  <div class="al-banner">
    <strong data-i18n="al_notice_title">🔒 安全与人机验证提示</strong>
    <span data-i18n="al_notice_body">密码仅通过 Windows DPAPI 在本机加密存储，绝不以明文保存、回传或写入日志。若 GGG / Steam 登录过程弹出图形验证码（CAPTCHA）或邮箱二次验证（2FA），自动化将自动暂停并等待你手动完成。</span>
  </div>

  <div class="al-grid">
    <!-- LEFT CARD: Account & Launch Configuration -->
    <div class="build-card">
      <h3>
        <span data-i18n="al_cfg_title">账号与启动配置</span>
        <span class="saved" id="alSaveToast" data-i18n="al_saved_ok">✓ 配置已保存</span>
      </h3>

      <div class="al-field">
        <label for="alExePath" data-i18n="al_lbl_exe">PoE2 客户端路径 (.exe)</label>
        <div class="al-inline">
          <input type="text" id="alExePath" data-i18n-ph="al_ph_exe" placeholder="例如 C:\Program Files (x86)\Grinding Gear Games\Path of Exile 2\PathOfExile.exe" autocomplete="off">
          <button class="btn" id="alBtnDetect" style="background:#2a3e5a;color:#aee;padding:5px 10px;white-space:nowrap" data-i18n="al_btn_detect" onclick="detectAutoLoginExe()">自动检测路径</button>
        </div>
        <div id="alDetectMsg" class="al-hint"></div>
      </div>

      <div class="al-field">
        <label for="alLaunchArgs" data-i18n="al_lbl_args">启动参数（可选）</label>
        <input type="text" id="alLaunchArgs" data-i18n-ph="al_ph_args" placeholder="例如 --nologo --waitforpreload" autocomplete="off">
      </div>

      <div class="al-field">
        <label for="alEmail" data-i18n="al_lbl_email">游戏账号 / 邮箱</label>
        <input type="text" id="alEmail" data-i18n-ph="al_ph_email" placeholder="输入登录邮箱账号" autocomplete="off">
      </div>

      <div class="al-field">
        <label for="alPassword">
          <span data-i18n="al_lbl_pwd">游戏密码</span>
          <span id="alPwdBadge" class="b-badge b-muted" data-i18n="al_pwd_not_set">未保存密码</span>
        </label>
        <div class="al-inline">
          <input type="password" id="alPassword" placeholder="输入登录密码（本地 DPAPI 加密保存）" autocomplete="new-password">
          <button class="btn btn-rm" id="alBtnClearPwd" style="padding:5px 10px;white-space:nowrap" data-i18n="al_btn_clear_pwd" onclick="clearAutoLoginPassword()">清除密码</button>
        </div>
      </div>

      <div class="al-row-2">
        <div class="al-field">
          <label for="alCharName" data-i18n="al_lbl_char_name">目标角色名（可选）</label>
          <input type="text" id="alCharName" data-i18n-ph="al_ph_char_name" placeholder="留空则按下方槽位序号选择" autocomplete="off">
        </div>
        <div class="al-field">
          <label for="alCharSlot" data-i18n="al_lbl_char_slot">角色槽位序号 (1-24)</label>
          <input type="number" id="alCharSlot" min="1" max="24" step="1" value="1" oninput="updateAutoLoginPixelPreview()">
        </div>
      </div>

      <div class="al-win-cfg">
        <div class="al-win-cfg-title">
          <span data-i18n="al_win_cfg_title">📐 固定窗口分辨率设置</span>
        </div>
        <div class="al-row-2">
          <div class="al-field" style="margin-bottom:4px">
            <label for="alReqW" data-i18n="al_lbl_req_w">要求宽度 (px)</label>
            <input type="number" id="alReqW" min="640" max="7680" step="1" value="1920" oninput="onAutoLoginResolutionChanged()">
          </div>
          <div class="al-field" style="margin-bottom:4px">
            <label for="alReqH" data-i18n="al_lbl_req_h">要求高度 (px)</label>
            <input type="number" id="alReqH" min="360" max="4320" step="1" value="1080" oninput="onAutoLoginResolutionChanged()">
          </div>
        </div>
        <div class="al-presets">
          <button type="button" class="al-preset-btn active" data-w="1920" data-h="1080" data-i18n="al_preset_1080" onclick="applyAutoLoginResPreset(1920,1080)">1920×1080 (推荐)</button>
          <button type="button" class="al-preset-btn" data-w="1600" data-h="900" onclick="applyAutoLoginResPreset(1600,900)">1600×900</button>
          <button type="button" class="al-preset-btn" data-w="1280" data-h="720" onclick="applyAutoLoginResPreset(1280,720)">1280×720</button>
          <button type="button" class="al-preset-btn" data-w="2560" data-h="1440" onclick="applyAutoLoginResPreset(2560,1440)">2560×1440</button>
        </div>
      </div>

      <div class="al-checks">
        <label><input type="checkbox" id="alAutoLaunch" checked> <span data-i18n="al_chk_auto_launch">未启动时自动拉起游戏</span></label>
        <label><input type="checkbox" id="alAutoSelect" checked> <span data-i18n="al_chk_auto_select">登录后自动选择人物并进入游戏</span></label>
        <label><input type="checkbox" id="alEnforceSize" checked> <span data-i18n="al_chk_enforce_size">窗口尺寸不匹配时自动中止，防止点偏</span></label>
        <label><input type="checkbox" id="alAutoResize"> <span data-i18n="al_chk_auto_resize">登录前自动调整游戏窗口为要求尺寸（需窗口化模式）</span></label>
      </div>

      <details class="al-details" id="alCalibDetails">
        <summary data-i18n="al_calib_summary">点击坐标比例校准与超时设置（点击展开）</summary>
        <div class="al-hint" style="margin-top:6px" data-i18n="al_calib_hint">所有坐标为相对游戏窗口客户区的归一化比例 (0.000 ~ 1.000)，适配任意分辨率与缩放。</div>
        <div class="al-px-preview" id="alPxPreview"></div>

        <h4 data-i18n="al_calib_coords_hdr">界面点击坐标比例 (0 ~ 1)</h4>
        <div class="al-row-2">
          <div class="al-field"><label for="alEmailFieldX" data-i18n="al_lbl_email_x">邮箱框 X</label><input type="number" id="alEmailFieldX" min="0" max="1" step="0.005" value="0.5" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alEmailFieldY" data-i18n="al_lbl_email_y">邮箱框 Y</label><input type="number" id="alEmailFieldY" min="0" max="1" step="0.005" value="0.58" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alPasswordFieldX" data-i18n="al_lbl_pwd_x">密码框 X</label><input type="number" id="alPasswordFieldX" min="0" max="1" step="0.005" value="0.5" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alPasswordFieldY" data-i18n="al_lbl_pwd_y">密码框 Y</label><input type="number" id="alPasswordFieldY" min="0" max="1" step="0.005" value="0.64" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alLoginButtonX" data-i18n="al_lbl_login_x">登录按钮 X</label><input type="number" id="alLoginButtonX" min="0" max="1" step="0.005" value="0.5" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alLoginButtonY" data-i18n="al_lbl_login_y">登录按钮 Y</label><input type="number" id="alLoginButtonY" min="0" max="1" step="0.005" value="0.72" oninput="updateAutoLoginPixelPreview()"></div>
        </div>
        <div class="al-row-3">
          <div class="al-field"><label for="alCharListX" data-i18n="al_lbl_char_x">角色列表 X</label><input type="number" id="alCharListX" min="0" max="1" step="0.005" value="0.82" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alCharFirstRowY" data-i18n="al_lbl_char_y0">首行角色 Y</label><input type="number" id="alCharFirstRowY" min="0" max="1" step="0.005" value="0.22" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alCharRowStepY" data-i18n="al_lbl_char_step">角色行距 ΔY</label><input type="number" id="alCharRowStepY" min="0" max="0.5" step="0.005" value="0.065" oninput="updateAutoLoginPixelPreview()"></div>
        </div>
        <div class="al-row-2">
          <div class="al-field"><label for="alPlayButtonX" data-i18n="al_lbl_play_x">进入游戏按钮 X</label><input type="number" id="alPlayButtonX" min="0" max="1" step="0.005" value="0.82" oninput="updateAutoLoginPixelPreview()"></div>
          <div class="al-field"><label for="alPlayButtonY" data-i18n="al_lbl_play_y">进入游戏按钮 Y</label><input type="number" id="alPlayButtonY" min="0" max="1" step="0.005" value="0.88" oninput="updateAutoLoginPixelPreview()"></div>
        </div>

        <h4 data-i18n="al_calib_timeouts_hdr">阶段等待超时（秒）</h4>
        <div class="al-row-2">
          <div class="al-field"><label for="alWindowWaitTimeoutSec" data-i18n="al_lbl_to_win">等待窗口超时 (秒)</label><input type="number" id="alWindowWaitTimeoutSec" min="5" max="300" step="1" value="60"></div>
          <div class="al-field"><label for="alLoginWaitTimeoutSec" data-i18n="al_lbl_to_login">等待登录超时 (秒)</label><input type="number" id="alLoginWaitTimeoutSec" min="5" max="300" step="1" value="45"></div>
          <div class="al-field"><label for="alCharSelectWaitTimeoutSec" data-i18n="al_lbl_to_char">等待选人界面超时 (秒)</label><input type="number" id="alCharSelectWaitTimeoutSec" min="5" max="300" step="1" value="45"></div>
          <div class="al-field"><label for="alEnterGameWaitTimeoutSec" data-i18n="al_lbl_to_enter">等待进图超时 (秒)</label><input type="number" id="alEnterGameWaitTimeoutSec" min="5" max="300" step="1" value="60"></div>
        </div>
      </details>

      <div class="build-row" style="margin-top:10px">
        <button class="btn btn-save" id="alBtnSave" data-i18n="al_btn_save" onclick="saveAutoLoginConfig(false)">💾 保存配置</button>
        <span id="alSaveFeedback" style="font-size:12px"></span>
      </div>
    </div>

    <!-- RIGHT CARD: Run Control & Live Status -->
    <div class="build-card">
      <h3>
        <span data-i18n="al_run_title">运行控制与实时状态</span>
        <span class="build-row" style="gap:5px">
          <span id="alDryBadge" class="b-badge b-warn" style="display:none" data-i18n="al_badge_dry">模拟演练</span>
          <span id="alStatePill" class="b-badge b-muted" data-i18n="al_st_Idle">空闲</span>
        </span>
      </h3>

      <div class="build-row" style="margin-bottom:10px">
        <button class="btn al-btn-dry" id="alBtnDryRun" data-i18n="al_btn_dryrun" onclick="startAutoLogin(true)">🧪 模拟演练 (Dry-Run)</button>
        <button class="btn al-btn-start" id="alBtnStart" data-i18n="al_btn_start" onclick="startAutoLogin(false)">▶ 一键启动并自动登录</button>
        <button class="btn al-btn-stop" id="alBtnStop" data-i18n="al_btn_stop" onclick="stopAutoLogin()" disabled>⏹ 停止</button>
      </div>

      <div style="display:flex;justify-content:space-between;align-items:center;font-size:11px;color:#9aa">
        <span data-i18n="al_lbl_progress">执行进度</span>
        <span id="alProgressPct" style="color:#cfe4ff;font-weight:bold">0%</span>
      </div>
      <div class="al-progress-track"><div id="alProgressBar" class="al-progress-fill"></div></div>

      <div style="font-size:11px;color:#9aa;margin:6px 0 3px" data-i18n="al_lbl_step">当前步骤</div>
      <div id="alStepMsg" class="al-step-box" data-i18n="al_step_idle">待命，可点击模拟演练或一键启动。</div>

      <div id="alErrorBox" class="al-err-box" style="display:none"></div>

      <h4>
        <span data-i18n="al_logs_title">实时运行日志</span>
        <span id="alPollIndicator" class="b-badge b-muted" style="font-size:10px" data-i18n="al_polling_off">空闲</span>
      </h4>
      <div id="alLogs" class="al-logs"></div>
    </div>
  </div>
</div>

<script>
let entities=[],watched=[],landmarks=[],db=[],settings={},catFilter='',dbCatFilter='',activeTab='entities';
let lang=localStorage.getItem('poe2radar_lang')||'zh';
const $=id=>document.getElementById(id);
const esc=s=>s.replace(/'/g,"\\'").replace(/"/g,'&quot;');

const I18N={
  zh:{
    title:'雷达控制台',connecting:'正在连接...',waiting:'等待进入游戏...',conn_lost:'连接已断开',
    tab_entities:'实时实体',tab_watched:'关注列表',tab_database:'实体数据库',tab_settings:'雷达设置',
    tab_rules:'自动技能',tab_scripts:'脚本模式',tab_pathing:'自动寻路',tab_minimap:'小地图',tab_landmarks:'地形地标',
    tab_gamedata:'游戏数据',tab_hidden:'隐藏规则',tab_keybinds:'快捷键',tab_devtest:'实验功能',tab_inspector:'实体检查器',
    ph_search_meta:'搜索元数据路径...',alive_only:'仅存活',auto_refresh:'每 2 秒自动刷新',
    col_cat:'分类',col_rarity:'稀有度',col_meta:'元数据路径',col_hp:'生命',col_dist:'距离',col_category:'分类',col_path:'路径',col_name:'名称',col_tiles:'瓦片数',
    add_custom_watch:'添加自定义关注',ph_meta_pattern:'元数据匹配关键词',ph_radar_nick:'雷达显示名称',btn_add:'添加',
    watch_hint:'自定义名称将直接显示在雷达覆盖层的实体圆点旁。',current_watched:'当前关注列表',
    btn_export_json:'导出 JSON',btn_import_json:'导入 JSON',msg_imported:'导入成功！',msg_saved:'已保存！',msg_reset:'已重置！',
    ph_search_db:'搜索全部游戏实体...',hide_junk:'过滤杂项',btn_save:'保存',btn_export:'导出',btn_import:'导入',btn_reset:'重置',
    rules_title:'自动技能 / 药剂规则',rules_f8_hint:'游戏内按 F8 也可切换总开关',
    rules_desc:'每条规则：当所有已设条件同时满足时自动按下对应按键。每帧检测，冷却时间用于防连发。',
    add_rule:'添加规则',ph_rule_name:'规则名称',lbl_key:'按键:',lbl_cd:'冷却(秒):',lbl_mana_lt:'魔力<',lbl_enemies_ge:'附近敌人≥',
    opt_yes:'是',opt_no:'否',lbl_wait:'延迟(秒):',lbl_moving:'移动中:',lbl_hold_key:'需按住键:',
    pathing_desc:'雷达会自动向下方已启用目标中<b>最近</b>的实体规划 A* 寻路。游戏内按 <b>F7</b> 手动切换目标，按 <b>Esc</b> 恢复自动最近。',
    ph_label:'显示名称',btn_cycle_next:'切换下一个 (F7)',minimap_title:'小地图设置',ph_search_lm:'搜索地标...',
    devtest_warn_title:'⚠ 实验功能 — 游戏内存写入',
    devtest_warn_desc:'这些选项会直接写入游戏实体内存，<b>极有可能导致游戏崩溃</b>——部分组件字节偏移尚未在当前版本完成重新验证，请谨慎使用。',
    btn_gd_areas:'世界区域',btn_gd_buffs:'增益效果',btn_gd_pins:'地图标记 (当前区域)',ph_search:'搜索...',
    hidden_title:'隐藏实体 / 地标',
    hidden_desc:'下方列表中的匹配规则将从雷达覆盖层隐藏。支持通配符 <code>*</code>（任意字符）和 <code>?</code>（单个字符），无通配符时按子串匹配。',
    ph_hidden_pat:'匹配规则 (如 AbyssCrack, *StrongBox)',keybinds_title:'快捷键绑定',
    keybinds_desc:'点击按键输入框并按下目标键即可修改，点击<b>保存</b>后立即生效并持久化。',
    btn_refresh:'刷新',lbl_auto_refresh:'自动刷新',
    all:'全部',watch:'关注',nav:'导航',inspect:'检查',hide:'隐藏',on:'启用',off:'关闭',active:'当前',
    prompt_nick:'输入雷达显示名称：',no_watched:'暂无关注实体。',no_rules:'暂无规则，可在下方添加。',
    no_pathing:'暂无寻路目标，可在上方添加。',no_hidden:'暂无隐藏规则，雷达当前显示全部实体。',
    loading:'加载中...',entities_unit:'个实体',matches_unit:'条匹配',narrow_search:'仅展示前 200 条，共 {n} 条，请缩小搜索范围。',
    confirm_reset:'确定将全部雷达设置重置为默认值？此操作不可撤销。',
    imported_n:'已导入 {n} 条！',invalid_json:'无效的 JSON 文件',press_key:'... 请按键 ...',dup_key:'按键冲突！',
    select_entity:'-- 选择实体 --',no_comps:'未解析到组件（实体可能已超出范围）',
    col_field:'字段',col_offset:'偏移',col_type:'类型',col_value:'值',
    lbl_hp:'生命',lbl_mp:'魔力',lbl_flask:'药剂',lbl_entities:'实体',lbl_lvl:'等级',lbl_town:'城镇',lbl_act:'第{n}章',
    prompt_hide_ent:'隐藏匹配规则（匹配该规则的实体将从雷达隐藏）：',
    prompt_hide_lm:'隐藏匹配规则（匹配该规则的地标将从雷达隐藏）：',
    key_prefix:'按键: ',cd_prefix:'冷却: ',boss_nearby:'附近有Boss',no_boss:'无Boss',moving:'移动中',standing:'静止中',
    scripts_title:'脚本编辑器与调试器 (JavaScript 自动过剧情)',script_stopped:'已停止',script_running:'运行中',script_dry:'模拟运行中',script_paused:'已暂停',
    script_f6_hint:'F6 启停 · 点击行号设断点 · Ctrl+S 保存 · F5 继续 · F10 单步',btn_new_script:'+ 新建',btn_del_script:'删除',ph_script_name:'脚本名 (如 act1_quest.js)',
    btn_validate:'✓ 语法检查',btn_run_script:'▶ 运行',btn_dry_run:'🧪 模拟运行',btn_debug_run:'🐞 调试运行',btn_stop_script:'■ 停止',script_logs_title:'运行日志',btn_clear_logs:'清空',
    dbg_dry_opt:'调试时模拟输入(安全)',dbg_pause_entry:'首行暂停',dbg_pause:'暂停',dbg_cont:'继续',dbg_over:'单步跳过',dbg_into:'单步进入',dbg_out:'步出',btn_clear_bp:'清除断点',
    snippets_lbl:'快捷插入:',snip_plan:'+ 区域剧情模板',snip_combat:'+ 清怪',snip_landmark:'+ 寻路地标',snip_interact:'+ 交互过图',snip_explore:'+ 探索未知',snip_wait:'+ 等待条件',
    bp_count:'断点: {n}',btn_eval:'求值',syntax_ok:'✓ 语法检查通过',syntax_err:'✗ 行 {l}:{c} {e}',
    live_picker_title:'实时游戏数据拾取',picker_area:'区域',picker_pos:'坐标',picker_none:'-- 无出口/NPC --',pick_area:'+ 插入当前区域判断',pick_pos:'+ 插入当前坐标寻路',pick_interact:'+ 插入选中实体交互',
    strat_title:'策略引擎 & 离线模拟',strat_start:'▶ 启动策略',strat_stop:'■ 停止策略',strat_running:'运行中',strat_unavail:'不可用',
    sim_scenario_lbl:'场景:',sim_sc_clearfell:'Clearfell 战役流程',sim_sc_boss:'多阶段 Boss 战',sim_sc_maze:'窄道迷宫寻路',sim_sc_dialog:'高DPI 城镇对话',
    sim_run_btn:'⚡ 运行离线模拟',sim_running:'离线模拟运行中...',sim_done:'模拟完成',sim_fail:'模拟失败',sim_ticks:'帧',sim_kills:'击杀',sim_quests:'任务',sim_dialogs:'对话',
    dbg_vars_title:'局部变量 & 调用栈',dbg_col_var:'变量',dbg_col_type:'类型',dbg_col_val:'值',repl_title:'交互式调试控制台 (REPL)',
    ph_repl:'输入表达式按 Enter (如 world.findTransitions() 或暂停时变量名)',
    script_api_ref:'脚本 API 速查（点击展开）',confirm_del_script:'确定删除脚本 {n}？',
    input_exec_title:'⌨ 输入执行模式',
    input_mode_hybrid:'混合: 后台按键零占用 + 协作鼠标',
    input_mode_bg:'纯后台 PostMessage 零占用',
    input_mode_fg:'前台协作 + 自动让权',
    input_mode_remote:'远程隔离会话/虚拟机 0% 键鼠占用',
    input_restore_cursor:'点击后还原光标',input_auto_focus:'启动时自动聚焦',
    input_remote_ep:'远程 Worker 地址:',input_remote_token:'Token:',ph_remote_token:'可选 (X-Worker-Token)',btn_apply_test:'应用并检测',
    input_exec_hint:'实测 PoE2 行为：纯后台 PostMessage 支持后台键盘快捷键（不抢焦点）；后台世界鼠标点击受游戏客户端限制。如需 0% 宿主机物理键鼠占用，请在虚拟机 (Hyper-V/VMware) 或独立桌面会话运行 <code>Overlay.exe --input-worker --port 7788</code> 并切换至「远程隔离会话」。',
    cap_mouse_occ:'占用鼠标',cap_mouse_free:'鼠标零占用',cap_kb_occ:'占用键盘',cap_kb_free:'键盘零占用',
    cap_focus_req:'需前台聚焦',cap_focus_mouse:'需前台聚焦(鼠标)',cap_focus_free:'免前台聚焦',
    cap_bg_kb:'后台按键',cap_bg_mouse:'后台鼠标',
    remote_ok:'Worker 在线',remote_err:'Worker 未连通',
    prog_plugin_lbl:'自动成长插件 (天赋/装备/技能)',prog_plugin_on:'已启用',prog_plugin_off:'已关闭',
    ca_title:'⚙ 战斗引擎可选自动化（勾选即刻生效）',
    ca_town_fullbag:'满包回城',ca_sell_town:'回城卖装',ca_disenchant_town:'回城分解蓝/黄装',
    ca_open_chests:'自动开安全宝箱',ca_passives:'自动加天赋',ca_equip:'自动换装',
    ca_cut_gems:'自动切宝石/绑定',ca_consumables:'自动用属性奖励品',
    ca_loot_enabled:'自动拾取',ca_loot_quest:'任务物品',ca_loot_currency:'通货',
    ca_loot_gems:'宝石',ca_loot_gold:'金币',ca_loot_equip:'装备',ca_loot_flasks:'药剂/护符',
    ca_wl_lbl:'白名单:',ca_wl_ph:'逗号分隔，命中强制拾取 (如 崇高石, Divine)',
    ca_bl_lbl:'黑名单:',ca_bl_ph:'逗号分隔，命中跳过 (如 知識卷軸, Iron Ring)',ca_save_lists:'保存名单',
    ops_title:'⚡ 底层内存直读与原子操作（零 Ctrl+C 闭环）',ops_refresh:'刷新内存状态',
    ops_lbl_skill:'更换技能:',ops_skill_ph:'技能名/别名 (如 Essence Drain, 瘟疫)',
    ops_lbl_equip:'更换装备:',ops_equip_ph:'背包物品名 (如 邊緣之盔, 中型生命藥劑)',
    ops_lbl_gem:'装备/镶嵌:',ops_gem_ph:'背包宝石名 (如 瘟疫, 極速苦痛)',ops_gem_target_ph:'辅助目标技能 (留空则装主动技能)',
    ops_lbl_engrave:'铭刻宝石:',ops_engrave_ph:'目标技能/辅助名 (如 精華吸取, Contagion)',ops_btn_run:'执行',
    tab_build:'构筑引擎',tab_passive_tree:'🌳 天赋树模拟器 ↗',tab_modes_runs:'🧭 模式与方案 ↗',tab_combat_module:'⚔ 战斗模块 ↗',build_title:'POE2 构筑引擎',build_local_badge:'仅作用于本地构筑方案 · 不修改游戏内存',
    build_lbl_profile:'构筑方案:',build_lbl_presets:'预设模拟角色:',
    build_demo_act1:'Act 1 开荒 Lv5',build_demo_act2:'Act 2 首领 Lv24',build_demo_act5:'Act 5 补抗 Lv56',build_demo_generic:'通用模拟角色',
    build_btn_eval:'重新评估',build_btn_import:'导入角色或旧助手JSON',build_btn_export_plan:'导出本地方案',build_btn_export_char:'导出角色数据',
    build_import_hint:'支持标准 CharacterState JSON 或旧版 deadeye-plan.json（自动迁移）',
    build_btn_pick_file:'选择 JSON 文件',build_import_ph:'粘贴 CharacterState 或 deadeye-plan.json 内容...',
    build_btn_confirm_import:'确认导入并评估',build_btn_cancel:'取消',
    build_char_title:'角色状态（本地模拟）',build_lbl_char_name:'角色名称',build_lbl_level:'等级',build_lbl_act:'章节 (Act 1-6)',
    build_lbl_goal:'当前目标',build_goal_clear:'清图 (Clear)',build_goal_boss:'首领 (Boss)',build_goal_survival:'生存 (Survival)',
    build_lbl_spirit:'最大精魂',build_lbl_avail_pass:'可用普通天赋点',build_lbl_avail_asc:'可用升华天赋点',build_lbl_gold:'金币 (洗点预算模拟)',
    build_equipped_summary:'已装备槽位（点击可填入下方对比表单）:',build_no_equipped:'暂无已装备物品',
    build_passive_title:'虚拟天赋树加点 / 洗点模拟器',build_ignore_gold:'忽略洗点金币',build_btn_clear_sel:'清除待预览节点',
    build_passive_hint:'点击未分配节点预览【+加点】，点击已分配节点预览【-洗点】；虚线金框为当前构筑推荐节点。',
    build_normal_nodes:'普通天赋节点',build_asc_nodes:'升华天赋节点',build_attr_choices:'属性分支节点选择:',
    build_tree_verified:'天赋图已验证',build_tree_unverified:'待实机验证',
    build_sim_allowed:'允许变更',build_sim_blocked:'变更受阻',build_sim_gold:'洗点金币',build_sim_norm_delta:'普通点数变化',build_sim_asc_delta:'升华点数变化',
    build_sim_orphans:'断连孤立节点',build_sim_broken:'破坏的需求',build_sim_errors:'错误',build_sim_warnings:'提示',
    build_btn_apply_local:'应用到本地角色',build_applied_ok:'已应用到本地角色并重新评估',
    build_equip_title:'装备更换收益对比',build_btn_fill_cur:'载入当前槽位',build_cur_equipped:'当前槽位已装备',build_cur_empty:'当前槽位为空',
    build_eq_slot:'装备槽位',build_eq_name:'候选装备名称',build_eq_name_ph:'如：新底材长弓 / 抗性靴',
    build_eq_ilvl:'物品等级',build_eq_reqlvl:'需求等级',build_eq_type:'物品类型',
    build_eq_reqstr:'需求力量',build_eq_reqdex:'需求敏捷',build_eq_reqint:'需求智慧',
    build_eq_weapon_hdr:'主手武器伤害面板 (MainHand)',build_eq_pmin:'物理最小',build_eq_pmax:'物理最大',build_eq_aps:'攻速 (APS)',
    build_eq_emin:'元素最小',build_eq_emax:'元素最大',build_eq_flatatk:'附加攻击点伤',
    build_eq_life:'+生命',build_eq_fres:'+火抗%',build_eq_cres:'+冰抗%',build_eq_lres:'+电抗%',
    build_eq_ms:'+移速%',build_eq_as:'+攻速%',build_eq_projspd:'+投射物速度%',build_eq_skilllvl:'+全技能等级',build_eq_evasion:'+闪避',
    build_btn_compare:'对比更换收益',build_btn_equip_local:'应用装备到本地',
    build_eq_verdict:'更换判定',build_eq_broken:'新触发的未满足需求',build_eq_satisfied:'新满足的需求',build_eq_reasons:'评估依据',
    verdict_Upgrade:'推荐升级 (Upgrade)',verdict_Sidegrade:'平替/取舍 (Sidegrade)',verdict_Downgrade:'不建议更换 (Downgrade)',verdict_BlockedByRequirements:'需求不足无法穿戴 (Blocked)',
    slot_MainHand:'主手武器',slot_OffHand:'副手/箭袋',slot_Helm:'头盔',slot_BodyArmour:'胸甲',slot_Gloves:'手套',slot_Boots:'鞋子',
    slot_Amulet:'项链',slot_Ring1:'戒指 1',slot_Ring2:'戒指 2',slot_Belt:'腰带',slot_LifeFlask:'生命药剂',slot_ManaFlask:'魔力药剂',
    build_plan_loading:'等待评估构筑方案...',build_stage_next:'下一阶段',
    bstat_attr:'力量 / 敏捷 / 智慧',bstat_life:'最大生命',bstat_mana:'最大魔力',bstat_es:'能量护盾',bstat_eva_arm:'闪避 / 护甲',
    bstat_res:'火 / 冰 / 电 / 混抗',bstat_ms:'移动速度',bstat_spirit:'精魂 (已用/上限)',bstat_dps:'预估 DPS',bstat_ehp:'预估 EHP',bstat_pts:'已投天赋 (普通/升华)',
    build_skills_title:'技能评估与辅助配置',build_col_avail:'现在可用',build_col_next:'下一次获取',build_col_defer:'暂缓及原因',
    build_active_clear:'清图技能',build_active_boss:'首领技能',build_active_spirit:'精魂技能',
    build_usable_sup:'可用辅助',build_rec_sup:'推荐辅助',build_blocked_sup:'受阻辅助',build_none:'无',
    build_diff_title:'当前 vs 目标构筑差异 (Diff)',build_diff_missing_sk:'缺失核心技能',build_diff_extra_sk:'额外/可替换技能',
    build_diff_missing_sup:'各技能缺失辅助',build_diff_add_pass:'建议新增天赋节点',build_diff_rm_pass:'建议洗掉节点',
    build_diff_add_asc:'建议新增升华节点',build_diff_stat_gaps:'属性与抗性缺口',build_diff_changes:'相较上次评估的变化',
    build_paths_title:'天赋与升华最短路径规划',build_next_pass_plans:'后续普通天赋路线',build_next_asc_plans:'后续升华天赋路线',
    build_safe_respec:'可安全洗点候选',build_pts_unit:'点',build_reachable:'可达',build_unreachable:'不可达',
    build_btn_preview_path:'预览路径',build_btn_preview_respec:'预览洗点',
    build_notes_title:'装备检查点 · 玩法提示 · 待核实项 & 警告',
    build_gear_rec:'装备检查点建议',build_playstyle:'玩法与手法提示',build_pending_ver:'待核实项 (Pending Verification)',build_warnings:'警告与提醒',
    build_msg_loaded:'构筑方案已就绪',build_msg_imported:'导入成功并已重新评估',build_msg_exported:'已导出 JSON',build_msg_err:'请求失败: ',
    build_attr_str:'力量',build_attr_dex:'敏捷',build_attr_int:'智慧',
    build_unit_stages:'阶段',build_unit_gems:'宝石',build_unit_nodes:'节点',bstat_res_short:'火/冰/电抗',
    tab_autologin:'🔑 自动登录',
    al_win_req_title:'📐 固定窗口尺寸要求',
    al_win_req_body:'使用自动登录前，必须将《流放之路 2》游戏窗口客户区设为 <strong>{w} × {h}</strong>（16:9 窗口化或无边框全屏，Windows 显示缩放 100%），否则点击坐标会偏移。',
    al_win_btn_check:'🔄 检测当前窗口',
    al_win_btn_resize:'📐 一键调整为 {w}×{h}',
    al_win_resizing:'⏳ 正在调整游戏窗口尺寸...',
    al_win_status_matched:'✅ 当前窗口：{cw} × {ch}（已匹配）',
    al_win_status_mismatch:'⚠️ 当前窗口：{cw} × {ch}（不匹配！必须为 {rw} × {rh}）',
    al_win_status_not_found:'⚪ 未检测到运行中的游戏窗口（要求 {rw} × {rh}）',
    al_win_resize_ok:'✓ 已成功调整游戏窗口尺寸',
    al_win_resize_err:'调整窗口失败: ',
    al_win_cfg_title:'📐 固定窗口分辨率设置',
    al_lbl_req_w:'要求宽度 (px)',al_lbl_req_h:'要求高度 (px)',
    al_preset_1080:'1920×1080 (推荐)',
    al_chk_enforce_size:'窗口尺寸不匹配时自动中止，防止点偏',
    al_chk_auto_resize:'登录前自动调整游戏窗口为要求尺寸（需窗口化模式）',
    al_px_preview_fmt:'目标分辨率 {w}×{h} 换算像素：邮箱({ex},{ey}) · 密码({px},{py}) · 登录({lx},{ly}) · 角色{slot}({cx},{cy}) · 进入({plx},{ply})',
    al_calib_card_title:'🎯 一键精准坐标校准（10秒搞定）',
    al_calib_card_badge:'F2 / 中键确认 · Esc 取消',
    al_calib_card_desc:'不同客户端（官网/Steam/国服）按钮位置不同。点「🎯 拾取」后把鼠标移到游戏对应按钮上按 F2（或鼠标中键）即可自动保存精确坐标，点「👁 测试」可验证鼠标落点（不点击）。',
    al_calib_tgt_email:'邮箱输入框',al_calib_tgt_password:'密码输入框',al_calib_tgt_login:'登录按钮',
    al_calib_tgt_char1:'第1个角色',al_calib_tgt_char2:'第2个角色（算行距）',al_calib_tgt_play:'进入游戏按钮',
    al_btn_pick:'🎯 拾取',al_btn_test:'👁 测试',
    al_pick_wait:'🎯 请在 {sec} 秒内将鼠标移到游戏中的【{name}】并按 F2（或中键）确认，Esc 取消...',
    al_pick_ok:'✅ 已校准【{name}】：({px}, {py}) px',
    al_pick_cancelled:'⏹ 已取消校准【{name}】',
    al_pick_err:'❌ 校准【{name}】失败：{err}',
    al_test_running:'👁 正在移动鼠标至【{name}】...',
    al_test_ok:'👁 鼠标已移动至 ({sx}, {sy})（窗口内 {lx}, {ly}），请确认是否对准按钮',
    al_test_err:'❌ 测试【{name}】失败：{err}',
    al_notice_title:'🔒 安全与人机验证提示',
    al_notice_body:'密码仅通过 Windows DPAPI 在本机加密存储，绝不以明文保存、回传或写入日志。若 GGG / Steam 登录过程弹出图形验证码（CAPTCHA）或邮箱二次验证（2FA），自动化将自动暂停并等待你手动完成。',
    al_cfg_title:'账号与启动配置',
    al_lbl_exe:'PoE2 客户端路径 (.exe)',
    al_ph_exe:'例如 C:\\Program Files (x86)\\Grinding Gear Games\\Path of Exile 2\\PathOfExile.exe',
    al_btn_detect:'自动检测路径',al_detecting:'正在检测客户端路径...',al_detect_found:'已检测到客户端路径',al_detect_not_found:'未自动检测到客户端，请手动填写路径',
    al_lbl_args:'启动参数（可选）',al_ph_args:'例如 --nologo --waitforpreload',
    al_lbl_email:'游戏账号 / 邮箱',al_ph_email:'输入登录邮箱账号',
    al_lbl_pwd:'游戏密码',al_ph_pwd_saved:'留空则保持已加密保存的密码',al_ph_pwd_empty:'输入登录密码（本地 DPAPI 加密保存）',
    al_pwd_encrypted:'🔒 DPAPI 已加密',al_pwd_not_set:'未保存密码',al_btn_clear_pwd:'清除密码',al_pwd_cleared:'已清除保存的密码',
    al_lbl_char_name:'目标角色名（可选）',al_ph_char_name:'留空则按下方槽位序号选择',al_lbl_char_slot:'角色槽位序号 (1-24)',
    al_chk_auto_launch:'未启动时自动拉起游戏',al_chk_auto_select:'登录后自动选择人物并进入游戏',
    al_calib_summary:'点击坐标比例校准与超时设置（点击展开）',
    al_calib_hint:'所有坐标为相对游戏窗口客户区的归一化比例 (0.000 ~ 1.000)，适配任意分辨率与缩放。',
    al_calib_coords_hdr:'界面点击坐标比例 (0 ~ 1)',al_calib_timeouts_hdr:'阶段等待超时（秒）',
    al_lbl_email_x:'邮箱框 X',al_lbl_email_y:'邮箱框 Y',al_lbl_pwd_x:'密码框 X',al_lbl_pwd_y:'密码框 Y',
    al_lbl_login_x:'登录按钮 X',al_lbl_login_y:'登录按钮 Y',
    al_lbl_char_x:'角色列表 X',al_lbl_char_y0:'首行角色 Y',al_lbl_char_step:'角色行距 ΔY',
    al_lbl_play_x:'进入游戏按钮 X',al_lbl_play_y:'进入游戏按钮 Y',
    al_lbl_to_win:'等待窗口超时 (秒)',al_lbl_to_login:'等待登录超时 (秒)',al_lbl_to_char:'等待选人界面超时 (秒)',al_lbl_to_enter:'等待进图超时 (秒)',
    al_btn_save:'💾 保存配置',al_saved_ok:'✓ 配置已保存',al_save_err:'保存失败: ',
    al_run_title:'运行控制与实时状态',al_btn_dryrun:'🧪 模拟演练 (Dry-Run)',al_btn_start:'▶ 一键启动并自动登录',al_btn_stop:'⏹ 停止',
    al_obs_title:'📡 当前游戏实时状态（状态驱动，不重复输账密）',al_obs_btn_refresh:'🔄 刷新状态',al_obs_next_prefix:'下一步：',al_obs_mem_tag:'[实时内存UI]',
    al_lbl_progress:'执行进度',al_lbl_step:'当前步骤',al_step_idle:'待命，可点击模拟演练或一键启动。',
    al_logs_title:'实时运行日志',al_logs_empty:'暂无运行日志',al_polling_on:'轮询中 (600ms)',al_polling_off:'空闲',al_badge_dry:'模拟演练',al_err_prefix:'错误: ',
    al_st_Idle:'空闲',al_st_Starting:'启动中',al_st_Launching:'拉起游戏',al_st_LaunchingGame:'拉起游戏',
    al_st_WaitingForWindow:'等待游戏窗口',al_st_WaitingWindow:'等待游戏窗口',al_st_FocusingWindow:'聚焦窗口',
    al_st_EnteringCredentials:'输入凭据',al_st_FillingCredentials:'输入凭据',al_st_SubmittingLogin:'提交登录',
    al_st_LoggingIn:'正在登录',al_st_WaitingForLogin:'等待登录完成',al_st_WaitingForCharSelect:'等待选人界面',
    al_st_WaitingCharSelect:'等待选人界面',al_st_WaitingForManualVerification:'等待手动验证 (CAPTCHA/2FA)',
    al_st_ManualVerificationRequired:'需要手动验证 (CAPTCHA/2FA)',al_st_PausedForVerification:'已暂停：等待手动验证',
    al_st_Paused:'已暂停',al_st_SelectingCharacter:'选择角色',al_st_EnteringGame:'进入游戏中',
    al_st_WaitingInGame:'等待进入世界',al_st_InGame:'已进入游戏',al_st_Completed:'已完成',al_st_Succeeded:'已完成',
    al_st_Stopped:'已停止',al_st_Cancelled:'已取消',al_st_Failed:'失败',al_st_Error:'错误',
    tel_xp:'经验',tel_deaths:'死亡',tel_online:'在线',tel_reset:'重置本次',
    tel_total:'累计',tel_client:'客户端',tel_eta:'升级约',tel_last_death:'上次',tel_lost:'损失',
    lang_btn:'Switch to EN',
  },
  en:{
    title:'Radar Dashboard',connecting:'Connecting...',waiting:'Waiting for in-game...',conn_lost:'Connection lost',
    tab_entities:'Live Entities',tab_watched:'Watched',tab_database:'Database',tab_settings:'Radar Settings',
    tab_rules:'Auto-Skills',tab_scripts:'Scripts',tab_pathing:'Pathing',tab_minimap:'Minimap',tab_landmarks:'Landmarks',
    tab_gamedata:'Game Data',tab_hidden:'Hidden',tab_keybinds:'Keybinds',tab_devtest:'DevTest',tab_inspector:'Inspector',
    ph_search_meta:'Search metadata...',alive_only:'Alive only',auto_refresh:'Auto-refresh 2s',
    col_cat:'Cat',col_rarity:'Rarity',col_meta:'Metadata',col_hp:'HP',col_dist:'Dist',col_category:'Category',col_path:'Path',col_name:'Name',col_tiles:'Tiles',
    add_custom_watch:'Add Custom Watch',ph_meta_pattern:'Metadata pattern',ph_radar_nick:'Radar nickname',btn_add:'Add',
    watch_hint:'The nickname is displayed on the radar overlay next to the entity dot.',current_watched:'Current Watched',
    btn_export_json:'Export JSON',btn_import_json:'Import JSON',msg_imported:'Imported!',msg_saved:'Saved!',msg_reset:'Reset!',
    ph_search_db:'Search all game entities...',hide_junk:'Hide junk',btn_save:'Save',btn_export:'Export',btn_import:'Import',btn_reset:'Reset',
    rules_title:'Auto-Skill Rules',rules_f8_hint:'F8 also toggles in-game',
    rules_desc:'Each rule: if ALL conditions are true → press the key. Rules checked every tick. Cooldown prevents spam.',
    add_rule:'Add Rule',ph_rule_name:'Name',lbl_key:'Key:',lbl_cd:'CD:',lbl_mana_lt:'Mana<',lbl_enemies_ge:'Enemies≥',
    opt_yes:'Yes',opt_no:'No',lbl_wait:'Wait(s):',lbl_moving:'Moving:',lbl_hold_key:'Hold Key:',
    pathing_desc:'The radar auto-paths to the <b>nearest</b> entity matching any enabled target below. Press <b>F7</b> in-game to cycle targets manually.',
    ph_label:'Label',btn_cycle_next:'Cycle Next (F7)',minimap_title:'Minimap Settings',ph_search_lm:'Search landmarks...',
    devtest_warn_title:'⚠ DevTest — Game Memory Writes',
    devtest_warn_desc:'These write directly to game entity memory. <b>WILL LIKELY CRASH</b> — component byte field offsets need re-validation for the current game patch. Use at your own risk.',
    btn_gd_areas:'World Areas',btn_gd_buffs:'Buffs',btn_gd_pins:'Map Pins (current zone)',ph_search:'Search...',
    hidden_title:'Hidden Entities / Landmarks',
    hidden_desc:'Patterns listed here are hidden from the radar overlay. Supports wildcards <code>*</code> (any chars) and <code>?</code> (single char). Without wildcards, patterns match as substring.',
    ph_hidden_pat:'Pattern (e.g. AbyssCrack, *StrongBox)',keybinds_title:'Hotkey Bindings',
    keybinds_desc:'Click a key field and press any key to rebind. Click <b>Save</b> to persist. Changes take effect immediately after save.',
    btn_refresh:'Refresh',lbl_auto_refresh:'Auto-refresh',
    all:'All',watch:'Watch',nav:'Nav',inspect:'Inspect',hide:'Hide',on:'ON',off:'OFF',active:'ACTIVE',
    prompt_nick:'Nickname for radar:',no_watched:'No watched entities yet.',no_rules:'No rules. Add one below.',
    no_pathing:'No pathing targets. Add patterns above.',no_hidden:'No hidden patterns. Everything is visible on the radar.',
    loading:'Loading...',entities_unit:'entities',matches_unit:'matches',narrow_search:'Showing 200/{n}. Narrow search.',
    confirm_reset:'Reset ALL settings to defaults? This cannot be undone.',
    imported_n:'Imported {n} entries!',invalid_json:'Invalid JSON file',press_key:'... press key ...',dup_key:'duplicate!',
    select_entity:'-- Select entity --',no_comps:'No components resolved (entity may be out of range)',
    col_field:'Field',col_offset:'Offset',col_type:'Type',col_value:'Value',
    lbl_hp:'HP',lbl_mp:'MP',lbl_flask:'Flask',lbl_entities:'Entities',lbl_lvl:'Lv',lbl_town:'Town',lbl_act:'Act {n}',
    prompt_hide_ent:'Hide pattern (entities matching this will be hidden from the radar):',
    prompt_hide_lm:'Hide pattern (landmarks matching this will be hidden from the radar):',
    key_prefix:'Key: ',cd_prefix:'CD: ',boss_nearby:'Boss nearby',no_boss:'No boss',moving:'Moving',standing:'Standing',
    scripts_title:'Script Editor & Debugger (JS Campaign Automation)',script_stopped:'Stopped',script_running:'Running',script_dry:'Dry-Run',script_paused:'Paused',
    script_f6_hint:'F6 start/stop · Click line# for breakpoint · Ctrl+S save · F5 continue · F10 step',btn_new_script:'+ New',btn_del_script:'Delete',ph_script_name:'Script name (e.g. act1.js)',
    btn_validate:'✓ Check Syntax',btn_run_script:'▶ Run',btn_dry_run:'🧪 Dry-Run',btn_debug_run:'🐞 Debug',btn_stop_script:'■ Stop',script_logs_title:'Execution Logs',btn_clear_logs:'Clear',
    dbg_dry_opt:'Dry-run input (safe)',dbg_pause_entry:'Pause on entry',dbg_pause:'Pause',dbg_cont:'Continue',dbg_over:'Step Over',dbg_into:'Step Into',dbg_out:'Step Out',btn_clear_bp:'Clear BPs',
    snippets_lbl:'Snippets:',snip_plan:'+ Area Plan',snip_combat:'+ Clear Monsters',snip_landmark:'+ Move Landmark',snip_interact:'+ Interact/Exit',snip_explore:'+ Explore',snip_wait:'+ Wait Until',
    bp_count:'Breakpoints: {n}',btn_eval:'Eval',syntax_ok:'✓ Syntax OK',syntax_err:'✗ Line {l}:{c} {e}',
    live_picker_title:'Live Game Picker',picker_area:'Area',picker_pos:'Pos',picker_none:'-- No Exit/NPC --',pick_area:'+ Insert Area Check',pick_pos:'+ Insert Current Grid',pick_interact:'+ Insert Entity Interact',
    strat_title:'Strategy Runner & Offline Sim',strat_start:'▶ Start Strategy',strat_stop:'■ Stop Strategy',strat_running:'Running',strat_unavail:'Unavailable',
    sim_scenario_lbl:'Scenario:',sim_sc_clearfell:'Clearfell Campaign',sim_sc_boss:'Multi-Phase Boss',sim_sc_maze:'Narrow Corridor Maze',sim_sc_dialog:'High-DPI Town Dialog',
    sim_run_btn:'⚡ Run Offline Sim',sim_running:'Running offline simulation...',sim_done:'Sim Done',sim_fail:'Sim Failed',sim_ticks:'ticks',sim_kills:'kills',sim_quests:'quests',sim_dialogs:'dialogs',
    dbg_vars_title:'Variables & Call Stack',dbg_col_var:'Variable',dbg_col_type:'Type',dbg_col_val:'Value',repl_title:'Interactive Console (REPL)',
    ph_repl:'Eval JS expr + Enter (e.g. world.findTransitions() or paused var)',
    script_api_ref:'Script API Quick Reference (click to expand)',confirm_del_script:'Delete script {n}?',
    input_exec_title:'⌨ Input Execution Mode',
    input_mode_hybrid:'Hybrid: Background Keys (0% KB) + Coop Mouse',
    input_mode_bg:'Pure Background PostMessage (0% Hijack)',
    input_mode_fg:'Foreground Shared + Auto-Yield',
    input_mode_remote:'Remote Worker (VM/Session 0% Hijack)',
    input_restore_cursor:'Restore Cursor After Click',input_auto_focus:'Auto Focus On Start',
    input_remote_ep:'Remote Worker URL:',input_remote_token:'Token:',ph_remote_token:'Optional (X-Worker-Token)',btn_apply_test:'Apply & Test',
    input_exec_hint:'Verified live PoE2 behavior: background PostMessage supports keyboard hotkeys without stealing focus, while unfocused world mouse clicks are gated by PoE2. For full 0% host mouse+keyboard occupation, run <code>Overlay.exe --input-worker --port 7788</code> inside a VM or secondary desktop session and select Remote Worker.',
    cap_mouse_occ:'Mouse Hijack',cap_mouse_free:'0% Mouse',cap_kb_occ:'KB Hijack',cap_kb_free:'0% Keyboard',
    cap_focus_req:'Focus Required',cap_focus_mouse:'Mouse Focus Req',cap_focus_free:'No Focus Req',
    cap_bg_kb:'BG Keyboard',cap_bg_mouse:'BG Mouse',
    remote_ok:'Worker Online',remote_err:'Worker Unreachable',
    prog_plugin_lbl:'Auto-Progression Plugin (Passives/Gear/Skills)',prog_plugin_on:'ON',prog_plugin_off:'OFF',
    ca_title:'⚙ Combat Engine Automations (Live Next Tick)',
    ca_town_fullbag:'Full-Bag TP',ca_sell_town:'Town Sell',ca_disenchant_town:'Disenchant Magic/Rare',
    ca_open_chests:'Open Chests',ca_passives:'Auto Passives',ca_equip:'Auto Equip',
    ca_cut_gems:'Cut/Bind Gems',ca_consumables:'Use Stat Rewards',
    ca_loot_enabled:'Auto Loot',ca_loot_quest:'Quest',ca_loot_currency:'Currency',
    ca_loot_gems:'Gems',ca_loot_gold:'Gold',ca_loot_equip:'Equipment',ca_loot_flasks:'Flasks',
    ca_wl_lbl:'Whitelist:',ca_wl_ph:'Comma-separated always-pickup names',
    ca_bl_lbl:'Blacklist:',ca_bl_ph:'Comma-separated always-skip names',ca_save_lists:'Save Lists',
    ops_title:'⚡ Memory-Verified Atomic UI Ops (Zero Ctrl+C)',ops_refresh:'Refresh Memory',
    ops_lbl_skill:'Swap Skill:',ops_skill_ph:'Skill name/alias (e.g. Essence Drain)',
    ops_lbl_equip:'Equip Gear:',ops_equip_ph:'Bag item name (e.g. Brimstone Helm)',
    ops_lbl_gem:'Equip/Socket:',ops_gem_ph:'Bag gem name (e.g. Contagion, Swift Affliction)',ops_gem_target_ph:'Target skill for support (blank = equip active)',
    ops_lbl_engrave:'Engrave Gem:',ops_engrave_ph:'Target skill/support (e.g. Essence Drain)',ops_btn_run:'Run',
    tab_build:'Build Engine',tab_passive_tree:'🌳 Passive Tree ↗',tab_modes_runs:'🧭 Modes & Runs ↗',tab_combat_module:'⚔ Combat Module ↗',build_title:'POE2 Build Engine',build_local_badge:'Local Build Plan Only · No Game Modification',
    build_lbl_profile:'Build Profile:',build_lbl_presets:'Demo Presets:',
    build_demo_act1:'Act 1 Starter Lv5',build_demo_act2:'Act 2 Boss Lv24',build_demo_act5:'Act 5 Res Prep Lv56',build_demo_generic:'Generic Demo',
    build_btn_eval:'Evaluate',build_btn_import:'Import Character / Legacy JSON',build_btn_export_plan:'Export Plan JSON',build_btn_export_char:'Export Character JSON',
    build_import_hint:'Supports standard CharacterState JSON or legacy deadeye-plan.json (auto-migrated)',
    build_btn_pick_file:'Pick JSON File',build_import_ph:'Paste CharacterState or deadeye-plan.json here...',
    build_btn_confirm_import:'Import & Evaluate',build_btn_cancel:'Cancel',
    build_char_title:'Character State (Local Simulator)',build_lbl_char_name:'Character Name',build_lbl_level:'Level',build_lbl_act:'Act (1-6)',
    build_lbl_goal:'Goal',build_goal_clear:'Clear',build_goal_boss:'Boss',build_goal_survival:'Survival',
    build_lbl_spirit:'Spirit Max',build_lbl_avail_pass:'Available Passive Pts',build_lbl_avail_asc:'Available Ascendancy Pts',build_lbl_gold:'Gold (Respec Budget)',
    build_equipped_summary:'Equipped Slots (click to prefill comparison form):',build_no_equipped:'No equipped items yet',
    build_passive_title:'Virtual Passive Tree Allocate / Respec',build_ignore_gold:'Ignore Respec Gold',build_btn_clear_sel:'Clear Selection',
    build_passive_hint:'Click unallocated node to preview +Allocate, allocated node to preview -Respec; dashed gold = recommended target.',
    build_normal_nodes:'Normal Passive Nodes',build_asc_nodes:'Ascendancy Nodes',build_attr_choices:'Attribute Choice Overrides:',
    build_tree_verified:'Tree Verified',build_tree_unverified:'Pending Verification',
    build_sim_allowed:'Allowed',build_sim_blocked:'Blocked',build_sim_gold:'Gold Cost',build_sim_norm_delta:'Normal Pts Δ',build_sim_asc_delta:'Ascendancy Pts Δ',
    build_sim_orphans:'Orphaned Nodes',build_sim_broken:'Broken Requirements',build_sim_errors:'Errors',build_sim_warnings:'Warnings',
    build_btn_apply_local:'Apply Locally',build_applied_ok:'Applied locally and re-evaluated',
    build_equip_title:'Equipment Swap Comparison',build_btn_fill_cur:'Fill Current Slot',build_cur_equipped:'Currently Equipped',build_cur_empty:'Slot Currently Empty',
    build_eq_slot:'Slot',build_eq_name:'Candidate Name',build_eq_name_ph:'e.g. New Bow / Res Boots',
    build_eq_ilvl:'Item Level',build_eq_reqlvl:'Req Level',build_eq_type:'Item Type',
    build_eq_reqstr:'Req Str',build_eq_reqdex:'Req Dex',build_eq_reqint:'Req Int',
    build_eq_weapon_hdr:'MainHand Weapon Damage',build_eq_pmin:'Phys Min',build_eq_pmax:'Phys Max',build_eq_aps:'APS',
    build_eq_emin:'Elem Min',build_eq_emax:'Elem Max',build_eq_flatatk:'Flat Added Attack',
    build_eq_life:'+Life',build_eq_fres:'+FireRes%',build_eq_cres:'+ColdRes%',build_eq_lres:'+LightRes%',
    build_eq_ms:'+MS%',build_eq_as:'+AtkSpd%',build_eq_projspd:'+ProjSpd%',build_eq_skilllvl:'+Skill Levels',build_eq_evasion:'+Evasion',
    build_btn_compare:'Compare Swap',build_btn_equip_local:'Equip Locally',
    build_eq_verdict:'Verdict',build_eq_broken:'Newly Broken Requirements',build_eq_satisfied:'Newly Satisfied Requirements',build_eq_reasons:'Reasons',
    verdict_Upgrade:'Upgrade',verdict_Sidegrade:'Sidegrade',verdict_Downgrade:'Downgrade',verdict_BlockedByRequirements:'Blocked By Requirements',
    slot_MainHand:'MainHand',slot_OffHand:'OffHand',slot_Helm:'Helm',slot_BodyArmour:'Body Armour',slot_Gloves:'Gloves',slot_Boots:'Boots',
    slot_Amulet:'Amulet',slot_Ring1:'Ring 1',slot_Ring2:'Ring 2',slot_Belt:'Belt',slot_LifeFlask:'Life Flask',slot_ManaFlask:'Mana Flask',
    build_plan_loading:'Waiting to evaluate build plan...',build_stage_next:'Next Stage',
    bstat_attr:'Str / Dex / Int',bstat_life:'Max Life',bstat_mana:'Max Mana',bstat_es:'Energy Shield',bstat_eva_arm:'Evasion / Armour',
    bstat_res:'F / C / L / Ch Res',bstat_ms:'Move Speed',bstat_spirit:'Spirit (Used/Max)',bstat_dps:'Est. DPS',bstat_ehp:'Est. EHP',bstat_pts:'Spent (Norm/Asc)',
    build_skills_title:'Skill Classification & Supports',build_col_avail:'Available Now',build_col_next:'Next to Acquire',build_col_defer:'Deferred & Reasons',
    build_active_clear:'Clear Skills',build_active_boss:'Boss Skills',build_active_spirit:'Spirit Skills',
    build_usable_sup:'Usable Supports',build_rec_sup:'Recommended',build_blocked_sup:'Blocked Supports',build_none:'None',
    build_diff_title:'Current vs Target Build Diff',build_diff_missing_sk:'Missing Skills',build_diff_extra_sk:'Extra Skills',
    build_diff_missing_sup:'Missing Supports by Skill',build_diff_add_pass:'Passive Nodes to Add',build_diff_rm_pass:'Passive Nodes to Remove',
    build_diff_add_asc:'Ascendancy Nodes to Add',build_diff_stat_gaps:'Stat & Resistance Gaps',build_diff_changes:'Changes Since Previous Evaluation',
    build_paths_title:'Passive & Ascendancy Path Plans',build_next_pass_plans:'Next Passive Plans',build_next_asc_plans:'Next Ascendancy Plans',
    build_safe_respec:'Safe Respec Candidates',build_pts_unit:'pts',build_reachable:'Reachable',build_unreachable:'Unreachable',
    build_btn_preview_path:'Preview Path',build_btn_preview_respec:'Preview Respec',
    build_notes_title:'Gear Checkpoints · Playstyle Tips · Pending Verification & Warnings',
    build_gear_rec:'Gear Recommendations',build_playstyle:'Playstyle Tips',build_pending_ver:'Pending Verification',build_warnings:'Warnings',
    build_msg_loaded:'Build plan ready',build_msg_imported:'Imported and evaluated',build_msg_exported:'JSON exported',build_msg_err:'Error: ',
    build_attr_str:'Str',build_attr_dex:'Dex',build_attr_int:'Int',
    build_unit_stages:'stages',build_unit_gems:'gems',build_unit_nodes:'nodes',bstat_res_short:'F/C/L Res',
    tab_autologin:'🔑 Auto Login',
    al_win_req_title:'📐 Fixed Window Size Requirement',
    al_win_req_body:'Set the Path of Exile 2 client area to <strong>{w} × {h}</strong> (16:9 Windowed or Borderless Fullscreen, 100% DPI scaling) before running Auto Login, or click coordinates will miss.',
    al_win_btn_check:'🔄 Check Window',
    al_win_btn_resize:'📐 Resize Window to {w}×{h}',
    al_win_resizing:'⏳ Resizing game window...',
    al_win_status_matched:'✅ Current window: {cw} × {ch} (Matched)',
    al_win_status_mismatch:'⚠️ Current window: {cw} × {ch} (Mismatch! Must be {rw} × {rh})',
    al_win_status_not_found:'⚪ No running game window detected (requires {rw} × {rh})',
    al_win_resize_ok:'✓ Game window resized successfully',
    al_win_resize_err:'Resize failed: ',
    al_win_cfg_title:'📐 Fixed Window Resolution',
    al_lbl_req_w:'Required Width (px)',al_lbl_req_h:'Required Height (px)',
    al_preset_1080:'1920×1080 (Rec)',
    al_chk_enforce_size:'Abort login if window size mismatches',
    al_chk_auto_resize:'Auto-resize game window before login (windowed mode)',
    al_px_preview_fmt:'Target {w}×{h} pixel coords: Email({ex},{ey}) · Password({px},{py}) · Login({lx},{ly}) · Char{slot}({cx},{cy}) · Play({plx},{ply})',
    al_calib_card_title:'🎯 1-Click Point Calibration (10s Setup)',
    al_calib_card_badge:'F2 / Mid-Click Confirm · Esc Cancel',
    al_calib_card_desc:'Button positions vary across Standalone/Steam/CN clients. Click "🎯 Pick", hover over the button in-game and press F2 (or Middle Click) to calibrate automatically. Click "👁 Test" to verify cursor placement (no click).',
    al_calib_tgt_email:'Email Box',al_calib_tgt_password:'Password Box',al_calib_tgt_login:'Login Button',
    al_calib_tgt_char1:'1st Character',al_calib_tgt_char2:'2nd Character (Row Step)',al_calib_tgt_play:'Play Button',
    al_btn_pick:'🎯 Pick',al_btn_test:'👁 Test',
    al_pick_wait:'🎯 Move cursor onto [{name}] in-game within {sec}s and press F2 (or Middle Click) to confirm, Esc to cancel...',
    al_pick_ok:'✅ Calibrated [{name}]: ({px}, {py}) px',
    al_pick_cancelled:'⏹ Calibration cancelled for [{name}]',
    al_pick_err:'❌ Calibration failed for [{name}]: {err}',
    al_test_running:'👁 Moving cursor to [{name}]...',
    al_test_ok:'👁 Cursor moved to ({sx}, {sy}) (client {lx}, {ly}) — verify alignment on the button',
    al_test_err:'❌ Test failed for [{name}]: {err}',
    al_notice_title:'🔒 Security & Verification Notice',
    al_notice_body:'Your password is encrypted locally with Windows DPAPI and is never stored, returned, or logged in plaintext. If GGG/Steam displays a CAPTCHA or email 2FA code, automation pauses automatically for manual completion.',
    al_cfg_title:'Account & Launch Configuration',
    al_lbl_exe:'PoE2 Executable Path (.exe)',
    al_ph_exe:'e.g. C:\\Program Files (x86)\\Grinding Gear Games\\Path of Exile 2\\PathOfExile.exe',
    al_btn_detect:'Auto-Detect',al_detecting:'Detecting PoE2 executable...',al_detect_found:'Executable detected',al_detect_not_found:'Executable not found; please enter path manually',
    al_lbl_args:'Launch Arguments (optional)',al_ph_args:'e.g. --nologo --waitforpreload',
    al_lbl_email:'Game Account / Email',al_ph_email:'Enter account email',
    al_lbl_pwd:'Game Password',al_ph_pwd_saved:'Leave blank to keep encrypted password',al_ph_pwd_empty:'Enter password (saved encrypted via DPAPI)',
    al_pwd_encrypted:'🔒 DPAPI Encrypted',al_pwd_not_set:'No password saved',al_btn_clear_pwd:'Clear Password',al_pwd_cleared:'Saved password cleared',
    al_lbl_char_name:'Target Character Name (optional)',al_ph_char_name:'Leave blank to select by slot index',al_lbl_char_slot:'Character Slot (1-24)',
    al_chk_auto_launch:'Auto-Launch Game If Not Running',al_chk_auto_select:'Auto-Select Character & Enter Game',
    al_calib_summary:'Click Ratio Calibration & Timeouts (click to expand)',
    al_calib_hint:'All coordinates are normalized ratios (0.000 ~ 1.000) relative to the game client window, adapting to any resolution.',
    al_calib_coords_hdr:'UI Click Coordinate Ratios (0 ~ 1)',al_calib_timeouts_hdr:'Stage Wait Timeouts (sec)',
    al_lbl_email_x:'Email Field X',al_lbl_email_y:'Email Field Y',al_lbl_pwd_x:'Password Field X',al_lbl_pwd_y:'Password Field Y',
    al_lbl_login_x:'Login Button X',al_lbl_login_y:'Login Button Y',
    al_lbl_char_x:'Char List X',al_lbl_char_y0:'Char First Row Y',al_lbl_char_step:'Char Row Step ΔY',
    al_lbl_play_x:'Play Button X',al_lbl_play_y:'Play Button Y',
    al_lbl_to_win:'Window Wait Timeout (s)',al_lbl_to_login:'Login Wait Timeout (s)',al_lbl_to_char:'Char Select Timeout (s)',al_lbl_to_enter:'Enter Game Timeout (s)',
    al_btn_save:'💾 Save Config',al_saved_ok:'✓ Config saved',al_save_err:'Save failed: ',
    al_run_title:'Run Control & Live Status',al_btn_dryrun:'🧪 Dry-Run Simulation',al_btn_start:'▶ Launch & Auto-Login',al_btn_stop:'⏹ Stop',
    al_obs_title:'📡 Live Detected Game State (State-Driven, Skips Completed Steps)',al_obs_btn_refresh:'🔄 Refresh State',al_obs_next_prefix:'Next: ',al_obs_mem_tag:'[Live UI-Mem]',
    al_lbl_progress:'Progress',al_lbl_step:'Current Step',al_step_idle:'Idle. Start a Dry-Run or Launch & Auto-Login.',
    al_logs_title:'Live Execution Logs',al_logs_empty:'No execution logs yet',al_polling_on:'Polling (600ms)',al_polling_off:'Idle',al_badge_dry:'DRY-RUN',al_err_prefix:'Error: ',
    al_st_Idle:'Idle',al_st_Starting:'Starting',al_st_Launching:'Launching',al_st_LaunchingGame:'Launching Game',
    al_st_WaitingForWindow:'Waiting for Window',al_st_WaitingWindow:'Waiting for Window',al_st_FocusingWindow:'Focusing Window',
    al_st_EnteringCredentials:'Entering Credentials',al_st_FillingCredentials:'Filling Credentials',al_st_SubmittingLogin:'Submitting Login',
    al_st_LoggingIn:'Logging In',al_st_WaitingForLogin:'Waiting for Login',al_st_WaitingForCharSelect:'Waiting for Char Select',
    al_st_WaitingCharSelect:'Waiting for Char Select',al_st_WaitingForManualVerification:'Paused: Manual Verification',
    al_st_ManualVerificationRequired:'Manual Verification Needed',al_st_PausedForVerification:'Paused for Verification',
    al_st_Paused:'Paused',al_st_SelectingCharacter:'Selecting Character',al_st_EnteringGame:'Entering Game',
    al_st_WaitingInGame:'Waiting In-Game',al_st_InGame:'In-Game',al_st_Completed:'Completed',al_st_Succeeded:'Succeeded',
    al_st_Stopped:'Stopped',al_st_Cancelled:'Cancelled',al_st_Failed:'Failed',al_st_Error:'Error',
    tel_xp:'XP',tel_deaths:'Deaths',tel_online:'Online',tel_reset:'Reset Session',
    tel_total:'Total',tel_client:'Client',tel_eta:'ETA',tel_last_death:'Last',tel_lost:'Lost',
    lang_btn:'切换中文',
  }
};

const ZH_MAP={
  // Categories & Rarities & Leagues
  'Monster':'怪物','Player':'玩家','Npc':'NPC','Chest':'宝箱','Transition':'出口','Object':'物件','Other':'其他',
  'Monsters':'怪物','NPC':'NPC','Chests':'宝箱','Characters':'玩家角色','MiscellaneousObjects':'场景物件','Misc Objects':'场景物件',
  'Items':'物品','Terrain':'地形','Effects':'特效','QuestObjects':'任务物件','Quest Objects':'任务物件','Projectiles':'投射物',
  'Traps':'陷阱','Environment':'环境','Pet':'宠物','Pets':'宠物','Microtransactions':'商城外观','UI':'界面','Audio':'音频','Art':'美术资源','Shaders':'着色器',
  'Shrines':'神龛','Critters':'小动物',
  'monsters':'怪物','npc':'NPC','miscellaneousobjects':'场景物件','chests':'宝箱','characters':'玩家角色','shrines':'神龛','critters':'小动物','questobjects':'任务物件',
  'Idle':'空闲','Survival':'生存保命','HazardDodge':'规避危险','Interrupt':'打断/防卡','Combat':'自动战斗','Objective':'剧情目标','Navigation':'路径导航',
  'Normal':'普通','Magic':'魔法','Rare':'稀有','Unique':'传奇','NonMonster':'-',
  'Expedition':'先祖秘藏','Breach':'裂隙','Ritual':'祭祀','Delirium':'惊悸迷雾','Abyss':'深渊','Incursion':'穿越',
  'Legion':'军团','Betrayal':'辛迪加','Ultimatum':'致命贪婪','Sanctum':'圣所','Delve':'矿坑','Heist':'夺宝奇兵','Blight':'菌潮','Hellscape':'天灾',
  // Settings sections
  'Language':'语言设置','Visibility':'显示开关','Label Toggles (dot still shown, only text hidden)':'标签文字开关（隐藏文字但保留圆点）',
  'Visual Clutter Reduction':'画面精简与过滤','Dot Sizes':'圆点尺寸','Outline':'描边设置',
  'Font Sizes (no limit — scale up for 4K)':'字体与字号（无上限，支持 4K 放大）','Colors':'颜色配置',
  'Terrain / Map Outline':'地形与地图轮廓','Performance':'性能设置','Calibration':'地图校准',
  'Exploration Fog':'探索迷雾','Map Drawing':'地图绘制细节','Boss Highlight':'Boss 高亮',
  'Nameplate HP Bars':'世界血条（头顶）','Pathfinding':'自动寻路','Auto-Flask':'自动药剂',
  'Combat Safety & Mouse Yield':'战斗安全与鼠标手动让权',
  'Auto-Dodge Ground Hazards (AoE/Telegraphs)':'自动躲避地面技能（范围/预警/弹幕）',
  'Auto-Click Respawn on Death':'死亡后自动点击重生',
  'Prefer Respawn at Checkpoint':'重生优先选择检查点',
  'Auto-Yield on User Mouse Move (or hold Alt)':'手动移动鼠标/按住 Alt 时自动让权',
  'User Mouse Yield Cooldown (ms)':'手动鼠标让权恢复冷却 (ms)',
  'User Mouse Takeover Distance (px)':'手动接管鼠标触发距离 (px)',
  'Auto-Logout (kill game on low HP)':'低血自动强退（防死亡掉经验）',
  // Settings items
  'Interface Language':'界面语言（同步覆盖层与 F9 窗口）',
  'Monsters (all)':'显示怪物（全部）','Rare Monsters':'稀有怪物','Unique Monsters':'传奇怪物','NPCs':'显示 NPC',
  'Chests':'显示宝箱','Transitions / Exits':'传送门 / 区域出口','Other Players':'其他玩家','Landmarks':'地形地标',
  'Terrain':'可行走地形图','Status HUD (top-left)':'左上角状态栏 HUD','Watched Entity Labels':'关注实体标签',
  'Remember Entities Beyond Bubble':'记住离开视野的实体（出口/NPC/宝箱）',
  'Transition / Exit Labels':'出口文字标签','NPC Labels':'NPC 文字标签','Landmark Labels':'地标文字标签',
  'POI Labels (non-NPC)':'POI 兴趣点标签（非 NPC）','Monster Names (Rare/Unique)':'怪物名称（稀有/传奇）','Chest Type Labels':'宝箱类型标签',
  'Hide Junk (attachments, effects, cosmetics)':'隐藏杂项（特效/装饰/挂载件）','Hide Untargetable Entities':'隐藏不可选中实体',
  'Show Dead Corpses (off = cleaner map)':'显示已死亡尸体（关闭更清爽）','Show Normal (white) Monsters':'显示普通白怪',
  'Show Normal Chests (not just Rare/Unique)':'显示普通宝箱（不仅稀有/传奇）','Show Friendly Monsters (minions, allies)':'显示友方怪物（召唤物/盟友）',
  'Show Immobile Entities (speed=0, decorative)':'显示静止实体（移速=0）','Max Draw Range (0 = unlimited, grid units)':'最大绘制距离（0=无限，格）',
  'Min HP% to Show (0 = show all, hides near-dead)':'最低显示血量%（0=全部显示）','Show Distance Ring on Map':'地图显示距离圆环','Ring Radius (grid units)':'圆环半径（格）',
  'Normal Monster':'普通怪物','Magic Monster':'魔法怪物','Rare Monster':'稀有怪物','Unique Monster':'传奇怪物',
  'Chest':'宝箱','Transition':'区域出口','Player':'玩家','Watched Entity':'关注实体','Landmark':'地形地标',
  'Dot Outline Width':'圆点描边宽度','Dot Outline Color':'圆点描边颜色','Landmark Outline Width':'地标菱形线宽',
  'Font Family':'字体名称（支持中文字体如 Microsoft YaHei）','Status Bar':'状态栏字号','Transitions':'出口字号',
  'Watched Labels':'关注标签字号','HP Nameplates':'血条文字字号',
  'Overlay Opacity':'地形层透明度','Edge Color':'边界轮廓颜色','Edge Opacity':'边界透明度','Interior Opacity':'可行走区域填充透明度',
  'FPS Cap (15-360, lower = less CPU)':'帧率上限（15-360，越低越省 CPU）',
  'Auto-reset on zone change':'切换区域自动重置校准','Offset X':'X 轴偏移','Offset Y':'Y 轴偏移','Scale':'缩放倍率',
  'Show Unexplored Fog':'显示未探索迷雾','Fog Darkness':'迷雾不透明度','Fog Resolution (lower = sharper, more CPU)':'迷雾精度（越小越清晰）','Fog Cell Size':'迷雾格尺寸',
  'Map Center Y Shift':'地图中心 Y 偏移','Player Blip Size (map)':'玩家标记大小','Landmark Icon Size':'地标图标大小',
  'Path End Marker Size':'寻路终点标记大小','Click Inspect Distance (px)':'点击检查判定半径（px）',
  'Highlight Bosses (large star icon)':'高亮 Boss（大星形图标）','Boss Dot Size':'Boss 圆点尺寸',
  'Show HP Bars':'显示头顶血条','Bar Width Scale':'血条宽度倍率','Bar Height (px)':'血条高度（px）','Y Offset (negative = above)':'Y 轴偏移（负值向上）','Name Font Size':'名称字号',
  'Enable Pathfinding':'启用 A* 寻路','Show Ground Waypoints (when map closed)':'关闭大地图时显示地面路径指引','Target Pattern':'默认寻路目标关键词',
  'Path Color':'路径颜色','Path Width':'路径线宽','Max Nodes (higher = longer paths, more CPU)':'最大搜索节点数（越大路径越长）',
  'HP Threshold %':'生命药剂触发阈值 %','Mana Threshold %':'魔力药剂触发阈值 %','Life Flask Key (VK code, 0x31=1)':'生命药剂键码（0x31=1）',
  'Mana Flask Key (VK code, 0x32=2)':'魔力药剂键码（0x32=2）','Life Flask Cooldown (ms)':'生命药剂冷却（毫秒）','Mana Flask Cooldown (ms)':'魔力药剂冷却（毫秒）',
  'Enable Auto-Logout':'启用低血自动强退','HP Threshold % (quit at or below)':'强退生命阈值 %（低于等于即退出）',
  // Minimap
  'General':'基础设置','Entity Dots — Show/Hide':'实体圆点显示','Labels — Show/Hide':'小地图文字标签',
  'Show Minimap (when big map closed)':'大地图关闭时显示小地图','Size (px)':'小地图尺寸（px）','Zoom':'缩放倍率','Opacity':'不透明度',
  'Corner (topleft, topright, bottomleft, bottomright)':'停靠位置（topleft/topright/bottomleft/bottomright）',
  'Offset X (px)':'X 偏移（px）','Offset Y (px)':'Y 偏移（px）','Player Blip Size':'玩家圆点大小','Dot Scale (all dots)':'全局圆点缩放',
  'Show Monsters':'显示怪物','Show Bosses (large dot)':'显示 Boss（大圆点）','Show NPCs':'显示 NPC','Show Chests':'显示宝箱',
  'Show Transitions':'显示出口','Show Terrain':'显示地形','Show Path Line':'显示寻路线',
  'Label: Bosses':'标签：Boss','Label: Unique Monsters':'标签：传奇怪','Label: Transitions / Exits':'标签：出口',
  'Label: POI NPCs':'标签：关键 NPC','Label: Watched Entities':'标签：关注实体','Label Font Size':'标签字号',
  // Keybinds
  'Cheat: No Atlas Fog':'功能：去异界迷雾','Cheat: Reveal Map':'功能：全图高亮','Cheat: Infinite Zoom':'功能：无限视距',
  'Cheat: Enemy HP Bars':'功能：敌人血条','Cheat: Light Radius':'功能：玩家光照','Cycle Landmarks (path-to)':'切换地标寻路',
  'Cycle Entities (path-to)':'切换实体寻路','Toggle Auto-Flask':'开关自动药剂','Open Settings Panel':'打开快捷设置窗口',
  'Toggle Overlay Visibility':'显隐雷达覆盖层','Open Dashboard':'打开 Web 控制台',
  // DevTest
  'Rendering (game memory writes)':'渲染修改（写入游戏内存）','Physics & Collision':'物理与碰撞','Targeting':'目标选中',
  'Behavior':'实体行为','World Interaction':'世界交互','Entity Manipulation':'实体属性修改','Scope':'作用范围',
  'Raw Field Writes (very experimental)':'底层字段写入（高度实验性）',
  'Hide Normal Monster HP Bars':'隐藏普通怪血条','Hide Normal+Magic HP Bars':'隐藏普通+魔法怪血条','Hide ALL Monster HP Bars':'隐藏全部怪物血条',
  'Hide Buff/Debuff VFX':'隐藏 Buff/Debuff 特效','Make Normal Monsters Invisible':'隐藏普通怪模型','Force Hover Highlight':'强制悬停高亮',
  'Disable Selection Boxes':'禁用选中框','Hide Info Tooltips':'隐藏信息提示','Hide Overhead Icons':'隐藏头顶图标','Force Outline Glow':'强制轮廓发光',
  'Disable Monster Collision':'禁用怪物阻挡碰撞','Disable Push':'禁用推挤','Phase Through Terrain':'穿模通过障碍',
  'Force All Targetable':'强制全部可选中','Force All Attackable':'强制全部可攻击','Freeze Normals (speed=0)':'冻结普通怪（移速=0）',
  'Prevent Corpse Sinking':'防止尸体下沉','Instant Zone Transitions':'无延迟传送','Unblock Doors':'解除门体阻挡',
  'Unlock Chests':'解锁宝箱','Open Chests on Damage':'受击开启宝箱','Make Monsters Friendly':'怪物改为友方阵营',
  'Flag All as Boss':'全部标记为 Boss','Remove Boss Flag':'移除 Boss 标记','Scale Override (0=off)':'缩放覆盖（0=关闭）',
  'Tint R (-1=off)':'染色 R（-1=关闭）','Tint G (-1=off)':'染色 G（-1=关闭）','Tint B (-1=off)':'染色 B（-1=关闭）',
  'Label Distance (0=off)':'标签可视距离（0=关闭）','Apply to NPCs':'同时作用于 NPC','Apply to Chests':'同时作用于宝箱',
  'Hide Hover':'隐藏悬停高亮','Fade Arrows':'淡化箭头','Disable Lights':'禁用光源','Fixed Selection Size':'固定选中框大小',
  'BBox Ignore Ground':'包围盒忽略地面','Face Wind':'朝向风向','Dampen Height':'高度阻尼','Height Offset':'高度偏移',
  'Selection Height':'选中框高度','Lock Orientation':'锁定朝向','Make Flying':'设为飞行状态','Make Static':'设为静态实体',
  'Face Movement Dir':'朝向移动方向','Disable Avoidance':'禁用避让','Lock Animation':'锁定动画','Corpse Usable':'尸体可交互',
  'No Corpse Marker':'隐藏尸体标记',
};

function t(k){return (I18N[lang]&&I18N[lang][k])||I18N.en[k]||k;}
function tr(s){return lang==='zh'?(ZH_MAP[s]||s):s;}

function applyI18n(){
  document.documentElement.lang=lang==='zh'?'zh-CN':'en';
  document.title=t('title');
  document.querySelectorAll('[data-i18n]').forEach(el=>{el.innerHTML=t(el.getAttribute('data-i18n'));});
  document.querySelectorAll('[data-i18n-ph]').forEach(el=>{el.placeholder=t(el.getAttribute('data-i18n-ph'));});
  if($('langToggle'))$('langToggle').textContent=t('lang_btn');
  if(typeof lastLiveState!=='undefined'&&lastLiveState)renderStatusBar(lastLiveState);
  renderEntities();
  if(db.length)filterDb();
  if(landmarks.length)filterLandmarks();
  if(activeTab==='watched')refreshWatched();
  if(activeTab==='settings')renderSettings();
  if(activeTab==='minimap')renderMinimapSettings();
  if(activeTab==='devtest')loadDevTest();
  if(activeTab==='rules')refreshRules();
  if(activeTab==='pathing')refreshPathing();
  if(activeTab==='hidden')refreshHidden();
  if(activeTab==='keybinds')loadKeybinds();
  if($('ideBpCount'))$('ideBpCount').textContent=t('bp_count').replace('{n}',breakpoints.size);
  if(activeTab==='scripts'){
    refreshLivePicker();
    if(lastScriptStatus)renderScriptStatus(lastScriptStatus);
    if(lastStratStatus)renderStrategyStatus(lastStratStatus);
    if(lastSimResult)renderSimResult(lastSimResult);
    if(lastInputExecStatus)renderInputExecutionStatus(lastInputExecStatus);
    if(lastProgPluginStatus)renderProgressionPluginStatus(lastProgPluginStatus);
  }
  if(typeof buildState!=='undefined'){
    renderBuildProfileOptions();
    renderEqSlotOptions();
    if(buildState.character){ syncBuildCharForm(); }
    if(buildState.profile) renderBuildPassiveNodes();
    if(buildState.lastPassiveSim) renderPassiveSimResult(buildState.lastPassiveSim);
    if(buildState.lastEqCompare) renderEqCompareResult(buildState.lastEqCompare);
    if(buildState.plan) renderBuildPlan();
  }
  if(typeof refreshAutoLoginI18n==='function') refreshAutoLoginI18n();
}

async function toggleLang(){
  lang=lang==='zh'?'en':'zh';
  localStorage.setItem('poe2radar_lang',lang);
  settings.language=lang;
  applyI18n();
  refresh();
  try{await fetch('/api/settings',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({language:lang})});}catch{}
}

function showTab(name){
  activeTab=name;
  document.querySelectorAll('.tab').forEach(tb=>tb.classList.remove('active'));
  document.querySelectorAll('.panel').forEach(p=>p.classList.remove('active'));
  document.querySelector(`.tab[data-tab="${name}"]`)?.classList.add('active');
  $('tab-'+name).classList.add('active');
  if(name==='watched')refreshWatched();
  if(name==='rules')refreshRules();
  if(name==='scripts')loadScriptsTab();
  if(name==='pathing')refreshPathing();
  if(name==='landmarks')refreshLandmarks();
  if(name==='database'&&db.length===0)loadDb();
  if(name==='settings')loadSettings();
  if(name==='devtest')loadDevTest();
  if(name==='gamedata')loadGdAreas();
  if(name==='minimap')loadMinimapSettings();
  if(name==='hidden')refreshHidden();
  if(name==='keybinds'){if(!settings||!Object.keys(settings).length)loadSettings().then(loadKeybinds);else loadKeybinds();}
  if(name==='inspector'){if(!Object.keys(inspSchema).length)loadInspectorSchema();loadInspectorEntities();}
  if(name==='build'){initBuildTab();}
  if(name==='autologin'){loadAutoLoginTab();}
  else{stopAutoLoginPolling();}
}

// ── LIVE ENTITIES ──
function fmtDur(sec){
  const s=Math.max(0,Math.floor(Number(sec)||0));
  const h=Math.floor(s/3600),m=Math.floor((s%3600)/60),r=s%60;
  return `${String(h).padStart(2,'0')}:${String(m).padStart(2,'0')}:${String(r).padStart(2,'0')}`;
}
function fmtCompact(n){
  const v=Number(n)||0,a=Math.abs(v);
  if(a>=1e9)return (v/1e9).toFixed(2)+'B';
  if(a>=1e6)return (v/1e6).toFixed(2)+'M';
  if(a>=1e3)return (v/1e3).toFixed(1)+'k';
  return String(Math.round(v));
}
function fmtEta(min){
  if(min==null||!isFinite(min)||min<=0)return '';
  return min>=60?`${(min/60).toFixed(1)}h`:`${Math.max(1,Math.round(min))}m`;
}
function renderTelemetryBar(s){
  const bar=$('telemetryBar');
  if(!bar)return;
  const tel=s&&s.telemetry;
  if(!tel||(!tel.hasData&&!s.inGame)){bar.style.display='none';return;}
  bar.style.display='flex';
  const pct=Math.max(0,Math.min(100,Number(tel.levelProgressPct)||0));
  $('telLv').textContent=`Lv${tel.level||0}`;
  $('telXpFill').style.width=pct.toFixed(1)+'%';
  $('telXpPct').textContent=pct.toFixed(1)+'%';
  const rate=tel.recentXpPerHour>0?tel.recentXpPerHour:(tel.xpPerHour||0);
  const xpParts=[`+${fmtCompact(tel.sessionXpGained||0)}`,`${fmtCompact(rate)}/h`];
  if((tel.sessionXpLost||0)>0)xpParts.push(`${t('tel_lost')} -${fmtCompact(tel.sessionXpLost)}`);
  const etaStr=fmtEta(tel.etaNextLevelMinutes);
  if(etaStr)xpParts.push(`${t('tel_eta')} ${etaStr}`);
  $('telXpMeta').textContent=`(${xpParts.join(' · ')})`;
  const sd=tel.sessionDeaths||0,td=tel.totalDeaths||0;
  const dEl=$('telDeaths');
  dEl.textContent=`${sd} / ${td}`;
  dEl.className='tel-val '+(sd>0?'tel-dead':'tel-ok');
  $('telDeathMeta').textContent=tel.lastDeathArea?`(${t('tel_last_death')}: ${tel.lastDeathArea})`:'';
  $('telOnline').textContent=fmtDur(tel.sessionOnlineSeconds||0);
  $('telOnlineMeta').textContent=`(${t('tel_total')} ${fmtDur(tel.totalOnlineSeconds||0)} · ${t('tel_client')} ${fmtDur(tel.clientUptimeSeconds||0)})`;
}
async function resetTelemetrySession(){
  try{
    const res=await fetch('/api/telemetry/reset',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({includeTotals:false})});
    if(res.ok){
      const data=await res.json();
      if(lastLiveState){lastLiveState.telemetry=data;renderTelemetryBar(lastLiveState);}
    }
  }catch{}
}
function renderStatusBar(s){
  if(!s){$('status').textContent=t('waiting');renderTelemetryBar(null);return;}
  const actStr=s.act?` · ${t('lbl_act').replace('{n}',s.act)}`:'';
  const townStr=s.isTown?` · ${t('lbl_town')}`:'';
  const wpStr=s.hasWaypoint?(lang==='zh'?' · 传送点':' · WP'):'';
  const areaLbl=lang==='zh'?(s.areaNameZh||s.areaName||s.areaCode):(s.areaName||s.areaCode);
  const flaskLbl=lang==='zh'?(s.flaskZh||s.flask||'-'):(s.flask||'-');
  $('status').innerHTML=s.inGame
    ?`<span style="color:#fff">${areaLbl}</span> <span style="color:#888">(${s.areaCode}${actStr} · ${t('lbl_lvl')} ${s.areaLevel}${townStr}${wpStr})</span> | ${t('lbl_hp')} ${s.hpPct.toFixed(0)}% · ${t('lbl_mp')} ${(s.manaPct??100).toFixed(0)}% | ${t('lbl_flask')}: ${flaskLbl} | ${t('lbl_entities')}: ${s.entityCount}`
    :t('waiting');
  renderTelemetryBar(s);
}
async function refresh(){
  try{
    const s=await(await fetch('/state')).json();
    lastLiveState=s;
    renderStatusBar(s);
    const alive=$('aliveOnly').checked?'&alive=true':'';
    entities=await(await fetch('/entities?limit=1000'+alive)).json();
    renderEntities();
  }catch(e){$('status').textContent=t('conn_lost');}
}
function renderEntities(){
  const search=$('search').value.toLowerCase();
  const cats=[...new Set(entities.map(e=>e.category))];
  $('catFilters').innerHTML=['All',...cats].map(c=>
    `<button class="filter-btn ${catFilter===(c==='All'?'':c)?'active':''}" onclick="setCat('${c==='All'?'':c}')">${c==='All'?t('all'):tr(c)}</button>`).join('');
  const f=entities.filter(e=>(!catFilter||e.category===catFilter)&&(!search
    ||(e.metadata||'').toLowerCase().includes(search)
    ||(e.name||'').toLowerCase().includes(search)
    ||(e.nameZh||'').toLowerCase().includes(search)));
  $('entityBody').innerHTML=f.map(e=>{
    const dname=lang==='zh'?(e.nameZh||e.name||e.metadata):(e.name||e.metadata);
    const shortMeta=(e.metadata||'').split('/').pop().replace(/@\d+$/,'');
    const metaHint=shortMeta&&shortMeta!==dname?`<span style="color:#667;font-size:10px;margin-left:6px">${shortMeta}</span>`:'';
    const bossBadge=e.boss?`<span style="color:#f44;font-weight:bold;margin-left:4px" title="${lang==='zh'?'首领':'Boss'}">${lang==='zh'?'★ 首领':'★ Boss'}</span>`:'';
    const questBadge=e.hasQuestMarker?`<span style="color:#fc0;font-size:10px;margin-left:4px;border:1px solid #860;border-radius:3px;padding:0 3px">${lang==='zh'?'任务':'Quest'}</span>`:'';
    const openedBadge=e.opened?`<span style="color:#778;font-size:10px;margin-left:4px">${lang==='zh'?'已开':'Opened'}</span>`:'';
    return `<tr class="${e.watched?'watched':''}">
    <td><span class="cat cat-${e.category}">${tr(e.category)}</span>${bossBadge}${e.league&&e.league!=='None'?`<span style="color:#0af;font-size:10px"> ${tr(e.league)}</span>`:''}</td>
    <td><span class="rarity-${e.rarity}">${tr(e.rarity)}</span></td>
    <td class="meta-short" title="${e.metadata}">${dname}${metaHint}${questBadge}${e.locked?'<span style="color:#fa0"> 🔒</span>':''}${openedBadge}${e.large?'<span style="color:#0af"> L</span>':''}</td>
    <td>${e.hpMax>0?e.hpCur+'/'+e.hpMax:'-'}</td><td>${e.dist}</td>
    <td style="white-space:nowrap">
      ${e.watched?`<button class="btn btn-rm" onclick="rmByMeta('${esc(e.metadata)}')">-</button>`
                 :`<button class="btn btn-add" onclick="quickWatch('${esc(e.metadata)}')">${t('watch')}</button>`}
      <button class="btn" style="background:#2a4a5a;color:#5cf" onclick="navigateTo('${esc(e.metadata)}')">${t('nav')}</button>
      ${e.addr?`<button class="btn" style="background:#3a2a4a;color:#c8f" onclick="inspectFromList('${e.addr}')">${t('inspect')}</button>`:''}
      <button class="btn" style="background:#4a3a1a;color:#fa0" onclick="hideFromEntity('${esc(e.metadata)}')">${t('hide')}</button>
    </td>
  </tr>`;
  }).join('');
}
function setCat(c){catFilter=c;renderEntities();}
function filterEntities(){renderEntities();}

async function navigateTo(meta){
  const short=meta.split('/').pop().replace(/@\d+$/,'');
  await fetch('/api/settings',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({showPath:true,pathTarget:short})});
}

// ── WATCHED ──
async function quickWatch(meta){
  const parts=meta.split('/');const def=parts[parts.length-1].replace(/@\d+$/,'');
  const nick=prompt(t('prompt_nick'),def);if(nick===null)return;
  await doAdd(meta,nick||def,$('addColor').value);
}
async function addWatched(){
  const p=$('addPattern').value.trim(),l=$('addLabel').value.trim(),c=$('addColor').value;
  if(!p)return;await doAdd(p,l||p.split('/').pop(),c);$('addPattern').value='';$('addLabel').value='';
}
async function doAdd(pattern,label,color,size=7){
  await fetch('/api/watched',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({pattern,label,color,enabled:true,size})});
  refresh();refreshWatched();
}
async function rmByMeta(meta){const w=watched.find(w=>meta.includes(w.pattern));if(w)await rmWatched(w.pattern);}
async function rmWatched(pattern){await fetch('/api/watched?pattern='+encodeURIComponent(pattern),{method:'DELETE'});refreshWatched();refresh();}
async function refreshWatched(){
  watched=await(await fetch('/api/watched')).json();
  $('watchedList').innerHTML=watched.map(w=>
    `<div class="watched-item">
      <input type="color" value="${w.color}" onchange="editWatched('${esc(w.pattern)}',{color:this.value})">
      <input type="text" value="${w.label}" style="width:120px;background:#1e1e28;border:1px solid #444;color:#afc;border-radius:3px;padding:2px 6px;font-size:13px;font-weight:bold"
        onchange="editWatched('${esc(w.pattern)}',{label:this.value})">
      <input type="number" value="${w.size??7}" min="1" max="30" step="0.5" style="width:55px;background:#1e1e28;border:1px solid #444;color:#78b4ff;border-radius:3px;padding:2px 4px;font-size:12px"
        onchange="editWatched('${esc(w.pattern)}',{size:parseFloat(this.value)})">
      <div class="pattern" title="${w.pattern}">${w.pattern}</div>
      <label style="font-size:11px;color:#888;white-space:nowrap"><input type="checkbox" ${w.enabled?'checked':''} onchange="editWatched('${esc(w.pattern)}',{enabled:this.checked})"> ${t('on')}</label>
      <button class="btn btn-rm" onclick="rmWatched('${esc(w.pattern)}')">X</button>
    </div>`
  ).join('')||`<div style="color:#666;padding:8px">${t('no_watched')}</div>`;
}
async function editWatched(pattern,changes){
  const w=watched.find(w=>w.pattern===pattern);if(!w)return;
  const updated={...w,...changes};
  await fetch('/api/watched',{method:'PUT',headers:{'Content-Type':'application/json'},body:JSON.stringify(updated)});
  refreshWatched();
}
function exportWatched(){
  const blob=new Blob([JSON.stringify(watched,null,2)],{type:'application/json'});
  const a=document.createElement('a');a.href=URL.createObjectURL(blob);
  a.download='watched_entities.json';a.click();URL.revokeObjectURL(a.href);
}
async function importWatched(input){
  if(!input.files[0])return;
  const text=await input.files[0].text();
  try{
    const r=await fetch('/api/watched/import',{method:'POST',headers:{'Content-Type':'application/json'},body:text});
    const res=await r.json();
    if(res.ok){$('importMsg').textContent=t('imported_n').replace('{n}',res.imported);$('importMsg').classList.add('show');setTimeout(()=>$('importMsg').classList.remove('show'),2000);}
    else alert(res.error);
    refreshWatched();refresh();
  }catch(e){alert(t('invalid_json'));}
  input.value='';
}

// ── DATABASE ──
const JUNK_PATTERNS=['/attachments','monstermods','microtransactions','microtransations','/timelines','stashskins','/fx/','/mat/','/ao/','/epk/','/graph/','/audio/','/pet/','/clone/','playersummoned','essencemoddaemons','tormentedspirits','/daemon/','bossroomminimapicon','/environment/','hairstyles','hairtsyles','/outfits/','/runemarked','/unqiues'];
function isJunk(p){const l=p.toLowerCase();return JUNK_PATTERNS.some(j=>l.includes(j));}

async function loadDb(){$('dbCount').textContent=t('loading');db=await(await fetch('/api/database?rich=1')).json();$('dbCount').textContent=db.length+' '+t('entities_unit');filterDb();}
function normDbItem(item){
  if(typeof item==='string'){const c=getCat(item);return{path:item,cat:c,catZh:tr(c),name:item.split('/').pop(),nameZh:item.split('/').pop()};}
  return item;
}
function filterDb(){
  const s=($('dbSearch')?.value||'').toLowerCase();const cats=new Map();const hj=$('dbHideJunk')?.checked;
  const f=[];
  for(const raw of db){
    const item=normDbItem(raw);
    if(hj&&isJunk(item.path))continue;
    if(s&&!(item.path||'').toLowerCase().includes(s)
      &&!(item.name||'').toLowerCase().includes(s)
      &&!(item.nameZh||'').toLowerCase().includes(s)
      &&!(item.cat||'').toLowerCase().includes(s)
      &&!(item.catZh||'').toLowerCase().includes(s))continue;
    cats.set(item.cat,item.catZh||tr(item.cat));
    if(!dbCatFilter||item.cat===dbCatFilter)f.push(item);
  }
  const sortedCats=[...cats.entries()].sort((a,b)=>a[0].localeCompare(b[0]));
  $('dbCatFilters').innerHTML=`<button class="filter-btn ${dbCatFilter===''?'active':''}" onclick="setDbCat('')">${t('all')}</button>`+
    sortedCats.map(([c,cz])=>
      `<button class="filter-btn ${dbCatFilter===c?'active':''}" onclick="setDbCat('${esc(c)}')">${lang==='zh'?(cz||tr(c)):c}</button>`).join('');
  const show=f.slice(0,200);
  $('dbBody').innerHTML=show.map(item=>{
    const p=item.path;
    const isW=watched.some(w=>p.includes(w.pattern));
    const catLbl=lang==='zh'?(item.catZh||tr(item.cat)):item.cat;
    const nameLbl=lang==='zh'?(item.nameZh||item.name||p):(item.name||p);
    return`<tr class="${isW?'watched':''}"><td><span class="db-cat">${catLbl}</span></td>
    <td class="db-path" title="${p}"><div style="color:#e6eef8;font-weight:500">${nameLbl}</div><div style="color:#667;font-size:10px">${p}</div></td>
    <td>${isW?`<button class="btn btn-rm" onclick="rmByMeta('${esc(p)}')">-</button>`
             :`<button class="btn btn-add" onclick="dbWatch('${esc(p)}','${esc(nameLbl)}')">${t('watch')}</button>`}</td></tr>`;
  }).join('')+(f.length>200?`<tr><td colspan=3 style="color:#666">${t('narrow_search').replace('{n}',f.length)}</td></tr>`:'');
  $('dbCount').textContent=f.length+' '+t('matches_unit');
}
function setDbCat(c){dbCatFilter=c;filterDb();}
function getCat(p){const parts=p.split('/');return parts.length>=2?parts[1]:'?';}
async function dbWatch(path,label){const def=label||path.split('/').pop();const nick=prompt(t('prompt_nick'),def);if(nick===null)return;await doAdd(path,nick||def,'#ff5555');filterDb();}

// ── SETTINGS ──
const settingsDef = [
  {section:'Language',items:[
    {key:'language',label:'Interface Language',type:'select',options:[{v:'zh',l:'中文'},{v:'en',l:'English'}]},
  ]},
  {section:'Visibility',items:[
    {key:'showMonsters',label:'Monsters (all)',type:'bool'},
    {key:'showRareMonsters',label:'Rare Monsters',type:'bool'},
    {key:'showUniqueMonsters',label:'Unique Monsters',type:'bool'},
    {key:'showNpcs',label:'NPCs',type:'bool'},
    {key:'showChests',label:'Chests',type:'bool'},
    {key:'showTransitions',label:'Transitions / Exits',type:'bool'},
    {key:'showPlayers',label:'Other Players',type:'bool'},
    {key:'showLandmarks',label:'Landmarks',type:'bool'},
    {key:'showTerrain',label:'Terrain',type:'bool'},
    {key:'showStatusBar',label:'Status HUD (top-left)',type:'bool'},
    {key:'showWatchedLabels',label:'Watched Entity Labels',type:'bool'},
    {key:'persistEntities',label:'Remember Entities Beyond Bubble',type:'bool'},
  ]},
  {section:'Label Toggles (dot still shown, only text hidden)',items:[
    {key:'showTransitionLabels',label:'Transition / Exit Labels',type:'bool'},
    {key:'showNpcLabels',label:'NPC Labels',type:'bool'},
    {key:'showLandmarkLabels',label:'Landmark Labels',type:'bool'},
    {key:'showPoiLabels',label:'POI Labels (non-NPC)',type:'bool'},
    {key:'showMonsterLabels',label:'Monster Names (Rare/Unique)',type:'bool'},
    {key:'showChestLabels',label:'Chest Type Labels',type:'bool'},
  ]},
  {section:'Visual Clutter Reduction',items:[
    {key:'hideJunkEntities',label:'Hide Junk (attachments, effects, cosmetics)',type:'bool'},
    {key:'hideUntargetable',label:'Hide Untargetable Entities',type:'bool'},
    {key:'showDeadMonsters',label:'Show Dead Corpses (off = cleaner map)',type:'bool'},
    {key:'showNormalMonsters',label:'Show Normal (white) Monsters',type:'bool'},
    {key:'showNormalChests',label:'Show Normal Chests (not just Rare/Unique)',type:'bool'},
    {key:'showFriendlyEntities',label:'Show Friendly Monsters (minions, allies)',type:'bool'},
    {key:'showImmobileEntities',label:'Show Immobile Entities (speed=0, decorative)',type:'bool'},
    {key:'entityDrawRange',label:'Max Draw Range (0 = unlimited, grid units)',type:'num',min:0,max:300,step:5},
    {key:'minEntityHpPct',label:'Min HP% to Show (0 = show all, hides near-dead)',type:'num',min:0,max:50,step:5},
    {key:'showDistanceRing',label:'Show Distance Ring on Map',type:'bool'},
    {key:'distanceRingRadius',label:'Ring Radius (grid units)',type:'num',min:10,max:200,step:5},
  ]},
  {section:'Dot Sizes',items:[
    {key:'monsterDotSize',label:'Normal Monster',type:'num',min:1,max:30,step:0.5},
    {key:'magicDotSize',label:'Magic Monster',type:'num',min:1,max:30,step:0.5},
    {key:'rareDotSize',label:'Rare Monster',type:'num',min:1,max:30,step:0.5},
    {key:'uniqueDotSize',label:'Unique Monster',type:'num',min:1,max:30,step:0.5},
    {key:'npcDotSize',label:'NPC',type:'num',min:1,max:30,step:0.5},
    {key:'chestDotSize',label:'Chest',type:'num',min:1,max:30,step:0.5},
    {key:'transitionDotSize',label:'Transition',type:'num',min:1,max:30,step:0.5},
    {key:'playerDotSize',label:'Player',type:'num',min:1,max:30,step:0.5},
    {key:'watchedDotSize',label:'Watched Entity',type:'num',min:1,max:30,step:0.5},
  ]},
  {section:'Outline',items:[
    {key:'dotOutlineWidth',label:'Dot Outline Width',type:'num',min:0,max:10,step:0.5},
    {key:'dotOutlineColor',label:'Dot Outline Color',type:'color'},
    {key:'landmarkOutlineWidth',label:'Landmark Outline Width',type:'num',min:0,max:10,step:0.5},
  ]},
  {section:'Font Sizes (no limit — scale up for 4K)',items:[
    {key:'fontFamily',label:'Font Family',type:'text'},
    {key:'statusFontSize',label:'Status Bar',type:'num',min:6,max:72,step:1},
    {key:'landmarkFontSize',label:'Landmarks',type:'num',min:6,max:72,step:1},
    {key:'transitionFontSize',label:'Transitions',type:'num',min:6,max:72,step:1},
    {key:'chestFontSize',label:'Chests',type:'num',min:6,max:72,step:1},
    {key:'watchedFontSize',label:'Watched Labels',type:'num',min:6,max:72,step:1},
    {key:'nameplateFontSize',label:'HP Nameplates',type:'num',min:6,max:72,step:1},
  ]},
  {section:'Colors',items:[
    {key:'monsterColor',label:'Normal Monster',type:'color'},
    {key:'magicColor',label:'Magic Monster',type:'color'},
    {key:'rareColor',label:'Rare Monster',type:'color'},
    {key:'uniqueColor',label:'Unique Monster',type:'color'},
    {key:'npcColor',label:'NPC',type:'color'},
    {key:'chestColor',label:'Chest',type:'color'},
    {key:'transitionColor',label:'Transition',type:'color'},
    {key:'playerColor',label:'Player',type:'color'},
    {key:'landmarkColor',label:'Landmark',type:'color'},
    {key:'watchedColor',label:'Watched Entity',type:'color'},
  ]},
  {section:'Terrain / Map Outline',items:[
    {key:'terrainOpacity',label:'Overlay Opacity',type:'num',min:0,max:1,step:0.05},
    {key:'terrainEdgeColor',label:'Edge Color',type:'color'},
    {key:'terrainEdgeAlpha',label:'Edge Opacity',type:'num',min:0.1,max:1,step:0.05},
    {key:'terrainInteriorAlpha',label:'Interior Opacity',type:'num',min:0,max:0.5,step:0.02},
  ]},
  {section:'Performance',items:[
    {key:'fpsCap',label:'FPS Cap (15-360, lower = less CPU)',type:'num',min:15,max:360,step:5},
  ]},
  {section:'Calibration',items:[
    {key:'resetCalibrationOnZoneChange',label:'Auto-reset on zone change',type:'bool'},
    {key:'offsetX',label:'Offset X',type:'num',min:-50,max:50,step:0.5},
    {key:'offsetY',label:'Offset Y',type:'num',min:-50,max:50,step:0.5},
    {key:'scaleMul',label:'Scale',type:'num',min:0.3,max:3,step:0.02},
  ]},
  {section:'Exploration Fog',items:[
    {key:'showExplorationFog',label:'Show Unexplored Fog',type:'bool'},
    {key:'fogOpacity',label:'Fog Darkness',type:'num',min:0.1,max:0.9,step:0.05},
    {key:'fogGridStep',label:'Fog Resolution (lower = sharper, more CPU)',type:'num',min:1,max:8,step:1},
    {key:'fogCellScale',label:'Fog Cell Size',type:'num',min:0.05,max:0.3,step:0.01},
  ]},
  {section:'Map Drawing',items:[
    {key:'mapCenterYShift',label:'Map Center Y Shift',type:'num',min:-100,max:100,step:1},
    {key:'playerBlipSize',label:'Player Blip Size (map)',type:'num',min:1,max:15,step:0.5},

    {key:'landmarkIconSize',label:'Landmark Icon Size',type:'num',min:1,max:15,step:0.5},
    {key:'pathEndMarkerSize',label:'Path End Marker Size',type:'num',min:1,max:15,step:0.5},
    {key:'clickInspectDistance',label:'Click Inspect Distance (px)',type:'num',min:10,max:100,step:5},
  ]},
  {section:'Boss Highlight',items:[
    {key:'showBossHighlight',label:'Highlight Bosses (large star icon)',type:'bool'},
    {key:'bossDotSize',label:'Boss Dot Size',type:'num',min:3,max:15,step:0.5},
  ]},
  {section:'Nameplate HP Bars',items:[
    {key:'showNameplates',label:'Show HP Bars',type:'bool'},
    {key:'nameplateBarWidth',label:'Bar Width Scale',type:'num',min:0.3,max:3,step:0.1},
    {key:'nameplateBarHeight',label:'Bar Height (px)',type:'num',min:1,max:20,step:1},
    {key:'nameplateOffsetY',label:'Y Offset (negative = above)',type:'num',min:-100,max:50,step:1},
    {key:'nameplateFontSize',label:'Name Font Size',type:'num',min:6,max:30,step:1},
  ]},
  {section:'Pathfinding',items:[
    {key:'showPath',label:'Enable Pathfinding',type:'bool'},
    {key:'showGroundWaypoints',label:'Show Ground Waypoints (when map closed)',type:'bool'},
    {key:'pathTarget',label:'Target Pattern',type:'text'},
    {key:'pathColor',label:'Path Color',type:'color'},
    {key:'pathWidth',label:'Path Width',type:'num',min:0.5,max:8,step:0.5},
    {key:'pathMaxNodes',label:'Max Nodes (higher = longer paths, more CPU)',type:'num',min:50000,max:2000000,step:50000},
  ]},
  {section:'Combat Safety & Mouse Yield',items:[
    {key:'enableHazardDodge',label:'Auto-Dodge Ground Hazards (AoE/Telegraphs)',type:'bool'},
    {key:'enableAutoResurrect',label:'Auto-Click Respawn on Death',type:'bool'},
    {key:'resurrectPreferCheckpoint',label:'Prefer Respawn at Checkpoint',type:'bool'},
    {key:'yieldOnUserMouse',label:'Auto-Yield on User Mouse Move (or hold Alt)',type:'bool'},
    {key:'userMouseYieldMs',label:'User Mouse Yield Cooldown (ms)',type:'num',min:300,max:10000,step:100},
    {key:'userMouseThresholdPx',label:'User Mouse Takeover Distance (px)',type:'num',min:10,max:200,step:2},
  ]},
  {section:'Auto-Flask',items:[
    {key:'hpThreshold',label:'HP Threshold %',type:'num',min:5,max:95,step:5},
    {key:'manaThreshold',label:'Mana Threshold %',type:'num',min:5,max:95,step:5},
    {key:'flaskLifeKey',label:'Life Flask Key (VK code, 0x31=1)',type:'num',min:0,max:255,step:1},
    {key:'flaskManaKey',label:'Mana Flask Key (VK code, 0x32=2)',type:'num',min:0,max:255,step:1},
    {key:'flaskLifeCooldownMs',label:'Life Flask Cooldown (ms)',type:'num',min:500,max:10000,step:100},
    {key:'flaskManaCooldownMs',label:'Mana Flask Cooldown (ms)',type:'num',min:500,max:10000,step:100},
  ]},
  {section:'Auto-Logout (kill game on low HP)',items:[
    {key:'autoLogoutEnabled',label:'Enable Auto-Logout',type:'bool'},
    {key:'autoLogoutHpThreshold',label:'HP Threshold % (quit at or below)',type:'num',min:5,max:80,step:5},
  ]},
];

async function loadSettings(){
  settings=await(await fetch('/api/settings')).json();
  renderSettings();
}
function renderSettings(){
  let html='';
  for(const sec of settingsDef){
    const collapsed=sec.section.startsWith('Game Tweaks')||sec.section==='DevTest';
    const sid='sec_'+sec.section.replace(/[^a-zA-Z]/g,'');
    html+=`<div class="section"><h3 style="cursor:pointer;user-select:none" onclick="document.getElementById('${sid}').style.display=document.getElementById('${sid}').style.display==='none'?'':'none'">${collapsed?'▶':'▼'} ${tr(sec.section)}</h3><div id="${sid}" style="${collapsed?'display:none':''}">`;
    for(const item of sec.items){
      const v=settings[item.key]??'';
      html+=`<div class="setting-row"><label>${tr(item.label)}</label>`;
      if(item.type==='bool')
        html+=`<input type="checkbox" ${v?'checked':''} onchange="setSetting('${item.key}',this.checked)">`;
      else if(item.type==='select')
        html+=`<select style="background:#1e1e28;border:1px solid #444;color:#fff;padding:4px 8px;border-radius:4px" onchange="setSetting('${item.key}',this.value);if('${item.key}'==='language'){lang=this.value;localStorage.setItem('poe2radar_lang',lang);applyI18n();saveSettings();}">${item.options.map(o=>`<option value="${o.v}" ${v===o.v?'selected':''}>${o.l}</option>`).join('')}</select>`;
      else if(item.type==='color')
        html+=`<input type="color" value="${v}" onchange="setSetting('${item.key}',this.value)">`;
      else if(item.type==='text')
        html+=`<input type="text" value="${v||''}" style="width:250px" onchange="setSetting('${item.key}',this.value)" placeholder="AreaTransition, Waypoint">`;
      else if(item.type==='num')
        html+=`<input type="range" min="${item.min}" max="${item.max}" step="${item.step}" value="${v}"
          oninput="setSetting('${item.key}',parseFloat(this.value));this.nextElementSibling.textContent=this.value">
          <span class="val">${v}</span>`;
      html+=`</div>`;
    }
    html+=`</div></div>`;
  }
  $('settingsBody').innerHTML=html;
}
function setSetting(key,val){settings[key]=val;}
async function saveSettings(){
  await fetch('/api/settings',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(settings)});
  $('savedMsg').textContent=t('msg_saved');$('savedMsg').classList.add('show');setTimeout(()=>$('savedMsg').classList.remove('show'),1500);
}
function exportSettings(){
  const blob=new Blob([JSON.stringify(settings,null,2)],{type:'application/json'});
  const a=document.createElement('a');a.href=URL.createObjectURL(blob);a.download='radar_settings.json';a.click();
}
async function importSettings(e){
  const file=e.target.files[0];if(!file)return;
  const text=await file.text();
  try{
    const imported=JSON.parse(text);
    await fetch('/api/settings',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(imported)});
    await loadSettings();
    $('savedMsg').textContent=t('msg_imported');$('savedMsg').classList.add('show');setTimeout(()=>{$('savedMsg').classList.remove('show');$('savedMsg').textContent=t('msg_saved');},2000);
  }catch(ex){alert(t('invalid_json')+': '+ex.message)}
  e.target.value='';
}
async function resetSettings(){
  if(!confirm(t('confirm_reset')))return;
  await fetch('/api/settings/reset',{method:'POST'});
  await loadSettings();
  $('savedMsg').textContent=t('msg_reset');$('savedMsg').classList.add('show');setTimeout(()=>{$('savedMsg').classList.remove('show');$('savedMsg').textContent=t('msg_saved');},2000);
}

// ── AUTO-SKILLS ──
const VK_NAMES={0x31:'1',0x32:'2',0x33:'3',0x34:'4',0x35:'5',0x51:'Q',0x57:'W',0x45:'E',0x52:'R',0x54:'T'};
function vkName(k){return VK_NAMES[k]||`0x${k.toString(16).toUpperCase()}`;}
function parseKey(s){
  s=s.trim().toUpperCase();
  for(const[k,v]of Object.entries(VK_NAMES))if(v===s)return parseInt(k);
  if(s.length===1)return s.charCodeAt(0);
  if(s.startsWith('0X'))return parseInt(s,16);
  return 0x51;
}

async function refreshRules(){
  const data=await(await fetch('/api/rules')).json();
  $('rulesToggle').textContent=data.enabled?t('on'):t('off');
  $('rulesToggle').style.background=data.enabled?'#2a5a2a':'#5a2a2a';
  $('rulesList').innerHTML=data.rules.map((r,i)=>
    `<div class="watched-item" style="flex-wrap:wrap">
      <label><input type="checkbox" ${r.enabled?'checked':''} onchange="updateRule(${i},{enabled:this.checked})"></label>
      <input type="text" value="${r.name}" style="width:90px;background:#1e1e28;border:1px solid #444;color:#afc;border-radius:3px;padding:2px 6px;font-size:13px;font-weight:bold"
        onchange="updateRule(${i},{name:this.value})">
      <span style="color:#78b4ff;font-size:12px">${t('key_prefix')}${vkName(r.key)}</span>
      <span style="color:#aaa;font-size:11px">${t('cd_prefix')}${r.cooldownSec}s</span>
      ${r.hpBelow?`<span style="color:#f88;font-size:11px">HP&lt;${r.hpBelow}%</span>`:''}
      ${r.hpAbove?`<span style="color:#f88;font-size:11px">HP&gt;${r.hpAbove}%</span>`:''}
      ${r.manaBelow?`<span style="color:#88f;font-size:11px">${t('lbl_mana_lt')}${r.manaBelow}%</span>`:''}
      ${r.esBelow?`<span style="color:#8ff;font-size:11px">ES&lt;${r.esBelow}%</span>`:''}
      ${r.enemiesNearby?`<span style="color:#ff8;font-size:11px">${t('lbl_enemies_ge')}${r.enemiesNearby}</span>`:''}
      ${r.bossNearby===true?`<span style="color:#f80;font-size:11px">${t('boss_nearby')}</span>`:''}
      ${r.bossNearby===false?`<span style="color:#888;font-size:11px">${t('no_boss')}</span>`:''}
      ${r.waitSec?`<span style="color:#8f8;font-size:11px">${t('lbl_wait')}${r.waitSec}s</span>`:''}
      ${r.requireKeyHeld?`<span style="color:#c8f;font-size:11px">${t('lbl_hold_key')}${vkName(r.requireKeyHeld)}</span>`:''}
      ${r.playerMoving===true?`<span style="color:#aaf;font-size:11px">${t('moving')}</span>`:''}
      ${r.playerMoving===false?`<span style="color:#aaf;font-size:11px">${t('standing')}</span>`:''}
      <button class="btn btn-rm" style="margin-left:auto" onclick="deleteRule(${i})">X</button>
    </div>`
  ).join('')||`<div style="color:#666;padding:8px">${t('no_rules')}</div>`;
}
async function toggleRules(){await fetch('/api/rules/toggle');refreshRules();}
async function updateRule(i,changes){
  const data=await(await fetch('/api/rules')).json();
  const rule={...data.rules[i],...changes};
  await fetch('/api/rules',{method:'PUT',headers:{'Content-Type':'application/json'},body:JSON.stringify({index:i,rule})});
  refreshRules();
}
async function deleteRule(i){await fetch('/api/rules?index='+i,{method:'DELETE'});refreshRules();}
async function addRule(){
  const name=$('ruleAddName').value||'Skill';
  const key=parseKey($('ruleAddKey').value||'Q');
  const cd=parseFloat($('ruleAddCd').value)||2;
  const hp=$('ruleAddHp').value?parseFloat($('ruleAddHp').value):null;
  const mana=$('ruleAddMana').value?parseFloat($('ruleAddMana').value):null;
  const es=$('ruleAddEs').value?parseFloat($('ruleAddEs').value):null;
  const enemies=$('ruleAddEnemies').value?parseInt($('ruleAddEnemies').value):null;
  const bossVal=$('ruleAddBoss').value;
  const boss=bossVal==='true'?true:bossVal==='false'?false:null;
  const wait=$('ruleAddWait').value?parseFloat($('ruleAddWait').value):null;
  const holdKeyStr=$('ruleAddHoldKey').value;
  const holdKey=holdKeyStr?parseKey(holdKeyStr):null;
  const movingVal=$('ruleAddMoving').value;
  const moving=movingVal==='true'?true:movingVal==='false'?false:null;
  await fetch('/api/rules',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify({name,key,enabled:true,cooldownSec:cd,hpBelow:hp,manaBelow:mana,esBelow:es,enemiesNearby:enemies,bossNearby:boss,waitSec:wait,requireKeyHeld:holdKey,playerMoving:moving})});
  $('ruleAddName').value='';$('ruleAddKey').value='';$('ruleAddHoldKey').value='';refreshRules();
}

// ── PATHING ──
async function refreshPathing(){
  const data=await(await fetch('/api/pathing')).json();
  const targets=data.targets, cur=data.current;
  $('pathingList').innerHTML=targets.map((t2,i)=>
    `<div class="watched-item" style="${i===cur?'border-left:3px solid #5cf':'border-left:3px solid transparent'}">
      <label style="font-size:11px;color:#888;white-space:nowrap"><input type="checkbox" ${t2.enabled?'checked':''} onchange="editPathTarget('${esc(t2.pattern)}',{enabled:this.checked})"> </label>
      <input type="text" value="${t2.label}" style="width:120px;background:#1e1e28;border:1px solid #444;color:#afc;border-radius:3px;padding:2px 6px;font-size:13px;font-weight:bold"
        onchange="editPathTarget('${esc(t2.pattern)}',{label:this.value})">
      <div class="pattern" title="${t2.pattern}">${t2.pattern}</div>
      ${i===cur?`<span style="color:#5cf;font-size:11px;font-weight:bold">${t('active')}</span>`:''}
      <button class="btn btn-rm" onclick="rmPathTarget('${esc(t2.pattern)}')">X</button>
    </div>`
  ).join('')||`<div style="color:#666;padding:8px">${t('no_pathing')}</div>`;
}
async function addPathTarget(){
  const p=$('pathAddPattern').value.trim(),l=$('pathAddLabel').value.trim();
  if(!p)return;
  await fetch('/api/pathing',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({pattern:p,label:l||p,enabled:true})});
  $('pathAddPattern').value='';$('pathAddLabel').value='';refreshPathing();
}
async function editPathTarget(pattern,changes){
  await fetch('/api/pathing',{method:'PUT',headers:{'Content-Type':'application/json'},body:JSON.stringify({pattern,...changes})});
  refreshPathing();
}
async function rmPathTarget(pattern){
  await fetch('/api/pathing?pattern='+encodeURIComponent(pattern),{method:'DELETE'});refreshPathing();
}
async function cyclePathTarget(){
  await fetch('/api/pathing/cycle');refreshPathing();
}

// ── LANDMARKS ──
async function refreshLandmarks(){landmarks=await(await fetch('/landmarks')).json();filterLandmarks();}
function filterLandmarks(){
  const s=($('lmSearch')?.value||'').toLowerCase();
  $('lmBody').innerHTML=landmarks.filter(l=>!s
    ||(l.name||'').toLowerCase().includes(s)
    ||(l.nameZh||'').toLowerCase().includes(s)
    ||(l.path||'').toLowerCase().includes(s))
    .map(l=>{
      const dname=lang==='zh'?(l.nameZh||l.name):l.name;
      return `<tr><td title="${(l.name||'').replace(/"/g,'&quot;')}">${dname}</td><td class="meta-short" title="${l.path}">${l.path}</td><td>${l.tiles}</td><td>${l.dist}</td>
      <td><button class="btn" style="background:#4a3a1a;color:#fa0" onclick="hideFromLandmark('${esc(l.name)}','${esc(l.path)}')">${t('hide')}</button></td></tr>`;
    }).join('');
}

// ── DevTest ──
const devtestDef = [
  {section:'Rendering (game memory writes)',items:[
    {key:'tweakHideNormalLifeBars',label:'Hide Normal Monster HP Bars',type:'bool'},
    {key:'tweakHideMagicLifeBars',label:'Hide Normal+Magic HP Bars',type:'bool'},
    {key:'tweakHideAllLifeBars',label:'Hide ALL Monster HP Bars',type:'bool'},
    {key:'tweakHideBuffVisuals',label:'Hide Buff/Debuff VFX',type:'bool'},
    {key:'tweakHideNormalRendering',label:'Make Normal Monsters Invisible',type:'bool'},
    {key:'tweakForceShowHover',label:'Force Hover Highlight',type:'bool'},
    {key:'tweakDisableSelectionBoxes',label:'Disable Selection Boxes',type:'bool'},
    {key:'tweakHideInfoDisplay',label:'Hide Info Tooltips',type:'bool'},
    {key:'tweakHideTalismanIcons',label:'Hide Overhead Icons',type:'bool'},
    {key:'tweakForceOutline',label:'Force Outline Glow',type:'bool'},
  ]},
  {section:'Physics & Collision',items:[
    {key:'tweakDisableMonsterBlocking',label:'Disable Monster Collision',type:'bool'},
    {key:'tweakDisableMonsterPush',label:'Disable Push',type:'bool'},
    {key:'tweakEnablePhaseThrough',label:'Phase Through Terrain',type:'bool'},
  ]},
  {section:'Targeting',items:[
    {key:'tweakForceAllTargetable',label:'Force All Targetable',type:'bool'},
    {key:'tweakForceAllAttackable',label:'Force All Attackable',type:'bool'},
  ]},
  {section:'Behavior',items:[
    {key:'tweakFreezeNormalMonsters',label:'Freeze Normals (speed=0)',type:'bool'},
    {key:'tweakPreventCorpseSinking',label:'Prevent Corpse Sinking',type:'bool'},
  ]},
  {section:'World Interaction',items:[
    {key:'tweakInstantTransitions',label:'Instant Zone Transitions',type:'bool'},
    {key:'tweakUnblockDoors',label:'Unblock Doors',type:'bool'},
    {key:'tweakUnlockChests',label:'Unlock Chests',type:'bool'},
    {key:'tweakOpenChestsOnDamage',label:'Open Chests on Damage',type:'bool'},
  ]},
  {section:'Entity Manipulation',items:[
    {key:'tweakSwapTeamToFriendly',label:'Make Monsters Friendly',type:'bool'},
    {key:'tweakMakeAllBoss',label:'Flag All as Boss',type:'bool'},
    {key:'tweakRemoveBossFlag',label:'Remove Boss Flag',type:'bool'},
    {key:'tweakEntityScale',label:'Scale Override (0=off)',type:'num',min:0,max:5,step:0.1},
    {key:'tweakEntityColorR',label:'Tint R (-1=off)',type:'num',min:-1,max:2,step:0.1},
    {key:'tweakEntityColorG',label:'Tint G (-1=off)',type:'num',min:-1,max:2,step:0.1},
    {key:'tweakEntityColorB',label:'Tint B (-1=off)',type:'num',min:-1,max:2,step:0.1},
    {key:'tweakLabelViewDistance',label:'Label Distance (0=off)',type:'num',min:0,max:500,step:10},
  ]},
  {section:'Scope',items:[
    {key:'tweakApplyToNpcs',label:'Apply to NPCs',type:'bool'},
    {key:'tweakApplyToChests',label:'Apply to Chests',type:'bool'},
  ]},
  {section:'Raw Field Writes (very experimental)',items:[
    {key:'tweakDevHideHover',label:'Hide Hover',type:'bool'},
    {key:'tweakDevFadeArrows',label:'Fade Arrows',type:'bool'},
    {key:'tweakDevDisableLight',label:'Disable Lights',type:'bool'},
    {key:'tweakDevFixedSelectionSize',label:'Fixed Selection Size',type:'bool'},
    {key:'tweakDevBBoxIgnoreGround',label:'BBox Ignore Ground',type:'bool'},
    {key:'tweakDevFaceWindDirection',label:'Face Wind',type:'bool'},
    {key:'tweakDevDampenHeight',label:'Dampen Height',type:'bool'},
    {key:'tweakDevHeightOffset',label:'Height Offset',type:'num',min:-200,max:200,step:5},
    {key:'tweakDevSelectionHeightOverride',label:'Selection Height',type:'num',min:0,max:500,step:10},
    {key:'tweakDevLockOrientation',label:'Lock Orientation',type:'bool'},
    {key:'tweakDevMakeFlying',label:'Make Flying',type:'bool'},
    {key:'tweakDevMakeStatic',label:'Make Static',type:'bool'},
    {key:'tweakDevFaceMovementDir',label:'Face Movement Dir',type:'bool'},
    {key:'tweakDevAvoidOthers',label:'Disable Avoidance',type:'bool'},
    {key:'tweakDevLockAnimation',label:'Lock Animation',type:'bool'},
    {key:'tweakDevCorpseUsable',label:'Corpse Usable',type:'bool'},
    {key:'tweakDevNoCorpseMarker',label:'No Corpse Marker',type:'bool'},
  ]},
];
function loadDevTest(){
  let html='';
  for(const sec of devtestDef){
    html+=`<div class="section"><h3 style="color:#f88">${tr(sec.section)}</h3>`;
    for(const item of sec.items){
      const v=settings[item.key]??'';
      html+=`<div class="setting-row"><label>${tr(item.label)}</label>`;
      if(item.type==='bool')
        html+=`<input type="checkbox" ${v?'checked':''} onchange="setSetting('${item.key}',this.checked)">`;
      else if(item.type==='num')
        html+=`<input type="range" min="${item.min}" max="${item.max}" step="${item.step}" value="${v}"
          oninput="setSetting('${item.key}',parseFloat(this.value));this.nextElementSibling.textContent=this.value">
          <span class="val">${v}</span>`;
      html+=`</div>`;
    }
    html+=`</div>`;
  }
  $('devtestBody').innerHTML=html;
}

// ── Game Data ──
let gdData=[], gdMode='areas';
async function loadGdAreas(){
  gdMode='areas';
  const s=$('gdSearch')?.value||'';
  gdData=await(await fetch(`/api/gamedata/areas?search=${encodeURIComponent(s)}`)).json();
  renderGd();
}
async function loadGdBuffs(){
  gdMode='buffs';
  const s=$('gdSearch')?.value||'';
  gdData=await(await fetch(`/api/gamedata/buffs?search=${encodeURIComponent(s)}&limit=500`)).json();
  renderGd();
}
async function loadGdPins(){
  gdMode='pins';
  const data=await(await fetch('/api/gamedata/pins')).json();
  gdData=data.pins||[];
  $('gdResults').innerHTML=`<h3 style="color:#0af">${data.area} — ${gdData.length} pins</h3>`+
    (gdData.length?`<table style="width:100%"><thead><tr><th>Name</th><th>ID</th><th>Type</th></tr></thead><tbody>`+
    gdData.map(p=>`<tr><td>${p.name}</td><td style="color:#888">${p.id}</td><td>${p.type}</td></tr>`).join('')+
    '</tbody></table>':'<p style="color:#888">No map pins for this zone</p>');
}
function searchGameData(){
  if(gdMode==='areas')loadGdAreas();
  else if(gdMode==='buffs')loadGdBuffs();
}
function renderGd(){
  if(gdMode==='areas'){
    $('gdResults').innerHTML=`<p style="color:#888">${gdData.length} areas</p><table style="width:100%"><thead><tr><th>Code</th><th>Name</th><th>Act</th><th>Lvl</th><th>Town</th><th>WP</th></tr></thead><tbody>`+
      gdData.map(a=>`<tr><td style="color:#0af">${a.code}</td><td>${a.name}</td><td>${a.act}</td><td>${a.level}</td><td>${a.town?'Yes':''}</td><td>${a.waypoint?'Yes':''}</td></tr>`).join('')+
      '</tbody></table>';
  } else if(gdMode==='buffs'){
    $('gdResults').innerHTML=`<p style="color:#888">${gdData.length} buffs</p><table style="width:100%"><thead><tr><th>ID</th><th>Name</th><th>Description</th></tr></thead><tbody>`+
      gdData.map(b=>`<tr><td style="color:#888;font-size:10px">${b.id}</td><td style="color:#0af">${b.name}</td><td style="font-size:11px">${b.description||''}</td></tr>`).join('')+
      '</tbody></table>';
  }
}

// ── MINIMAP ──
const minimapDef = [
  {section:'General',items:[
    {key:'showMinimap',label:'Show Minimap (when big map closed)',type:'bool'},
    {key:'minimapSize',label:'Size (px)',type:'num',min:100,max:500,step:10},
    {key:'minimapScale',label:'Zoom',type:'num',min:0.1,max:2,step:0.05},
    {key:'minimapOpacity',label:'Opacity',type:'num',min:0.2,max:1,step:0.05},
    {key:'minimapPosition',label:'Corner (topleft, topright, bottomleft, bottomright)',type:'text'},
    {key:'minimapOffsetX',label:'Offset X (px)',type:'num',min:-2000,max:2000,step:5},
    {key:'minimapOffsetY',label:'Offset Y (px)',type:'num',min:-2000,max:2000,step:5},
    {key:'minimapPlayerBlipSize',label:'Player Blip Size',type:'num',min:1,max:10,step:0.5},
    {key:'minimapDotScale',label:'Dot Scale (all dots)',type:'num',min:0.3,max:3,step:0.1},
  ]},
  {section:'Entity Dots — Show/Hide',items:[
    {key:'minimapShowMonsters',label:'Show Monsters',type:'bool'},
    {key:'minimapShowBosses',label:'Show Bosses (large dot)',type:'bool'},
    {key:'minimapShowNpcs',label:'Show NPCs',type:'bool'},
    {key:'minimapShowChests',label:'Show Chests',type:'bool'},
    {key:'minimapShowTransitions',label:'Show Transitions',type:'bool'},
    {key:'minimapShowTerrain',label:'Show Terrain',type:'bool'},
    {key:'minimapShowPath',label:'Show Path Line',type:'bool'},
  ]},
  {section:'Labels — Show/Hide',items:[
    {key:'minimapLabelBoss',label:'Label: Bosses',type:'bool'},
    {key:'minimapLabelUnique',label:'Label: Unique Monsters',type:'bool'},
    {key:'minimapLabelTransition',label:'Label: Transitions / Exits',type:'bool'},
    {key:'minimapLabelNpc',label:'Label: POI NPCs',type:'bool'},
    {key:'minimapLabelWatched',label:'Label: Watched Entities',type:'bool'},
    {key:'minimapLabelFontSize',label:'Label Font Size',type:'num',min:6,max:36,step:1},
  ]},
];
async function loadMinimapSettings(){
  if(!settings||!Object.keys(settings).length) settings=await(await fetch('/api/settings')).json();
  renderMinimapSettings();
}
function renderMinimapSettings(){
  let html='';
  for(const sec of minimapDef){
    html+=`<div class="section"><h3>${tr(sec.section)}</h3>`;
    for(const item of sec.items){
      const v=settings[item.key]??'';
      html+=`<div class="setting-row"><label>${tr(item.label)}</label>`;
      if(item.type==='bool')
        html+=`<input type="checkbox" ${v?'checked':''} onchange="setSetting('${item.key}',this.checked)">`;
      else if(item.type==='color')
        html+=`<input type="color" value="${v}" onchange="setSetting('${item.key}',this.value)">`;
      else if(item.type==='text')
        html+=`<input type="text" value="${v||''}" style="width:250px" onchange="setSetting('${item.key}',this.value)">`;
      else if(item.type==='num')
        html+=`<input type="range" min="${item.min}" max="${item.max}" step="${item.step}" value="${v}"
          oninput="setSetting('${item.key}',parseFloat(this.value));this.nextElementSibling.textContent=this.value">
          <span class="val">${v}</span>`;
      html+=`</div>`;
    }
    html+=`</div>`;
  }
  $('minimapSettingsBody').innerHTML=html;
}

// ── HIDDEN ENTITIES ──
let hiddenPatterns=[];
async function refreshHidden(){
  hiddenPatterns=await(await fetch('/api/hidden')).json();
  $('hiddenList').innerHTML=hiddenPatterns.map(p=>
    `<div class="watched-item">
      <span style="font-family:monospace;font-size:13px;color:#fa0;flex:1">${p}</span>
      <button class="btn btn-rm" onclick="removeHidden('${esc(p)}')">X</button>
    </div>`
  ).join('')||`<div style="color:#666;padding:8px">${t('no_hidden')}</div>`;
}
async function addHidden(){
  const p=$('hiddenAddPattern').value.trim();
  if(!p)return;
  await fetch('/api/hidden',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({pattern:p})});
  $('hiddenAddPattern').value='';
  refreshHidden();refresh();
}
async function removeHidden(pattern){
  await fetch('/api/hidden?pattern='+encodeURIComponent(pattern),{method:'DELETE'});
  refreshHidden();refresh();
}
function hideFromEntity(meta){
  const parts=meta.split('/');
  const short=parts[parts.length-1].replace(/@\d+$/,'');
  const pattern=prompt(t('prompt_hide_ent'),short);
  if(pattern===null||!pattern.trim())return;
  fetch('/api/hidden',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({pattern:pattern.trim()})})
    .then(()=>{refresh();});
}
function hideFromLandmark(name,path){
  const pattern=prompt(t('prompt_hide_lm'),name);
  if(pattern===null||!pattern.trim())return;
  fetch('/api/hidden',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({pattern:pattern.trim()})})
    .then(()=>{refreshLandmarks();});
}

function inspectFromList(addr){
  showTab('inspector');
  setTimeout(()=>{
    $('inspEntity').value=addr;
    inspSelectedAddr=addr;
    inspectEntity();
  },100);
}

// ── Inspector ──
let inspEntities=[], inspTimer=null, inspSelectedAddr='';
async function loadInspectorEntities(){
  try{
    const data=await(await fetch('/entities?limit=999')).json();
    inspEntities=data;
    const sel=$('inspEntity');
    sel.innerHTML=`<option value="">${t('select_entity')}</option>`+
      data.map(e=>`<option value="${e.addr}">[${tr(e.category)}] ${e.name||e.metadata.split('/').pop()} (${e.addr})${e.boss?' ★':''}${e.locked?' 🔒':''}</option>`).join('');
    $('inspStatus').textContent=`${data.length} ${t('entities_unit')}`;
  }catch(ex){$('inspStatus').textContent='Error: '+ex.message}
}
let inspSchema={};
async function loadInspectorSchema(){
  try{
    const comps=await(await fetch('/api/inspect/components')).json();
    if(Array.isArray(comps)){
      for(const c of comps){
        const s=await(await fetch(`/api/inspect/schema?component=${c.name}`)).json();
        if(s.fields) inspSchema[c.name]={};
        for(const f of (s.fields||[])) inspSchema[c.name][f.name]={offset:f.offset,type:f.type,verified:f.verified,notes:f.notes};
      }
    }
  }catch{}
}
async function inspectEntity(){
  const addr=$('inspEntity').value;
  if(!addr){$('inspResults').innerHTML='';$('inspComponents').innerHTML='';return}
  inspSelectedAddr=addr;
  try{
    const data=await(await fetch(`/api/inspect?entity=${addr}`)).json();
    if(data.error){$('inspResults').innerHTML=`<p style="color:#f66">${data.error}</p>`;return}
    const comps=Object.keys(data.components||{});
    const compCount=comps.length;
    const fieldCount=comps.reduce((s,c)=>s+Object.keys(data.components[c]||{}).length,0);
    $('inspComponents').innerHTML=`<span style="color:#888;font-size:11px">${compCount} components, ${fieldCount} fields</span> `+
      comps.map(c=>`<span style="background:#333;padding:2px 8px;border-radius:4px;cursor:pointer;font-size:11px" onclick="scrollToComp('${c}')">${c}</span>`).join('');
    let html='';
    for(const[name,fields]of Object.entries(data.components||{})){
      const fc=Object.keys(fields||{}).length;
      html+=`<h3 id="insp-${name}" style="margin:12px 0 4px;color:#0af">${name} <span style="color:#666;font-size:11px">(${fc} fields)</span></h3>`;
      const schema=inspSchema[name]||{};
      html+=`<table style="width:100%"><thead><tr><th style="text-align:left">${t('col_field')}</th><th>${t('col_offset')}</th><th>${t('col_type')}</th><th>${t('col_value')}</th></tr></thead><tbody>`;
      for(const[fn,fv]of Object.entries(fields||{})){
        const s=schema[fn]||{};
        const nonZero=fv!==null&&fv!==0&&fv!==false;
        const style=nonZero?'color:#eee':'color:#555';
        const val=fv===null?'<span style="color:#444">null</span>':typeof fv==='object'?`<span style="color:#8af">${JSON.stringify(fv)}</span>`:`<b style="${style}">${fv}</b>`;
        const verified=s.verified?'<span style="color:#4f4" title="Verified">&#10003;</span>':'';
        const notes=s.notes?` <span style="color:#666;font-size:10px" title="${s.notes}">[?]</span>`:'';
        html+=`<tr><td style="color:#aaa">${fn}${verified}${notes}</td><td style="color:#666;font-size:10px">${s.offset||''}</td><td style="color:#666;font-size:10px">${s.type||''}</td><td>${val}</td></tr>`;
      }
      html+='</tbody></table>';
    }
    $('inspResults').innerHTML=html||`<p style="color:#888">${t('no_comps')}</p>`;
  }catch(ex){$('inspResults').innerHTML=`<p style="color:#f66">${ex.message}</p>`}
}
function scrollToComp(name){const el=document.getElementById('insp-'+name);if(el)el.scrollIntoView({behavior:'smooth'})}
function inspAutoTick(){
  if($('inspAutoRefresh')?.checked && inspSelectedAddr && document.getElementById('tab-inspector')?.classList.contains('active'))
    inspectEntity();
}

// ── KEYBINDS ──
const keybindsDef=[
  {key:'keyCheat1',label:'Cheat: No Atlas Fog',def:0x70},
  {key:'keyCheat2',label:'Cheat: Reveal Map',def:0x71},
  {key:'keyCheat3',label:'Cheat: Infinite Zoom',def:0x72},
  {key:'keyCheat4',label:'Cheat: Enemy HP Bars',def:0x73},
  {key:'keyCheat5',label:'Cheat: Light Radius',def:0x74},
  {key:'keyCycleLandmarks',label:'Cycle Landmarks (path-to)',def:0x75},
  {key:'keyCycleEntities',label:'Cycle Entities (path-to)',def:0x76},
  {key:'keyAutoFlask',label:'Toggle Auto-Flask',def:0x77},
  {key:'keySettings',label:'Open Settings Panel',def:0x78},
  {key:'keyToggleOverlay',label:'Toggle Overlay Visibility',def:0x79},
  {key:'keyDashboard',label:'Open Dashboard',def:0x7A},
];
const VK_DISPLAY={0x70:'F1',0x71:'F2',0x72:'F3',0x73:'F4',0x74:'F5',0x75:'F6',0x76:'F7',0x77:'F8',0x78:'F9',0x79:'F10',0x7A:'F11',0x7B:'F12',
  0x31:'1',0x32:'2',0x33:'3',0x34:'4',0x35:'5',0x36:'6',0x37:'7',0x38:'8',0x39:'9',0x30:'0',
  0x41:'A',0x42:'B',0x43:'C',0x44:'D',0x45:'E',0x46:'F',0x47:'G',0x48:'H',0x49:'I',0x4A:'J',
  0x4B:'K',0x4C:'L',0x4D:'M',0x4E:'N',0x4F:'O',0x50:'P',0x51:'Q',0x52:'R',0x53:'S',0x54:'T',
  0x55:'U',0x56:'V',0x57:'W',0x58:'X',0x59:'Y',0x5A:'Z',
  0x60:'Num0',0x61:'Num1',0x62:'Num2',0x63:'Num3',0x64:'Num4',0x65:'Num5',0x66:'Num6',0x67:'Num7',0x68:'Num8',0x69:'Num9',
  0x6A:'Num*',0x6B:'Num+',0x6D:'Num-',0x6E:'Num.',0x6F:'Num/',
  0xBE:'.',0xBC:',',0xBA:';',0xBF:'/',0xC0:'`',0xDB:'[',0xDD:']',0xDC:'\\\\',0xDE:"'",0xBD:'-',0xBB:'='};
function vkDisplay(code){return VK_DISPLAY[code]||('0x'+code.toString(16).toUpperCase());}
function loadKeybinds(){
  if(!settings||!Object.keys(settings).length)return;
  let html='';
  const seen={};
  for(const kb of keybindsDef){
    const vk=settings[kb.key]??kb.def;
    if(seen[vk])seen[vk].push(kb.key);else seen[vk]=[kb.key];
  }
  for(const kb of keybindsDef){
    const vk=settings[kb.key]??kb.def;
    const dup=seen[vk]&&seen[vk].length>1;
    html+=`<div class="setting-row">
      <label>${tr(kb.label)}</label>
      <input type="text" readonly value="${vkDisplay(vk)}" id="kb_${kb.key}"
        style="width:80px;text-align:center;cursor:pointer;background:#1e1e28;border:1px solid ${dup?'#f55':'#555'};color:#78b4ff;font-weight:bold"
        onfocus="this.value=t('press_key');this.style.borderColor='#78b4ff'"
        onkeydown="captureKey(event,'${kb.key}');return false"
        onblur="this.value=vkDisplay(settings['${kb.key}']??${kb.def});this.style.borderColor='#555'">
      <span style="color:#666;font-size:11px;margin-left:8px">VK: 0x${vk.toString(16).toUpperCase()}</span>
      ${dup?`<span style="color:#f55;font-size:11px;margin-left:4px">${t('dup_key')}</span>`:''}
    </div>`;
  }
  $('keybindsBody').innerHTML=html;
}
function captureKey(e,settingKey){
  e.preventDefault();e.stopPropagation();
  const vk=e.keyCode;
  settings[settingKey]=vk;
  const el=$('kb_'+settingKey);
  el.value=vkDisplay(vk);
  el.style.borderColor='#5f5';
  setTimeout(()=>{el.style.borderColor='#555';el.blur();loadKeybinds();},300);
}
async function saveKeybinds(){
  await fetch('/api/settings',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(settings)});
  $('kbSavedMsg').classList.add('show');setTimeout(()=>$('kbSavedMsg').classList.remove('show'),1500);
}

// ── SCRIPTS & CUSTOM IDE DEBUGGER ──
let scriptFiles=[], currentScript='', scriptEditorDirty=false, breakpoints=new Set(), dbgCurrentLine=0, dbgErrorLine=0, lastLiveState=null, lastScriptStatus=null, lastStratStatus=null, lastSimResult=null, lastInputExecStatus=null, lastProgPluginStatus=null;

const JS_KW=new Set(['const','let','var','function','return','if','else','for','while','do','break','continue','switch','case','default','try','catch','finally','throw','new','typeof','instanceof','in','of','true','false','null','undefined','async','await']);
const JS_API=new Set(['game','player','world','nav','combat','input','ui','quest','build','loot','script','log','sleep','waitUntil','isRunning']);

function escHtml(s){return s.replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;');}
function highlightLine(raw){
  let out='', i=0, n=raw.length;
  while(i<n){
    const ch=raw[i];
    if(ch==='/' && raw[i+1]==='/'){ out+=`<span class="tok-com">${escHtml(raw.slice(i))}</span>`; break; }
    if(ch==='"' || ch==="'" || ch==='`'){
      let j=i+1; while(j<n && raw[j]!==ch){ if(raw[j]==='\\') j++; j++; }
      out+=`<span class="tok-str">${escHtml(raw.slice(i,j+1))}</span>`; i=j+1; continue;
    }
    if(/[0-9]/.test(ch) && (i===0 || !/[A-Za-z0-9_$]/.test(raw[i-1]))){
      let j=i; while(j<n && /[0-9a-fA-Fx.]/.test(raw[j])) j++;
      out+=`<span class="tok-num">${escHtml(raw.slice(i,j))}</span>`; i=j; continue;
    }
    if(/[A-Za-z_$]/.test(ch)){
      let j=i; while(j<n && /[A-Za-z0-9_$]/.test(raw[j])) j++;
      const word=raw.slice(i,j);
      if(word==='debugger') out+=`<span class="tok-dbg">debugger</span>`;
      else if(JS_KW.has(word)) out+=`<span class="tok-kw">${word}</span>`;
      else if(JS_API.has(word)) out+=`<span class="tok-api">${word}</span>`;
      else out+=escHtml(word);
      i=j; continue;
    }
    out+=escHtml(ch); i++;
  }
  return out || ' ';
}
function renderEditorOverlay(){
  const ed=$('scriptEditor'), hl=$('scriptHighlight'), gt=$('scriptGutter');
  if(!ed||!hl||!gt) return;
  const lines=ed.value.split('\n');
  let hlHtml='', gtHtml='';
  for(let idx=0;idx<lines.length;idx++){
    const ln=idx+1;
    const isBp=breakpoints.has(ln);
    const isCur=dbgCurrentLine===ln;
    const isErr=dbgErrorLine===ln;
    const cls=isCur?'hl-line-cur':(isErr?'hl-line-err':'');
    const content=highlightLine(lines[idx]);
    hlHtml+=(cls?`<span class="${cls}">${content}</span>`:content)+'\n';
    gtHtml+=`<div class="ide-ln${isBp?' bp':''}${isCur?' cur':''}${isErr?' err':''}" onclick="toggleBp(${ln})" title="Line ${ln}"><span class="bp-dot"></span><span>${ln}</span></div>`;
  }
  hl.innerHTML=hlHtml;
  gt.innerHTML=gtHtml;
  syncEditorScroll();
  $('ideBpCount').textContent=t('bp_count').replace('{n}',breakpoints.size);
}
function syncEditorScroll(){
  const ed=$('scriptEditor'), hl=$('scriptHighlight'), gt=$('scriptGutter');
  if(!ed||!hl||!gt) return;
  hl.scrollTop=ed.scrollTop; hl.scrollLeft=ed.scrollLeft;
  gt.scrollTop=ed.scrollTop;
}
function updateCursorPos(){
  const ed=$('scriptEditor'); if(!ed) return;
  const before=ed.value.slice(0, ed.selectionStart);
  const parts=before.split('\n');
  $('ideCursor').textContent=`Ln ${parts.length}, Col ${parts[parts.length-1].length+1}`;
}
async function toggleBp(ln){
  if(breakpoints.has(ln)) breakpoints.delete(ln); else breakpoints.add(ln);
  renderEditorOverlay();
  try{await fetch('/api/scripts/debug/breakpoints',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({breakpoints:[...breakpoints]})});}catch{}
}
async function clearBreakpoints(){
  breakpoints.clear(); renderEditorOverlay();
  try{await fetch('/api/scripts/debug/breakpoints',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({breakpoints:[]})});}catch{}
}
function insertAtCursor(snippet){
  const ed=$('scriptEditor'); if(!ed) return;
  const s=ed.selectionStart, e=ed.selectionEnd;
  ed.value=ed.value.substring(0,s)+snippet+ed.value.substring(e);
  ed.selectionStart=ed.selectionEnd=s+snippet.length;
  scriptEditorDirty=true;
  ed.focus(); renderEditorOverlay(); updateCursorPos();
}
function insertSnippet(kind){
  const map={
    plan:`  "G1_1": {\n    step: "自定义区域推进",\n    goals: [\n      { type: "interact", pattern: "Waypoint", expectZoneChange: false },\n      { type: "interact", pattern: "AreaTransition", expectZoneChange: true },\n    ]\n  },\n`,
    combat:`combat.clearNearby({ radius: 45, skills: ["Q", "RMB"], kiteHpPct: 35 });\n`,
    landmark:`nav.moveToLandmark("Boss", { arriveDist: 16, combatRadius: 42, moveKey: "LMB" });\n`,
    interact:`nav.interact("AreaTransition", { arriveDist: 18, expectZoneChange: true, combatRadius: 42 });\n`,
    explore:`nav.exploreNext({ moveKey: "LMB", label: "探索未知区域" });\n`,
    wait:`waitUntil(() => game.inGame() && world.findMonsters(40).length === 0, 10000, 100);\n`,
    debugger:`debugger;\n`,
  };
  insertAtCursor(map[kind]||'');
}
function refreshLivePicker(){
  if(activeTab!=='scripts') return;
  const area=lastLiveState?.areaCode||'-';
  const px=lastLiveState?.player?.x?.toFixed?.(1)??'-';
  const py=lastLiveState?.player?.y?.toFixed?.(1)??'-';
  $('pickerInfo').innerHTML=`${t('picker_area')}: <b style="color:#fff">${area}</b><br>${t('picker_pos')}: <b style="color:#9f9">(${px}, ${py})</b>`;
  const sel=$('pickerEntity');
  const prev=sel.value;
  const opts=entities.filter(e=>e.category==='Transition'||e.category==='Npc'||e.poi).slice(0,40);
  sel.innerHTML=opts.map(e=>{
    const short=e.metadata.split('/').pop().replace(/@\d+$/,'');
    return `<option value="${esc(short)}">[${tr(e.category)}] ${short} (${e.dist})</option>`;
  }).join('')||`<option value="">${t('picker_none')}</option>`;
  if(prev) sel.value=prev;
}
function insertLiveArea(){
  const area=lastLiveState?.areaCode||'G1_1';
  insertAtCursor(`if (game.areaCode() === "${area}") {\n  script.setStep("处理区域 ${area}");\n  \n}\n`);
}
function insertLivePos(){
  const px=Math.round(lastLiveState?.player?.x||0), py=Math.round(lastLiveState?.player?.y||0);
  insertAtCursor(`nav.moveTo(${px}, ${py}, { arriveDist: 12, combatRadius: 42, moveKey: "LMB" });\n`);
}
function insertSelectedEntity(){
  const pat=$('pickerEntity')?.value; if(!pat) return;
  const isTrans=entities.some(e=>e.category==='Transition'&&e.metadata.includes(pat));
  insertAtCursor(`nav.interact("${pat}", { arriveDist: 18, expectZoneChange: ${isTrans}, combatRadius: 42 });\n`);
}

async function loadScriptsTab(){
  const res=await(await fetch('/api/scripts')).json();
  scriptFiles=res.scripts||[];
  renderScriptList();
  renderScriptStatus(res.status);
  if(!currentScript && scriptFiles.length>0) await selectScript(scriptFiles[0].name);
  else renderEditorOverlay();
  refreshLivePicker();
  pollStrategyStatus();
  loadInputExecutionStatus();
  loadProgressionPluginStatus();
  loadCombatAutomation();
  loadMemOpsState();
}
function renderInputExecutionStatus(st){
  if(!st) return;
  lastInputExecStatus=st;
  const sel=$('inputExecMode');
  if(sel && st.mode) sel.value=st.mode;
  const rc=$('inputRestoreCursor');
  if(rc && st.restoreCursorAfterClick!==undefined) rc.checked=!!st.restoreCursorAfterClick;
  const af=$('inputAutoFocus');
  if(af && st.autoFocusOnStart!==undefined) af.checked=!!st.autoFocusOnStart;
  const ep=$('inputRemoteEndpoint');
  if(ep && document.activeElement!==ep && st.remoteEndpoint) ep.value=st.remoteEndpoint;
  const row=$('inputRemoteRow');
  if(row) row.style.display=(st.mode==='RemoteWorker')?'flex':'none';

  const c=st.capabilities||{};
  const badgesEl=$('inputCapBadges');
  if(badgesEl){
    const mouseBadge=c.occupiesPhysicalMouse
      ? `<span class="b-badge b-warn">🖱 ${t('cap_mouse_occ')}</span>`
      : `<span class="b-badge b-ok">🖱 ${t('cap_mouse_free')}</span>`;
    const kbBadge=c.occupiesPhysicalKeyboard
      ? `<span class="b-badge b-warn">⌨ ${t('cap_kb_occ')}</span>`
      : `<span class="b-badge b-ok">⌨ ${t('cap_kb_free')}</span>`;
    const focusBadge=c.requiresForegroundFocus
      ? `<span class="b-badge b-warn">🎯 ${t('cap_focus_req')}</span>`
      : (c.requiresMouseForegroundFocus
        ? `<span class="b-badge b-info">🎯 ${t('cap_focus_mouse')}</span>`
        : `<span class="b-badge b-ok">🎯 ${t('cap_focus_free')}</span>`);
    const bgKbBadge=c.supportsBackgroundKeyboard
      ? `<span class="b-badge b-ok">✓ ${t('cap_bg_kb')}</span>`
      : `<span class="b-badge b-muted">✗ ${t('cap_bg_kb')}</span>`;
    const bgMouseBadge=c.supportsBackgroundMouse
      ? `<span class="b-badge b-ok">✓ ${t('cap_bg_mouse')}</span>`
      : `<span class="b-badge b-muted">✗ ${t('cap_bg_mouse')}</span>`;
    badgesEl.innerHTML=mouseBadge+kbBadge+focusBadge+bgKbBadge+bgMouseBadge;
  }
  const sumEl=$('inputExecSummary');
  if(sumEl) sumEl.textContent=lang==='zh'?(c.summaryZh||c.summaryEn||''):(c.summaryEn||c.summaryZh||'');

  const rh=$('inputRemoteHealth');
  if(rh && st.mode==='RemoteWorker'){
    if(st.remoteHealthy){
      rh.className='b-badge b-ok';
      rh.textContent=`● ${t('remote_ok')} (sent:${st.remoteSent??0})`;
    }else{
      rh.className='b-badge b-err';
      const det=st.remoteDetail?(' · '+String(st.remoteDetail).slice(0,48)):'';
      rh.textContent=`● ${t('remote_err')}${det}`;
    }
  }
}
async function loadInputExecutionStatus(){
  try{
    const r=await fetch('/api/input/status');
    if(!r.ok) return;
    renderInputExecutionStatus(await r.json());
  }catch{}
}
function onInputExecModeChange(){
  const mode=$('inputExecMode')?.value||'HybridBackgroundKeys';
  const row=$('inputRemoteRow');
  if(row) row.style.display=(mode==='RemoteWorker')?'flex':'none';
  applyInputExecutionMode(false);
}
async function applyInputExecutionMode(includeToken){
  const mode=$('inputExecMode')?.value||'HybridBackgroundKeys';
  const restoreCursorAfterClick=!!$('inputRestoreCursor')?.checked;
  const autoFocusOnStart=!!$('inputAutoFocus')?.checked;
  const remoteEndpoint=($('inputRemoteEndpoint')?.value||'http://127.0.0.1:7788').trim();
  const payload={mode,restoreCursorAfterClick,autoFocusOnStart,remoteEndpoint};
  const tkVal=$('inputRemoteToken')?.value;
  if(includeToken || (tkVal && tkVal.length>0)) payload.remoteToken=tkVal||'';
  try{
    const r=await fetch('/api/input/mode',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(payload)});
    const res=await r.json();
    if(res && res.status) renderInputExecutionStatus(res.status);
    if(r.ok && $('inputExecSaved')){
      $('inputExecSaved').classList.add('show');
      setTimeout(()=>$('inputExecSaved')?.classList.remove('show'),1500);
    }
  }catch{}
}
function renderProgressionPluginStatus(st){
  if(!st) return;
  lastProgPluginStatus=st;
  const cb=$('progPluginEnabled');
  if(cb && st.enabled!==undefined) cb.checked=!!st.enabled;
  const el=$('progPluginStatus');
  if(!el) return;
  const stateLbl=st.enabled?t('prog_plugin_on'):t('prog_plugin_off');
  const parts=[stateLbl];
  if(st.lastSummary) parts.push(st.lastSummary);
  else if(st.stage) parts.push(st.stage);
  if(st.unspentPassives!==undefined) parts.push(`P:${st.unspentPassives}`);
  if(st.upgradeCount!==undefined) parts.push(`Eq:${st.upgradeCount}`);
  el.textContent=parts.join(' · ');
}
async function loadProgressionPluginStatus(){
  try{
    const r=await fetch('/api/plugins/progression/status');
    if(!r.ok) return;
    renderProgressionPluginStatus(await r.json());
  }catch{}
}
async function toggleProgressionPlugin(enabled){
  try{
    const r=await fetch('/api/plugins/progression/toggle',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({enabled:!!enabled})});
    const res=await r.json();
    if(res && res.status) renderProgressionPluginStatus(res.status);
  }catch{}
}
function parseCombatLootList(raw){
  const seen=new Set(), out=[];
  for(const part of String(raw||'').split(/[\r\n,，;；]+/)){
    const s=part.trim(); if(!s) continue;
    const k=s.toLowerCase();
    if(!seen.has(k)){ seen.add(k); out.push(s); }
  }
  return out;
}
function renderCombatAutomation(d){
  if(!d) return;
  const setChk=(id,val)=>{ const el=$(id); if(el && val!==undefined) el.checked=!!val; };
  setChk('ca_townFullBag',d.autoTownOnFullBag);
  setChk('ca_sellTown',d.autoSellInTown);
  setChk('ca_disenchantTown',d.autoDisenchantInTown);
  setChk('ca_openChests',d.autoOpenChests);
  setChk('ca_passives',d.autoAllocatePassives);
  setChk('ca_equip',d.autoEquipUpgrades);
  setChk('ca_cutGems',d.autoCutAndEquipGems);
  setChk('ca_consumables',d.autoUseConsumableRewards);
  setChk('ca_lootEnabled',d.autoLootEnabled);
  setChk('ca_lootQuest',d.lootQuestItems);
  setChk('ca_lootCurrency',d.lootCurrency);
  setChk('ca_lootGems',d.lootGems);
  setChk('ca_lootGold',d.lootGold);
  setChk('ca_lootEquip',d.lootEquipment);
  setChk('ca_lootFlasks',d.lootFlasks);
  const wl=$('ca_whitelist'), bl=$('ca_blacklist');
  if(wl && document.activeElement!==wl) wl.value=Array.isArray(d.lootWhitelist)?d.lootWhitelist.join(', '):'';
  if(bl && document.activeElement!==bl) bl.value=Array.isArray(d.lootBlacklist)?d.lootBlacklist.join(', '):'';
  const meta=$('caMeta');
  if(meta) meta.textContent=`[${d.profileId||'-'} v${d.configVersion||1}]`;
}
async function loadCombatAutomation(){
  try{
    const r=await fetch('/api/combat/automation');
    if(!r.ok) return;
    renderCombatAutomation(await r.json());
  }catch{}
}
async function saveCombatAutomation(){
  const payload={
    autoTownOnFullBag:!!$('ca_townFullBag')?.checked,
    autoSellInTown:!!$('ca_sellTown')?.checked,
    autoDisenchantInTown:!!$('ca_disenchantTown')?.checked,
    autoOpenChests:!!$('ca_openChests')?.checked,
    autoAllocatePassives:!!$('ca_passives')?.checked,
    autoEquipUpgrades:!!$('ca_equip')?.checked,
    autoCutAndEquipGems:!!$('ca_cutGems')?.checked,
    autoUseConsumableRewards:!!$('ca_consumables')?.checked,
    autoLootEnabled:!!$('ca_lootEnabled')?.checked,
    lootQuestItems:!!$('ca_lootQuest')?.checked,
    lootCurrency:!!$('ca_lootCurrency')?.checked,
    lootGems:!!$('ca_lootGems')?.checked,
    lootGold:!!$('ca_lootGold')?.checked,
    lootEquipment:!!$('ca_lootEquip')?.checked,
    lootFlasks:!!$('ca_lootFlasks')?.checked,
    lootWhitelist:parseCombatLootList($('ca_whitelist')?.value||''),
    lootBlacklist:parseCombatLootList($('ca_blacklist')?.value||'')
  };
  try{
    const r=await fetch('/api/combat/automation',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(payload)});
    const res=await r.json();
    if(r.ok && res){
      renderCombatAutomation(res);
      if($('caSaved')){
        $('caSaved').classList.add('show');
        setTimeout(()=>$('caSaved')?.classList.remove('show'),1500);
      }
    }
  }catch{}
}
async function loadMemOpsState(){
  try{
    const r=await fetch('/api/ops/state');
    if(!r.ok) return;
    const d=await r.json();
    const el=$('opsSummary');
    if(!el) return;
    const eqCnt=d.equippedItems?Object.keys(d.equippedItems).length:0;
    const bar=(d.skillBarSlots||[]).filter(s=>s.isBound&&s.key!=='LMB').map(s=>`${s.key}=${s.iconStem}`).join(', ');
    const gems=(d.bagGems||[]).map(g=>`${g.displayName}(${g.col},${g.row})`).join(', ')||'-';
    el.textContent=lang==='zh'
      ? `背包 ${d.bagOccupiedCells}/${d.bagTotalCells} | 已装备 ${eqCnt} 件 | 技能宝石 ${(d.equippedSkillGems||[]).length} | 背包宝石: ${gems} | 技能栏: ${bar||'-'} | 光标: ${d.cursorItem?d.cursorItem.displayName:'空'}`
      : `Bag ${d.bagOccupiedCells}/${d.bagTotalCells} | Equipped ${eqCnt} | SkillGems ${(d.equippedSkillGems||[]).length} | BagGems: ${gems} | Bar: ${bar||'-'} | Cursor: ${d.cursorItem?d.cursorItem.displayName:'Empty'}`;
  }catch{}
}
async function runMemOp(kind){
  const out=$('opsResult');
  let url='', body={};
  if(kind==='swap-skill'){
    url='/api/ops/swap-skill';
    body={key:$('ops_skillKey')?.value||'Q',skill:($('ops_skillQuery')?.value||'').trim(),allowReplace:true};
  }else if(kind==='equip-item'){
    url='/api/ops/equip-item';
    body={item:($('ops_equipItem')?.value||'').trim(),slot:$('ops_equipSlot')?.value||''};
  }else if(kind==='gem'){
    const target=($('ops_gemTarget')?.value||'').trim();
    if(target){
      url='/api/ops/socket-support';
      body={support:($('ops_gemName')?.value||'').trim(),targetSkill:target};
    }else{
      url='/api/ops/equip-gem';
      body={gem:($('ops_gemName')?.value||'').trim()};
    }
  }else if(kind==='engrave-gem'){
    url='/api/ops/engrave-gem';
    body={targetGem:($('ops_engraveTarget')?.value||'').trim(),uncutKind:$('ops_engraveKind')?.value||''};
  }
  if(out) out.textContent=lang==='zh'?'执行中...':'Running...';
  try{
    const r=await fetch(url,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
    const d=await r.json();
    if(out) out.textContent=`[${d.ok?'OK':'FAIL'}] ${d.code} (${d.elapsedMs||0}ms) ${d.detail||''}`;
    loadMemOpsState();
  }catch(e){
    if(out) out.textContent='ERR: '+e.message;
  }
}
function renderScriptList(){
  $('scriptList').innerHTML=scriptFiles.map(s=>
    `<div class="script-item ${s.name===currentScript?'active':''}" onclick="selectScript('${esc(s.name)}')">
      <div class="sname">${s.name}</div>
      <div class="sdesc" title="${esc(s.description||'')}">${s.description||''}</div>
    </div>`
  ).join('');
}
async function selectScript(name){
  currentScript=name;
  $('scriptName').value=name;
  dbgErrorLine=0; dbgCurrentLine=0;
  renderScriptList();
  const res=await(await fetch('/api/scripts/file?name='+encodeURIComponent(name))).json();
  if(res.code!==undefined){ $('scriptEditor').value=res.code; scriptEditorDirty=false; renderEditorOverlay(); }
}
function newScript(){
  currentScript='';
  dbgErrorLine=0; dbgCurrentLine=0;
  $('scriptName').value='custom_campaign.js';
  $('scriptEditor').value=lang==='en'
    ? '// Custom campaign automation script\nscript.setStep("Starting campaign");\nconst area = game.areaCode();\nlog("Area: " + area + " pos=" + JSON.stringify(player.grid()));\n'
    : '// 自定义过剧情脚本\nscript.setStep("开始推进");\nconst area = game.areaCode();\nlog("当前区域: " + area + " 坐标=" + JSON.stringify(player.grid()));\n';
  scriptEditorDirty=true;
  renderScriptList(); renderEditorOverlay();
  $('scriptName').focus();
}
async function saveCurrentScript(){
  const name=$('scriptName').value.trim();
  const code=$('scriptEditor').value;
  if(!name) return;
  const res=await(await fetch('/api/scripts/file',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name,code})})).json();
  if(res.ok){
    currentScript=res.name;
    scriptEditorDirty=false;
    $('scriptName').value=res.name;
    $('scriptSavedMsg').classList.add('show');
    setTimeout(()=>$('scriptSavedMsg').classList.remove('show'),1500);
    await loadScriptsTab();
  }else if(res.error) alert(res.error);
}
async function validateCurrentScript(){
  const code=$('scriptEditor').value;
  const res=await(await fetch('/api/scripts/validate',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({code})})).json();
  if(res.ok){
    dbgErrorLine=0;
    $('ideSyntaxMsg').style.color='#7f9';
    $('ideSyntaxMsg').textContent=t('syntax_ok');
  }else{
    dbgErrorLine=res.line||1;
    $('ideSyntaxMsg').style.color='#f77';
    $('ideSyntaxMsg').textContent=t('syntax_err').replace('{l}',res.line).replace('{c}',res.column).replace('{e}',res.error);
  }
  renderEditorOverlay();
  return res.ok;
}
async function deleteCurrentScript(){
  const name=$('scriptName').value.trim();
  if(!name) return;
  if(!confirm(t('confirm_del_script').replace('{n}',name))) return;
  await fetch('/api/scripts/file?name='+encodeURIComponent(name),{method:'DELETE'});
  currentScript='';
  scriptEditorDirty=false;
  $('scriptName').value='';
  $('scriptEditor').value='';
  renderEditorOverlay();
  await loadScriptsTab();
}
async function runCurrentScript(dryRun, debugMode){
  const name=$('scriptName').value.trim()||'<inline>';
  let code=$('scriptEditor').value;
  if(name==='<inline>' || scriptEditorDirty){
    if(!(await validateCurrentScript())) return;
    if(name!=='<inline>'){
      const saveRes=await(await fetch('/api/scripts/file',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({name,code})})).json();
      if(saveRes&&saveRes.ok) scriptEditorDirty=false;
    }
  }else{
    try{
      const diskRes=await(await fetch('/api/scripts/file?name='+encodeURIComponent(name))).json();
      if(diskRes&&diskRes.code!==undefined && diskRes.code!==code){
        code=diskRes.code;
        $('scriptEditor').value=code;
        scriptEditorDirty=false;
        renderEditorOverlay();
      }
    }catch{}
    if(!(await validateCurrentScript())) return;
  }
  const pauseOnEntry=!!debugMode && !!$('dbgPauseEntry')?.checked;
  const payload={name,dryRun:!!dryRun,debugMode:!!debugMode,breakpoints:[...breakpoints],pauseOnEntry};
  if(name==='<inline>') payload.code=code;
  const res=await(await fetch('/api/scripts/run',{method:'POST',headers:{'Content-Type':'application/json'},
    body:JSON.stringify(payload)})).json();
  if(res.status) renderScriptStatus(res.status);
}
async function dbgAction(act){
  const res=await(await fetch('/api/scripts/debug/'+act,{method:'POST'})).json();
  if(res.status) renderScriptStatus(res.status);
}
async function stopScript(){
  const res=await(await fetch('/api/scripts/stop',{method:'POST'})).json();
  if(res.status) renderScriptStatus(res.status);
}
async function clearScriptLogs(){
  await fetch('/api/scripts/logs/clear',{method:'POST'});
  $('scriptLogs').textContent='';
}
async function evalRepl(){
  const inp=$('replInput'); const expr=inp.value.trim(); if(!expr) return;
  inp.value='';
  await quickEval(expr);
}
async function quickEval(expr){
  const out=$('replOut');
  out.textContent+=`> ${expr}\n`;
  try{
    const res=await(await fetch('/api/scripts/eval',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({expression:expr,allowInput:false})})).json();
    out.textContent+=(res.ok?res.value:`[ERR] ${res.error}`)+'\n';
  }catch(e){ out.textContent+=`[ERR] ${e.message}\n`; }
  out.scrollTop=out.scrollHeight;
}
function renderScriptStatus(st){
  if(!st) return;
  lastScriptStatus=st;
  const badge=$('scriptBadge');
  if(st.running){
    const lineTag=st.currentLine>0?` @ L${st.currentLine}`:'';
    if(st.paused){ badge.className='script-badge badge-pause'; badge.textContent=`${t('script_paused')}${lineTag}`; }
    else{ badge.className='script-badge '+(st.dryRun?'badge-dry':'badge-run'); badge.textContent=(st.dryRun?t('script_dry'):t('script_running'))+`${lineTag} (${st.elapsedSec}s)`; }
  }else{
    badge.className='script-badge badge-stop'; badge.textContent=t('script_stopped');
  }
  $('scriptStepText').textContent=st.scriptName?`[${st.scriptName}] ${st.step||''}`:'';
  $('scriptErrorText').textContent=st.lastError||'';

  const canPause=st.running && st.debugMode && !st.paused;
  const canStep=st.running && st.debugMode && st.paused;
  if($('btnDbgPause')) $('btnDbgPause').disabled=!canPause;
  if($('btnDbgCont')) $('btnDbgCont').disabled=!canStep;
  if($('btnDbgOver')) $('btnDbgOver').disabled=!canStep;
  if($('btnDbgInto')) $('btnDbgInto').disabled=!canStep;
  if($('btnDbgOut')) $('btnDbgOut').disabled=!canStep;

  const prevCur=dbgCurrentLine, prevErr=dbgErrorLine;
  dbgCurrentLine=st.running?(st.currentLine||0):0;
  dbgErrorLine=st.errorLine||0;
  if(dbgCurrentLine!==prevCur || dbgErrorLine!==prevErr){
    renderEditorOverlay();
    const jumpLine=dbgCurrentLine||dbgErrorLine;
    if(jumpLine>0 && (!st.scriptName || st.scriptName===currentScript)){
      const ed=$('scriptEditor');
      if(ed && document.activeElement!==ed){
        const lineH=parseFloat(getComputedStyle(ed).lineHeight)||19.5;
        const targetTop=Math.max(0,(jumpLine-6)*lineH);
        if(Math.abs(ed.scrollTop-targetTop)>ed.clientHeight*0.45){
          ed.scrollTop=targetTop;
          if($('editorHighlight')) $('editorHighlight').scrollTop=targetTop;
          if($('editorGutter')) $('editorGutter').scrollTop=targetTop;
        }
      }
    }
  }

  $('dbgLineBadge').textContent=(st.running && st.currentLine>0)?`Line ${st.currentLine}`:'';
  $('dbgLineBadge').style.cursor=(st.running && st.currentLine>0)?'pointer':'default';
  $('dbgLineBadge').onclick=()=>{
    if(!(st.running && st.currentLine>0)) return;
    const ed=$('scriptEditor'); if(!ed) return;
    const lineH=parseFloat(getComputedStyle(ed).lineHeight)||19.5;
    const targetTop=Math.max(0,(st.currentLine-6)*lineH);
    ed.scrollTop=targetTop;
    if($('editorHighlight')) $('editorHighlight').scrollTop=targetTop;
    if($('editorGutter')) $('editorGutter').scrollTop=targetTop;
  };
  $('dbgCallStack').innerHTML=(st.callStack||[]).map(f=>`${f.functionName}:${f.line}`).join(' ← ');
  $('dbgVarsBody').innerHTML=(st.variables||[]).map(v=>
    `<tr><td style="color:#9df;font-family:monospace">${escHtml(v.name)}</td><td style="color:#889">${escHtml(v.type)}</td><td style="font-family:monospace;color:#dfd;word-break:break-all">${escHtml(v.value)}</td></tr>`
  ).join('')||`<tr><td colspan=3 style="color:#667">-</td></tr>`;

  const logsEl=$('scriptLogs');
  const atBottom=logsEl.scrollTop+logsEl.clientHeight>=logsEl.scrollHeight-20;
  logsEl.innerHTML=(st.logs||[]).map(l=>{
    const m=escHtml(`[${l.time}] ${l.message}`);
    if(l.message.includes('[ERROR]')) return `<span style="color:#f77">${m}</span>`;
    if(l.message.includes('[DRY-RUN]')) return `<span style="color:#fd6">${m}</span>`;
    if(l.message.includes('[DEBUG]')) return `<span style="color:#7df">${m}</span>`;
    return m;
  }).join('\n');
  if(atBottom) logsEl.scrollTop=logsEl.scrollHeight;
}
function renderStrategyStatus(st){
  lastStratStatus=st;
  const badge=$('stratBadge'), info=$('stratInfo');
  if(!badge||!info) return;
  if(!st || st.error){
    badge.className='script-badge badge-stop';
    badge.textContent=t('strat_unavail');
    info.textContent=st?.error||'-';
    return;
  }
  badge.className='script-badge '+(st.running?'badge-run':'badge-stop');
  badge.textContent=st.running?t('strat_running'):t('script_stopped');
  const band=tr(st.lastBand||'Idle');
  info.textContent=`${st.modeName||'-'} | ${band} | ${st.ticks||0} ${t('sim_ticks')}${st.lastAction?' · '+st.lastAction:''}`;
}
async function pollStrategyStatus(){
  if(activeTab!=='scripts') return;
  try{
    const r=await fetch('/api/strategy/status');
    const st=await r.json();
    renderStrategyStatus(r.ok?st:{error:st.error});
  }catch{}
}
async function startStrategy(){
  try{
    const res=await(await fetch('/api/strategy/start',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({tickIntervalMs:100})})).json();
    if(res.status) renderStrategyStatus(res.status);
  }catch{}
}
async function stopStrategy(){
  try{
    const res=await(await fetch('/api/strategy/stop',{method:'POST',headers:{'Content-Type':'application/json'},body:'{}'})).json();
    if(res.status) renderStrategyStatus(res.status);
  }catch{}
}
function renderSimResult(res){
  lastSimResult=res;
  const el=$('simResult'); if(!el) return;
  if(!res){ el.textContent=''; return; }
  if(res.error){ el.style.color='#f77'; el.textContent=`${t('sim_fail')}: ${res.error}`; return; }
  const m=res.metrics||{};
  const zones=(m.zonesVisited||[]).join(' → ');
  el.style.color=res.ok?'#9f9':'#f77';
  el.textContent=`[${res.ok?t('sim_done'):t('sim_fail')}] ${res.scenario||''} | ${m.ticks??0} ${t('sim_ticks')} · ${t('sim_kills')}:${m.kills??0} · ${t('sim_quests')}:${m.questsCompleted??0} · ${t('sim_dialogs')}:${m.dialogOptionsSelected??0}${zones?' · '+zones:''}`;
}
async function runOfflineSim(){
  const btn=$('btnRunSim'), out=$('simResult');
  const scenario=$('simScenario')?.value||'ClearfellCampaign';
  if(btn) btn.disabled=true;
  if(out){ out.style.color='#fd6'; out.textContent=t('sim_running'); }
  try{
    const r=await fetch('/api/sim/run',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({scenario,maxTicks:220})});
    const res=await r.json();
    renderSimResult(r.ok?res:{ok:false,error:res.error||('HTTP '+r.status)});
  }catch(e){
    renderSimResult({ok:false,error:e.message});
  }finally{
    if(btn) btn.disabled=false;
  }
}
async function pollScriptStatus(){
  if(activeTab!=='scripts') return;
  try{
    const st=await(await fetch('/api/scripts/status')).json();
    renderScriptStatus(st);
    refreshLivePicker();
    pollStrategyStatus();
  }catch{}
}
const _ed=$('scriptEditor');
if(_ed){
  _ed.addEventListener('input',()=>{scriptEditorDirty=true;dbgErrorLine=0;renderEditorOverlay();updateCursorPos();});
  _ed.addEventListener('scroll',syncEditorScroll);
  _ed.addEventListener('click',updateCursorPos);
  _ed.addEventListener('keyup',updateCursorPos);
  _ed.addEventListener('keydown',e=>{
    if(e.key==='Tab'){
      e.preventDefault();
      const s=_ed.selectionStart, end=_ed.selectionEnd;
      _ed.value=_ed.value.substring(0,s)+'  '+_ed.value.substring(end);
      _ed.selectionStart=_ed.selectionEnd=s+2;
      scriptEditorDirty=true;
      renderEditorOverlay(); updateCursorPos();
    }else if(e.key==='Enter'){
      e.preventDefault();
      const s=_ed.selectionStart, end=_ed.selectionEnd;
      const lineStart=_ed.value.lastIndexOf('\n', s-1)+1;
      const curLine=_ed.value.slice(lineStart, s);
      const indent=(curLine.match(/^\s*/)||[''])[0] + (curLine.trimEnd().endsWith('{')?'  ':'');
      _ed.value=_ed.value.substring(0,s)+'\n'+indent+_ed.value.substring(end);
      _ed.selectionStart=_ed.selectionEnd=s+1+indent.length;
      scriptEditorDirty=true;
      renderEditorOverlay(); updateCursorPos();
    }else if((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='s'){
      e.preventDefault(); saveCurrentScript();
    }else if(e.key==='F9'){
      e.preventDefault();
      const ln=_ed.value.slice(0,_ed.selectionStart).split('\n').length;
      toggleBp(ln);
    }else if(e.key==='F5'){
      e.preventDefault();
      if(!$('btnDbgCont').disabled) dbgAction('continue'); else runCurrentScript($('dbgDryCheck').checked,true);
    }else if(e.key==='F10'){
      e.preventDefault();
      if(!$('btnDbgOver').disabled) dbgAction('step-over');
    }
  });
}
$('replInput')?.addEventListener('keydown',e=>{ if(e.key==='Enter'){ e.preventDefault(); evalRepl(); } });

// ── BUILD ENGINE (LOCAL SIMULATOR & PLANNER) ──
const BUILD_SLOTS=['MainHand','OffHand','Helm','BodyArmour','Gloves','Boots','Amulet','Ring1','Ring2','Belt','LifeFlask','ManaFlask'];
const buildState={
  initialized:false,
  profiles:[],
  profileId:'',
  profile:null,
  character:null,
  plan:null,
  previousPlan:null,
  pendingAdd:new Set(),
  pendingRemove:new Set(),
  attrOverrides:{},
  lastPassiveSim:null,
  lastEqCompare:null,
  evalTimer:null,
};

function bi(x){
  if(x===null||x===undefined) return '';
  if(typeof x==='string') return x;
  return lang==='zh'?(x.zh||x.en||''):(x.en||x.zh||'');
}
function escAttr(s){return String(s??'').replace(/&/g,'&amp;').replace(/"/g,'&quot;').replace(/'/g,'&#39;').replace(/</g,'&lt;').replace(/>/g,'&gt;');}
function slotLabel(slot){return t('slot_'+slot)||slot;}
function verdictLabel(v){return t('verdict_'+v)||v;}
function buildGemName(id){
  if(!id) return '';
  const g=(buildState.profile?.gems||[]).find(x=>x.id&&x.id.toLowerCase()===id.toLowerCase());
  if(!g) return id;
  return lang==='zh'?(g.nameZh||g.name||id):(g.name||g.nameZh||id);
}
function buildNodeObj(id){
  if(!id) return null;
  return (buildState.profile?.passiveTree?.nodes||[]).find(x=>x.id&&x.id.toLowerCase()===id.toLowerCase())||null;
}
function buildNodeName(id){
  const n=buildNodeObj(id);
  if(!n) return id||'';
  return lang==='zh'?(n.nameZh||n.name||id):(n.name||n.nameZh||id);
}
function findEquippedSlotKey(slot){
  const eq=buildState.character?.equippedItems;
  if(!eq||!slot) return null;
  const low=slot.toLowerCase();
  return Object.keys(eq).find(k=>k.toLowerCase()===low)||null;
}
function getEquippedItem(slot){
  const k=findEquippedSlotKey(slot);
  return k?buildState.character.equippedItems[k]:null;
}
function setEquippedItem(slot,item){
  if(!buildState.character) return;
  if(!buildState.character.equippedItems) buildState.character.equippedItems={};
  const oldKey=findEquippedSlotKey(slot);
  if(oldKey && oldKey!==slot) delete buildState.character.equippedItems[oldKey];
  buildState.character.equippedItems[slot]=item;
}
function fmtSigned(val,dec=0,suffix=''){
  const n=Number(val)||0;
  const txt=(n>0?'+':'')+n.toFixed(dec)+suffix;
  const col=n>0.001?'#7ff0a4':(n<-0.001?'#ff8f96':'#99a');
  return `<span style="color:${col};font-weight:bold">${txt}</span>`;
}
function setBuildStatus(msg,isErr=false){
  const el=$('buildStatusMsg');
  if(!el) return;
  el.style.color=isErr?'#ff8f96':'#8fe8b0';
  el.textContent=msg||'';
}

function renderEqSlotOptions(){
  const sel=$('eqSlot'); if(!sel) return;
  const prev=sel.value||'MainHand';
  sel.innerHTML=BUILD_SLOTS.map(s=>`<option value="${s}">${escHtml(slotLabel(s))}</option>`).join('');
  sel.value=BUILD_SLOTS.includes(prev)?prev:'MainHand';
  renderEqCurrentInfo();
}
function renderBuildProfileOptions(){
  const sel=$('buildProfileSelect'); if(!sel) return;
  sel.innerHTML=buildState.profiles.map(p=>{
    const name=lang==='zh'?(p.nameZh||p.name||p.id):(p.name||p.nameZh||p.id);
    const cls=lang==='zh'?(p.classNameZh||p.className||''):(p.className||'');
    const asc=lang==='zh'?(p.ascendancyZh||p.ascendancy||''):(p.ascendancy||'');
    const extra=[cls,asc].filter(Boolean).join(' / ');
    return `<option value="${escAttr(p.id)}">${escHtml(name)}${extra?' ('+escHtml(extra)+')':''}</option>`;
  }).join('');
  if(buildState.profileId) sel.value=buildState.profileId;
  const cur=buildState.profiles.find(p=>p.id===buildState.profileId);
  if($('buildProfileMeta') && cur){
    const ver=cur.treeVerified?t('build_tree_verified'):t('build_tree_unverified');
    $('buildProfileMeta').textContent=`${cur.gameVersion||''} · ${cur.stageCount??0} ${t('build_unit_stages')} · ${cur.gemCount??0} ${t('build_unit_gems')} · ${cur.nodeCount??0} ${t('build_unit_nodes')} · ${ver}`;
  }
}

async function initBuildTab(){
  renderEqSlotOptions();
  if(buildState.initialized && buildState.profiles.length>0){
    renderBuildProfileOptions();
    if(buildState.plan) renderBuildPlan();
    return;
  }
  try{
    setBuildStatus(t('loading'));
    const r=await fetch('/api/build/profiles');
    if(!r.ok) throw new Error('HTTP '+r.status);
    buildState.profiles=await r.json();
    buildState.initialized=true;
    if(buildState.profiles.length>0){
      buildState.profileId=buildState.profiles[0].id;
      renderBuildProfileOptions();
      await loadBuildProfile(buildState.profileId);
      const isDeadeye=buildState.profileId.toLowerCase().includes('deadeye');
      await loadBuildDemo(isDeadeye?'act1_starter':'', isDeadeye?5:12, 'Clear');
    }
  }catch(e){
    setBuildStatus(t('build_msg_err')+e.message,true);
  }
}

async function loadBuildProfile(id){
  if(!id) return;
  const r=await fetch('/api/build/profile?id='+encodeURIComponent(id));
  if(!r.ok) throw new Error('HTTP '+r.status);
  buildState.profile=await r.json();
  buildState.profileId=buildState.profile.id||id;
  buildState.pendingAdd.clear();
  buildState.pendingRemove.clear();
  buildState.attrOverrides={};
  buildState.lastPassiveSim=null;
  buildState.lastEqCompare=null;
  if($('bpSimResult')) $('bpSimResult').style.display='none';
  if($('eqCompareResult')) $('eqCompareResult').style.display='none';
  if($('btnApplyEqSwap')) $('btnApplyEqSwap').disabled=true;
  renderBuildProfileOptions();
  renderBuildPassiveNodes();
}

async function onBuildProfileChange(){
  const id=$('buildProfileSelect')?.value;
  if(!id) return;
  try{
    setBuildStatus(t('loading'));
    buildState.previousPlan=null;
    await loadBuildProfile(id);
    const isDeadeye=id.toLowerCase().includes('deadeye');
    await loadBuildDemo(isDeadeye?'act1_starter':'', isDeadeye?5:12, 'Clear');
  }catch(e){
    setBuildStatus(t('build_msg_err')+e.message,true);
  }
}

async function loadBuildDemo(scenario,level,goal){
  if(!buildState.profileId) return;
  try{
    setBuildStatus(t('loading'));
    const lvl=level ?? (parseInt($('bcLevel')?.value,10)||12);
    const g=goal || $('bcGoal')?.value || 'Clear';
    let url=`/api/build/demo-character?profileId=${encodeURIComponent(buildState.profileId)}&level=${encodeURIComponent(lvl)}&goal=${encodeURIComponent(g)}`;
    if(scenario) url+=`&scenario=${encodeURIComponent(scenario)}`;
    const r=await fetch(url);
    if(!r.ok){
      const err=await r.json().catch(()=>({}));
      throw new Error(err.error||('HTTP '+r.status));
    }
    buildState.character=await r.json();
    buildState.previousPlan=null;
    buildState.pendingAdd.clear();
    buildState.pendingRemove.clear();
    buildState.attrOverrides={};
    buildState.lastPassiveSim=null;
    buildState.lastEqCompare=null;
    if($('bpSimResult')) $('bpSimResult').style.display='none';
    if($('eqCompareResult')) $('eqCompareResult').style.display='none';
    if($('btnApplyEqSwap')) $('btnApplyEqSwap').disabled=true;
    syncBuildCharForm();
    renderEqCurrentInfo();
    await evaluateBuild();
  }catch(e){
    setBuildStatus(t('build_msg_err')+e.message,true);
  }
}

function syncBuildCharForm(){
  const c=buildState.character;
  if(!c) return;
  if($('bcName')) $('bcName').value=c.name||'';
  if($('bcLevel')) $('bcLevel').value=c.level??1;
  if($('bcAct')) $('bcAct').value=String(Math.min(6,Math.max(1,c.act||1)));
  if($('bcGoal')) $('bcGoal').value=c.goal||'Clear';
  if($('bcAvailPass')) $('bcAvailPass').value=c.availablePassivePoints??0;
  if($('bcAvailAsc')) $('bcAvailAsc').value=c.availableAscendancyPoints??0;
  if($('bcSpirit')) $('bcSpirit').value=c.spiritMax??0;
  if($('bcGold')) $('bcGold').value=c.gold??0;
  if($('bcCharBadge')) $('bcCharBadge').textContent=`${t('lbl_lvl')} ${c.level??1} · ${t('lbl_act').replace('{n}',c.act??1)}`;
  renderBuildCharStrip();
}

function renderBuildCharStrip(){
  const el=$('bcGearStrip'); if(!el) return;
  const eq=buildState.character?.equippedItems||{};
  const entries=Object.entries(eq).filter(([,v])=>!!v);
  if(!entries.length){
    el.innerHTML=`<span style="font-size:11px;color:#667">${escHtml(t('build_no_equipped'))}</span>`;
    return;
  }
  el.innerHTML=entries.map(([slot,item])=>{
    const name=lang==='zh'?(item.nameZh||item.name||slot):(item.name||item.nameZh||slot);
    return `<span class="bgear-pill" onclick="selectEqSlotFromStrip('${escAttr(slot)}')" title="${escAttr(name)}"><b>${escHtml(slotLabel(slot))}</b>: ${escHtml(name)}</span>`;
  }).join('');
}

function selectEqSlotFromStrip(slot){
  const matched=BUILD_SLOTS.find(s=>s.toLowerCase()===String(slot).toLowerCase())||slot;
  if($('eqSlot')) $('eqSlot').value=matched;
  onEqSlotChange();
  prefillEqFromCurrent();
}

function onBuildCharInput(debounced){
  const c=buildState.character;
  if(!c) return;
  c.name=$('bcName')?.value||'';
  c.level=Math.max(1,Math.min(100,parseInt($('bcLevel')?.value,10)||1));
  c.act=Math.max(1,Math.min(6,parseInt($('bcAct')?.value,10)||1));
  c.goal=$('bcGoal')?.value||'Clear';
  c.availablePassivePoints=Math.max(0,parseInt($('bcAvailPass')?.value,10)||0);
  c.availableAscendancyPoints=Math.max(0,parseInt($('bcAvailAsc')?.value,10)||0);
  c.spiritMax=Math.max(0,parseInt($('bcSpirit')?.value,10)||0);
  c.gold=Math.max(0,parseInt($('bcGold')?.value,10)||0);
  if($('bcCharBadge')) $('bcCharBadge').textContent=`${t('lbl_lvl')} ${c.level} · ${t('lbl_act').replace('{n}',c.act)}`;
  clearTimeout(buildState.evalTimer);
  if(debounced) buildState.evalTimer=setTimeout(()=>evaluateBuild(),300);
  else evaluateBuild();
}

async function evaluateBuild(){
  if(!buildState.profileId || !buildState.character) return;
  try{
    setBuildStatus(t('loading'));
    const body={
      profileId:buildState.profileId,
      character:buildState.character,
      previousPlan:buildState.plan||null
    };
    const r=await fetch('/api/build/evaluate',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)});
    const data=await r.json();
    if(!r.ok) throw new Error(data.error||('HTTP '+r.status));
    buildState.previousPlan=buildState.plan;
    buildState.plan=data;
    renderBuildPlan();
    renderBuildPassiveNodes();
    setBuildStatus(t('build_msg_loaded'));
  }catch(e){
    setBuildStatus(t('build_msg_err')+e.message,true);
  }
}

function toggleBuildImport(force){
  const box=$('buildImportBox'); if(!box) return;
  const show=typeof force==='boolean'?force:(box.style.display==='none');
  box.style.display=show?'block':'none';
  if(show) $('buildImportText')?.focus();
}
async function onBuildImportFile(input){
  if(!input.files||!input.files[0]) return;
  const txt=await input.files[0].text();
  if($('buildImportText')) $('buildImportText').value=txt;
  input.value='';
  await importBuildJson();
}
async function importBuildJson(){
  const json=($('buildImportText')?.value||'').trim();
  if(!json){ setBuildStatus(t('invalid_json'),true); return; }
  try{
    setBuildStatus(t('loading'));
    const r=await fetch('/api/build/import',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify({profileId:buildState.profileId,json})
    });
    const res=await r.json();
    if(!r.ok || !res.ok) throw new Error(res.error||('HTTP '+r.status));
    if(res.profileId && res.profileId!==buildState.profileId){
      await loadBuildProfile(res.profileId);
    }
    buildState.character=res.character;
    buildState.previousPlan=buildState.plan;
    buildState.plan=res.plan;
    buildState.pendingAdd.clear();
    buildState.pendingRemove.clear();
    buildState.attrOverrides={};
    buildState.lastPassiveSim=null;
    buildState.lastEqCompare=null;
    if($('bpSimResult')) $('bpSimResult').style.display='none';
    if($('eqCompareResult')) $('eqCompareResult').style.display='none';
    if($('btnApplyEqSwap')) $('btnApplyEqSwap').disabled=true;
    syncBuildCharForm();
    renderEqCurrentInfo();
    renderBuildPassiveNodes();
    renderBuildPlan();
    toggleBuildImport(false);
    setBuildStatus(t('build_msg_imported'));
  }catch(e){
    setBuildStatus(t('build_msg_err')+e.message,true);
  }
}
function exportBuildPlan(){
  if(!buildState.plan) return;
  const blob=new Blob([JSON.stringify(buildState.plan,null,2)],{type:'application/json'});
  const a=document.createElement('a');
  a.href=URL.createObjectURL(blob);
  a.download=`build_plan_${buildState.profileId||'local'}.json`;
  a.click(); URL.revokeObjectURL(a.href);
  setBuildStatus(t('build_msg_exported'));
}
function exportBuildCharacter(){
  if(!buildState.character) return;
  const blob=new Blob([JSON.stringify(buildState.character,null,2)],{type:'application/json'});
  const a=document.createElement('a');
  a.href=URL.createObjectURL(blob);
  a.download=`character_${buildState.profileId||'local'}.json`;
  a.click(); URL.revokeObjectURL(a.href);
  setBuildStatus(t('build_msg_exported'));
}

// ── PASSIVE TREE VIRTUAL ALLOCATE / RESPEC ──
function getAllocatedSet(){
  const s=new Set();
  for(const id of (buildState.character?.allocatedPassiveIds||[])) s.add(id.toLowerCase());
  for(const id of (buildState.character?.allocatedAscendancyIds||[])) s.add(id.toLowerCase());
  return s;
}
function renderBuildPassiveNodes(){
  const tree=buildState.profile?.passiveTree;
  const badge=$('bpTreeBadge');
  if(!tree){
    if(badge){badge.className='b-badge b-muted';badge.textContent='-';}
    return;
  }
  if(badge){
    badge.className='b-badge '+(tree.treeVerified?'b-ok':'b-warn');
    badge.textContent=tree.treeVerified?t('build_tree_verified'):t('build_tree_unverified');
  }
  const alloc=getAllocatedSet();
  const recSet=new Set([
    ...(buildState.plan?.diff?.passiveNodesToAdd||[]),
    ...(buildState.plan?.diff?.ascendancyNodesToAdd||[])
  ].map(x=>x.toLowerCase()));

  const normal=(tree.nodes||[]).filter(n=>!n.isAscendancy);
  const asc=(tree.nodes||[]).filter(n=>!!n.isAscendancy);
  if($('bpNormalCount')) $('bpNormalCount').textContent=`(${normal.filter(n=>alloc.has(n.id.toLowerCase())).length}/${normal.length})`;
  if($('bpAscCount')) $('bpAscCount').textContent=`(${asc.filter(n=>alloc.has(n.id.toLowerCase())).length}/${asc.length})`;

  const renderNodeChip=n=>{
    const low=n.id.toLowerCase();
    const isAlloc=alloc.has(low);
    const isAdd=buildState.pendingAdd.has(n.id);
    const isRm=buildState.pendingRemove.has(n.id);
    const isRec=!isAlloc && recSet.has(low);
    const cls=['pnode', isAlloc?'alloc':'', isAdd?'pending-add':'', isRm?'pending-rm':'', isRec?'rec':''].filter(Boolean).join(' ');
    const nm=lang==='zh'?(n.nameZh||n.name||n.id):(n.name||n.nameZh||n.id);
    const prefix=isAdd?'+':(isRm?'-':(isAlloc?'✓':''));
    const kindShort=n.kind==='Notable'||n.kind==='AscendancyNotable'?'★':(n.kind==='Keystone'?'◆':(n.kind==='AttributeChoice'?'A':(n.kind==='Start'||n.kind==='AscendancyStart'?'S':'')));
    const note=lang==='zh'?(n.notesZh||n.notes||''):(n.notes||n.notesZh||'');
    return `<div class="${cls}" onclick="togglePassiveNode('${escAttr(n.id)}')" title="${escAttr(n.id + (note?' — '+note:''))}">
      ${prefix?`<span>${prefix}</span>`:''}<span>${escHtml(nm)}</span>${kindShort?`<span class="pk">${kindShort}</span>`:''}${n.pointCost>1?`<span class="pk">${n.pointCost}p</span>`:''}
    </div>`;
  };
  if($('bpNormalNodes')) $('bpNormalNodes').innerHTML=normal.map(renderNodeChip).join('');
  if($('bpAscNodes')) $('bpAscNodes').innerHTML=asc.map(renderNodeChip).join('');

  // Render attribute choice overrides for allocated or pendingAdd AttributeChoice nodes
  const attrNodes=(tree.nodes||[]).filter(n=>n.kind==='AttributeChoice' && (alloc.has(n.id.toLowerCase()) || buildState.pendingAdd.has(n.id)));
  const attrBox=$('bpAttrChoices');
  if(attrBox){
    if(!attrNodes.length){ attrBox.innerHTML=''; }
    else{
      const charChoices=buildState.character?.attributeChoices||{};
      attrBox.innerHTML=`<div style="font-size:11px;color:#9aa;margin-bottom:4px">${escHtml(t('build_attr_choices'))}</div><div class="build-row">`+
        attrNodes.map(n=>{
          const nm=lang==='zh'?(n.nameZh||n.name||n.id):(n.name||n.nameZh||n.id);
          const cur=buildState.attrOverrides[n.id] || charChoices[n.id] || n.defaultAttributeChoice || 'Dexterity';
          return `<label style="font-size:11px;color:#ccc;display:inline-flex;align-items:center;gap:4px;background:#181822;padding:2px 6px;border-radius:4px;border:1px solid #334">
            <span>${escHtml(nm)}:</span>
            <select class="build-select" style="padding:1px 4px;font-size:11px" onchange="setPassiveAttrChoice('${escAttr(n.id)}',this.value)">
              <option value="Strength" ${cur==='Strength'?'selected':''}>${escHtml(t('build_attr_str'))}</option>
              <option value="Dexterity" ${cur==='Dexterity'?'selected':''}>${escHtml(t('build_attr_dex'))}</option>
              <option value="Intelligence" ${cur==='Intelligence'?'selected':''}>${escHtml(t('build_attr_int'))}</option>
            </select>
          </label>`;
        }).join('')+'</div>';
    }
  }
}

function togglePassiveNode(nodeId){
  if(!buildState.character) return;
  const alloc=getAllocatedSet();
  if(alloc.has(nodeId.toLowerCase())){
    if(buildState.pendingRemove.has(nodeId)) buildState.pendingRemove.delete(nodeId);
    else buildState.pendingRemove.add(nodeId);
  }else{
    if(buildState.pendingAdd.has(nodeId)) buildState.pendingAdd.delete(nodeId);
    else buildState.pendingAdd.add(nodeId);
  }
  renderBuildPassiveNodes();
  simulatePassives();
}
function setPassiveAttrChoice(nodeId,attrKind){
  buildState.attrOverrides[nodeId]=attrKind;
  simulatePassives();
}
function clearPassiveSelection(){
  buildState.pendingAdd.clear();
  buildState.pendingRemove.clear();
  buildState.attrOverrides={};
  buildState.lastPassiveSim=null;
  if($('bpSimResult')) $('bpSimResult').style.display='none';
  renderBuildPassiveNodes();
}
function previewPassiveNodes(addIds,removeIds){
  buildState.pendingAdd=new Set(addIds||[]);
  buildState.pendingRemove=new Set(removeIds||[]);
  renderBuildPassiveNodes();
  simulatePassives();
  $('bpSimResult')?.scrollIntoView({behavior:'smooth',block:'nearest'});
}
function previewPlannedPath(isAsc,idx){
  const list=isAsc?(buildState.plan?.nextAscendancyPlans||[]):(buildState.plan?.nextPassivePlans||[]);
  const pl=list[idx];
  if(pl && (pl.nodesToAllocate||[]).length) previewPassiveNodes(pl.nodesToAllocate,[]);
}

async function simulatePassives(){
  const box=$('bpSimResult');
  const hasChange=buildState.pendingAdd.size>0 || buildState.pendingRemove.size>0 || Object.keys(buildState.attrOverrides).length>0;
  if(!hasChange){
    buildState.lastPassiveSim=null;
    if(box) box.style.display='none';
    return;
  }
  if(!buildState.profileId || !buildState.character) return;
  try{
    const req={
      addNodeIds:[...buildState.pendingAdd],
      removeNodeIds:[...buildState.pendingRemove],
      attributeChoiceOverrides:buildState.attrOverrides,
      ignoreGoldCost:!!$('bpIgnoreGold')?.checked
    };
    const r=await fetch('/api/build/passive/simulate',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify({profileId:buildState.profileId,character:buildState.character,request:req})
    });
    const res=await r.json();
    if(!r.ok) throw new Error(res.error||('HTTP '+r.status));
    buildState.lastPassiveSim=res;
    renderPassiveSimResult(res);
  }catch(e){
    if(box){ box.style.display='block'; box.innerHTML=`<span style="color:#ff8f96">${escHtml(t('build_msg_err')+e.message)}</span>`; }
  }
}

function renderPassiveSimResult(res){
  const box=$('bpSimResult'); if(!box||!res) return;
  box.style.display='block';
  const b=res.beforeStats||{}, a=res.afterStats||{};
  const ba=b.attributes||{}, aa=a.attributes||{};
  const dpsD=(a.estimatedDps||0)-(b.estimatedDps||0);
  const ehpD=(a.estimatedEhp||0)-(b.estimatedEhp||0);
  const lifeD=(a.maxLife||0)-(b.maxLife||0);
  const strD=(aa.strength||0)-(ba.strength||0);
  const dexD=(aa.dexterity||0)-(ba.dexterity||0);
  const intD=(aa.intelligence||0)-(ba.intelligence||0);
  const frD=(a.fireRes||0)-(b.fireRes||0);
  const crD=(a.coldRes||0)-(b.coldRes||0);
  const lrD=(a.lightningRes||0)-(b.lightningRes||0);

  let html=`<div class="build-row" style="margin-bottom:6px">
    <span class="b-badge ${res.allowed?'b-ok':'b-err'}">${escHtml(res.allowed?t('build_sim_allowed'):t('build_sim_blocked'))}</span>
    <span class="b-badge ${res.verified?'b-info':'b-warn'}">${escHtml(res.verified?t('build_tree_verified'):t('build_tree_unverified'))}</span>
    <span style="font-size:11px;color:#ccc">${escHtml(t('build_sim_gold'))}: <b style="color:#ffd266">${res.goldCost??0}</b></span>
    <span style="font-size:11px;color:#ccc">${escHtml(t('build_sim_norm_delta'))}: ${fmtSigned(res.normalPointsDelta)}</span>
    <span style="font-size:11px;color:#ccc">${escHtml(t('build_sim_asc_delta'))}: ${fmtSigned(res.ascendancyPointsDelta)}</span>
  </div>
  <div style="display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:4px;font-size:11px;background:#1c1c28;padding:6px;border-radius:4px;margin-bottom:6px">
    <div>DPS: ${fmtSigned(dpsD,1)}</div>
    <div>EHP: ${fmtSigned(ehpD,0)}</div>
    <div>${escHtml(t('bstat_life'))}: ${fmtSigned(lifeD,0)}</div>
    <div>${escHtml(t('bstat_attr'))}: ${fmtSigned(strD)}/${fmtSigned(dexD)}/${fmtSigned(intD)}</div>
    <div style="grid-column:span 2">${escHtml(t('bstat_res_short'))}: ${fmtSigned(frD,0,'%')}/${fmtSigned(crD,0,'%')}/${fmtSigned(lrD,0,'%')}</div>
  </div>`;

  if((res.orphanedNodeIds||[]).length){
    html+=`<div style="font-size:11px;color:#ff8f96;margin-bottom:4px"><b>${escHtml(t('build_sim_orphans'))}:</b> ${res.orphanedNodeIds.map(id=>escHtml(buildNodeName(id))).join(', ')}</div>`;
  }
  if((res.brokenRequirements||[]).length){
    html+=`<div style="font-size:11px;color:#ff8f96;margin-bottom:4px"><b>${escHtml(t('build_sim_broken'))}:</b><ul class="bdiff-list err">${res.brokenRequirements.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  if((res.errors||[]).length){
    html+=`<div style="font-size:11px;color:#ff8f96;margin-bottom:4px"><b>${escHtml(t('build_sim_errors'))}:</b><ul class="bdiff-list err">${res.errors.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  if((res.warnings||[]).length){
    html+=`<div style="font-size:11px;color:#ffd266;margin-bottom:4px"><b>${escHtml(t('build_sim_warnings'))}:</b><ul class="bdiff-list warn">${res.warnings.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  html+=`<div class="build-row" style="margin-top:6px">
    <button class="btn btn-add" onclick="applyPassiveSimulation()" ${res.allowed?'':'disabled'}>${escHtml(t('build_btn_apply_local'))}</button>
  </div>`;
  box.innerHTML=html;
}

async function applyPassiveSimulation(){
  const sim=buildState.lastPassiveSim;
  if(!sim || !sim.allowed || !sim.simulatedCharacter) return;
  buildState.character=sim.simulatedCharacter;
  buildState.pendingAdd.clear();
  buildState.pendingRemove.clear();
  buildState.attrOverrides={};
  buildState.lastPassiveSim=null;
  if($('bpSimResult')) $('bpSimResult').style.display='none';
  syncBuildCharForm();
  renderBuildPassiveNodes();
  await evaluateBuild();
  setBuildStatus(t('build_applied_ok'));
}

// ── EQUIPMENT SWAP COMPARISON ──
function onEqSlotChange(){
  const slot=$('eqSlot')?.value||'MainHand';
  const wBox=$('eqWeaponFields');
  if(wBox) wBox.style.display=(slot==='MainHand')?'block':'none';
  if($('eqItemType')){
    const cur=getEquippedItem(slot);
    $('eqItemType').value=cur?.itemType||(slot==='MainHand'?(buildState.profile?.primaryWeaponTypes?.[0]||'Bow'):slot);
  }
  renderEqCurrentInfo();
}
function renderEqCurrentInfo(){
  const el=$('eqCurrentInfo'); if(!el) return;
  const slot=$('eqSlot')?.value||'MainHand';
  const cur=getEquippedItem(slot);
  if(!cur){
    el.innerHTML=`${escHtml(t('build_cur_empty'))} (${escHtml(slotLabel(slot))})`;
    return;
  }
  const nm=lang==='zh'?(cur.nameZh||cur.name||cur.id):(cur.name||cur.nameZh||cur.id);
  const w=cur.weapon?` · DMG ${cur.weapon.physMin}-${cur.weapon.physMax} / Elem ${cur.weapon.elemMin}-${cur.weapon.elemMax} @ ${cur.weapon.attacksPerSecond} APS`:'';
  el.innerHTML=`${escHtml(t('build_cur_equipped'))}: <b style="color:#cfe4ff">${escHtml(nm)}</b> (iLvl ${cur.itemLevel??1}${w})`;
}
function prefillEqFromCurrent(){
  const slot=$('eqSlot')?.value||'MainHand';
  const cur=getEquippedItem(slot);
  const st=cur?.stats||{};
  const req=cur?.requiredAttributes||{};
  const w=cur?.weapon||null;
  if($('eqName')) $('eqName').value=cur?((lang==='zh'?(cur.nameZh||cur.name):(cur.name||cur.nameZh))+' +'):'';
  if($('eqIlvl')) $('eqIlvl').value=cur?.itemLevel??(buildState.character?.level||10);
  if($('eqReqLvl')) $('eqReqLvl').value=cur?.requiredLevel??1;
  if($('eqItemType')) $('eqItemType').value=cur?.itemType||(slot==='MainHand'?(buildState.profile?.primaryWeaponTypes?.[0]||'Bow'):slot);
  if($('eqReqStr')) $('eqReqStr').value=req.strength??0;
  if($('eqReqDex')) $('eqReqDex').value=req.dexterity??0;
  if($('eqReqInt')) $('eqReqInt').value=req.intelligence??0;
  if($('eqPhysMin')) $('eqPhysMin').value=w?.physMin??0;
  if($('eqPhysMax')) $('eqPhysMax').value=w?.physMax??0;
  if($('eqElemMin')) $('eqElemMin').value=w?.elemMin??0;
  if($('eqElemMax')) $('eqElemMax').value=w?.elemMax??0;
  if($('eqAps')) $('eqAps').value=w?.attacksPerSecond??1.3;
  if($('eqFlatAtk')) $('eqFlatAtk').value=st.flatAddedAttackDamage??0;
  if($('eqLife')) $('eqLife').value=st.life??0;
  if($('eqFireRes')) $('eqFireRes').value=st.fireRes??0;
  if($('eqColdRes')) $('eqColdRes').value=st.coldRes??0;
  if($('eqLightRes')) $('eqLightRes').value=st.lightningRes??0;
  if($('eqMs')) $('eqMs').value=st.movementSpeedPct??0;
  if($('eqAs')) $('eqAs').value=st.attackSpeedPct??0;
  if($('eqProjSpd')) $('eqProjSpd').value=st.projectileSpeedPct??0;
  if($('eqSkillLvls')) $('eqSkillLvls').value=(st.allSkillLevels||0)+(st.projectileSkillLevels||0);
  if($('eqEvasion')) $('eqEvasion').value=st.evasion??0;
}
function buildCandidateItemFromForm(){
  const slot=$('eqSlot')?.value||'MainHand';
  const cur=getEquippedItem(slot);
  const name=($('eqName')?.value||'').trim()||`Candidate ${slot}`;
  const itemType=($('eqItemType')?.value||'').trim()||(cur?.itemType||(slot==='MainHand'?(buildState.profile?.primaryWeaponTypes?.[0]||'Bow'):slot));
  const num=id=>parseFloat($(id)?.value)||0;
  const intv=id=>parseInt($(id)?.value,10)||0;
  const pMin=num('eqPhysMin'), pMax=num('eqPhysMax'), eMin=num('eqElemMin'), eMax=num('eqElemMax'), aps=num('eqAps')||1.3;
  const isMain=slot==='MainHand';
  const weapon=(isMain && (pMax>0 || eMax>0))?{
    physMin:pMin,physMax:pMax,elemMin:eMin,elemMax:eMax,attacksPerSecond:aps,critChancePct:cur?.weapon?.critChancePct||5.5
  }:null;
  return {
    id:'candidate_'+slot.toLowerCase()+'_'+Date.now(),
    name:name,
    nameZh:name,
    slot:slot,
    itemType:itemType,
    itemLevel:Math.max(1,intv('eqIlvl')||1),
    requiredLevel:Math.max(1,intv('eqReqLvl')||1),
    requiredAttributes:{strength:Math.max(0,intv('eqReqStr')),dexterity:Math.max(0,intv('eqReqDex')),intelligence:Math.max(0,intv('eqReqInt'))},
    weapon:weapon,
    stats:{
      life:num('eqLife'),
      evasion:num('eqEvasion'),
      fireRes:num('eqFireRes'),
      coldRes:num('eqColdRes'),
      lightningRes:num('eqLightRes'),
      movementSpeedPct:num('eqMs'),
      attackSpeedPct:num('eqAs'),
      projectileSpeedPct:num('eqProjSpd'),
      flatAddedAttackDamage:isMain?num('eqFlatAtk'):0,
      allSkillLevels:Math.max(0,intv('eqSkillLvls'))
    },
    runes:[]
  };
}

async function compareEquipmentSwap(){
  if(!buildState.profileId || !buildState.character) return;
  const candidate=buildCandidateItemFromForm();
  const box=$('eqCompareResult');
  try{
    const r=await fetch('/api/build/equipment/compare',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify({profileId:buildState.profileId,character:buildState.character,candidate})
    });
    const res=await r.json();
    if(!r.ok) throw new Error(res.error||('HTTP '+r.status));
    buildState.lastEqCompare=res;
    if($('btnApplyEqSwap')) $('btnApplyEqSwap').disabled=(res.verdict==='BlockedByRequirements');
    renderEqCompareResult(res);
  }catch(e){
    if(box){ box.style.display='block'; box.innerHTML=`<span style="color:#ff8f96">${escHtml(t('build_msg_err')+e.message)}</span>`; }
  }
}

function renderEqCompareResult(res){
  const box=$('eqCompareResult'); if(!box||!res) return;
  box.style.display='block';
  const vCls=res.verdict==='Upgrade'?'b-ok':(res.verdict==='Sidegrade'?'b-warn':'b-err');
  const b=res.beforeStats||{}, a=res.afterStats||{};
  let html=`<div class="build-row" style="margin-bottom:6px">
    <span style="font-size:11px;color:#9aa">${escHtml(t('build_eq_verdict'))}:</span>
    <span class="b-badge ${vCls}">${escHtml(verdictLabel(res.verdict))}</span>
    <span style="font-size:11px;color:#889">${escHtml(slotLabel(res.slot))}</span>
  </div>
  <div style="display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:4px 8px;font-size:11px;background:#1c1c28;padding:6px;border-radius:4px;margin-bottom:6px">
    <div>DPS: ${(b.estimatedDps||0).toFixed(1)} → ${(a.estimatedDps||0).toFixed(1)} (${fmtSigned(res.dpsDelta,1)} / ${fmtSigned(res.dpsDeltaPct,1,'%')})</div>
    <div>EHP: ${(b.estimatedEhp||0).toFixed(0)} → ${(a.estimatedEhp||0).toFixed(0)} (${fmtSigned(res.ehpDelta,0)} / ${fmtSigned(res.ehpDeltaPct,1,'%')})</div>
    <div>${escHtml(t('bstat_life'))}: ${fmtSigned(res.lifeDelta,0)} · ${escHtml(t('bstat_ms'))}: ${fmtSigned(res.movementSpeedDelta,0,'%')}</div>
    <div>${escHtml(t('bstat_res_short'))}: ${fmtSigned(res.fireResDelta,0,'%')}/${fmtSigned(res.coldResDelta,0,'%')}/${fmtSigned(res.lightningResDelta,0,'%')}</div>
  </div>`;
  if((res.newlyBrokenRequirements||[]).length){
    html+=`<div style="font-size:11px;color:#ff8f96"><b>${escHtml(t('build_eq_broken'))}:</b><ul class="bdiff-list err">${res.newlyBrokenRequirements.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  if((res.newlySatisfiedRequirements||[]).length){
    html+=`<div style="font-size:11px;color:#7ff0a4"><b>${escHtml(t('build_eq_satisfied'))}:</b><ul class="bdiff-list ok">${res.newlySatisfiedRequirements.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  if((res.reasons||[]).length){
    html+=`<div style="font-size:11px;color:#cde"><b>${escHtml(t('build_eq_reasons'))}:</b><ul class="bdiff-list">${res.reasons.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  box.innerHTML=html;
}

async function applyEquipmentSwap(){
  const cmp=buildState.lastEqCompare;
  if(!cmp || !buildState.character) return;
  const item=cmp.candidateItem||buildCandidateItemFromForm();
  setEquippedItem(cmp.slot||item.slot,item);
  renderBuildCharStrip();
  renderEqCurrentInfo();
  await evaluateBuild();
  setBuildStatus(t('build_applied_ok'));
}

// ── RENDER RIGHT COLUMN: PLAN & DIFF ──
function renderBuildPlan(){
  const p=buildState.plan;
  if(!p) return;
  const stageName=lang==='zh'?(p.activeStageNameZh||p.activeStageName||'-'):(p.activeStageName||p.activeStageNameZh||'-');
  const nextName=lang==='zh'?(p.nextStageNameZh||p.nextStageName||''):(p.nextStageName||p.nextStageNameZh||'');
  const profName=lang==='zh'?(p.profileNameZh||p.profileName||p.profileId):(p.profileName||p.profileNameZh||p.profileId);
  if($('bpStageTitle')) $('bpStageTitle').textContent=`${profName} — ${stageName}`;
  const nextBadge=$('bpNextStageBadge');
  if(nextBadge){
    if(nextName){ nextBadge.style.display='inline-block'; nextBadge.textContent=`${t('build_stage_next')}: ${nextName}`; }
    else nextBadge.style.display='none';
  }

  // Stats grid
  const s=p.stats||{};
  const at=s.attributes||{};
  const resCol=v=>v>=75?'#7ff0a4':(v>=40?'#ffd266':'#ff8f96');
  const spCol=(s.spiritRemaining??0)<0?'#ff8f96':'#8ec8ff';
  const statCards=[
    {l:t('bstat_attr'), v:`<span style="color:#f99">${at.strength??0}</span> / <span style="color:#8f9">${at.dexterity??0}</span> / <span style="color:#8cf">${at.intelligence??0}</span>`},
    {l:t('bstat_life'), v:`<span style="color:#ff8a8a">${Math.round(s.maxLife||0)}</span>`},
    {l:t('bstat_mana'), v:`<span style="color:#7ab8ff">${Math.round(s.maxMana||0)}</span>`},
    {l:t('bstat_es'), v:`<span style="color:#9ef">${Math.round(s.maxEnergyShield||0)}</span>`},
    {l:t('bstat_eva_arm'), v:`${Math.round(s.evasion||0)} / ${Math.round(s.armour||0)}`},
    {l:t('bstat_res'), v:`<span style="color:${resCol(s.fireRes||0)}">${Math.round(s.fireRes||0)}%</span> / <span style="color:${resCol(s.coldRes||0)}">${Math.round(s.coldRes||0)}%</span> / <span style="color:${resCol(s.lightningRes||0)}">${Math.round(s.lightningRes||0)}%</span> / <span style="color:#c9f">${Math.round(s.chaosRes||0)}%</span>`},
    {l:t('bstat_ms'), v:`+${Math.round(s.movementSpeedPct||0)}%`},
    {l:t('bstat_spirit'), v:`<span style="color:${spCol}">${s.spiritUsed??0} / ${s.spiritMax??0}</span> <span style="font-size:10px;color:#889">(${(s.spiritRemaining??0)>=0?'+':''}${s.spiritRemaining??0})</span>`},
    {l:t('bstat_dps'), v:`<span style="color:#ffd266">${(s.estimatedDps||0).toFixed(1)}</span>`},
    {l:t('bstat_ehp'), v:`<span style="color:#8fe8b0">${Math.round(s.estimatedEhp||0)}</span>`},
    {l:t('bstat_pts'), v:`${s.normalPassivesSpent??0} / ${s.ascendancyPassivesSpent??0}`},
  ];
  if($('bpStatsGrid')){
    $('bpStatsGrid').innerHTML=statCards.map(c=>`<div class="bstat"><div class="blbl">${escHtml(c.l)}</div><div class="bval">${c.v}</div></div>`).join('');
  }

  // Active skill summary
  if($('bpActiveSkillSummary')){
    const chips=(arr,cls)=>(arr&&arr.length)?arr.map(id=>`<span class="bchip ${cls}">${escHtml(buildGemName(id))}</span>`).join(''):`<span style="color:#667">${escHtml(t('build_none'))}</span>`;
    $('bpActiveSkillSummary').innerHTML=
      `<div><b style="color:#8ec8ff">${escHtml(t('build_active_clear'))}:</b> ${chips(p.activeClearSkills,'add')}</div>`+
      `<div><b style="color:#ffd266">${escHtml(t('build_active_boss'))}:</b> ${chips(p.activeBossSkills,'gold')}</div>`+
      `<div><b style="color:#c9f">${escHtml(t('build_active_spirit'))}:</b> ${chips(p.activeSpiritSkills,'')}</div>`;
  }

  // 3-column skills
  const renderGemCard=g=>{
    const nm=lang==='zh'?(g.nameZh||g.name||g.gemId):(g.name||g.nameZh||g.gemId);
    const reasons=(g.missingReasons||[]).map(r=>`<div style="color:#ff9aa2">• ${escHtml(bi(r))}</div>`).join('');
    const usable=(g.usableSupports||[]).length?`<div><span style="color:#7ff0a4">${escHtml(t('build_usable_sup'))}:</span> ${g.usableSupports.map(id=>escHtml(buildGemName(id))).join(', ')}</div>`:'';
    const rec=(g.recommendedSupports||[]).length?`<div><span style="color:#9cc4ff">${escHtml(t('build_rec_sup'))}:</span> ${g.recommendedSupports.map(id=>escHtml(buildGemName(id))).join(', ')}</div>`:'';
    const blocked=(g.blockedSupports||[]).length?`<div style="color:#ffd266">${escHtml(t('build_blocked_sup'))}: ${g.blockedSupports.map(bs=>escHtml(lang==='zh'?(bs.nameZh||bs.name||bs.gemId):(bs.name||bs.nameZh||bs.gemId))).join(', ')}</div>`:'';
    return `<div class="bskill-item">
      <div class="bsk-name"><span>${escHtml(nm)}</span><span class="b-badge b-muted" style="font-size:10px">${escHtml(g.kind||'')}</span></div>
      <div class="bsk-sub">${usable}${rec}${blocked}${reasons}</div>
    </div>`;
  };
  const emptyHtml=`<div style="font-size:11px;color:#667">${escHtml(t('build_none'))}</div>`;
  if($('bpSkillsAvail')) $('bpSkillsAvail').innerHTML=(p.availableNow||[]).map(renderGemCard).join('')||emptyHtml;
  if($('bpSkillsNext')) $('bpSkillsNext').innerHTML=(p.nextToAcquire||[]).map(renderGemCard).join('')||emptyHtml;
  if($('bpSkillsDefer')) $('bpSkillsDefer').innerHTML=(p.deferred||[]).map(renderGemCard).join('')||emptyHtml;

  // Diff card
  const d=p.diff||{};
  const chipList=(arr,cls,fn)=>(arr&&arr.length)?arr.map(x=>`<span class="bchip ${cls}">${escHtml(fn(x))}</span>`).join(''):`<span style="color:#667">${escHtml(t('build_none'))}</span>`;
  let diffHtml='';
  diffHtml+=`<div style="margin-bottom:6px"><b>${escHtml(t('build_diff_missing_sk'))}:</b> ${chipList(d.missingSkills,'rm',buildGemName)}</div>`;
  diffHtml+=`<div style="margin-bottom:6px"><b>${escHtml(t('build_diff_extra_sk'))}:</b> ${chipList(d.extraSkills,'gold',buildGemName)}</div>`;
  const msEntries=Object.entries(d.missingSupportsBySkill||{}).filter(([,v])=>v&&v.length);
  diffHtml+=`<div style="margin-bottom:6px"><b>${escHtml(t('build_diff_missing_sup'))}:</b> `;
  diffHtml+=msEntries.length?msEntries.map(([sk,sups])=>`<div style="margin:2px 0 2px 8px;font-size:11px"><span style="color:#9cf">${escHtml(buildGemName(sk))}</span>: ${sups.map(s2=>`<span class="bchip gold">${escHtml(buildGemName(s2))}</span>`).join('')}</div>`).join(''):`<span style="color:#667">${escHtml(t('build_none'))}</span>`;
  diffHtml+=`</div>`;
  diffHtml+=`<div style="margin-bottom:6px"><b>${escHtml(t('build_diff_add_pass'))}:</b> ${chipList(d.passiveNodesToAdd,'add',buildNodeName)}</div>`;
  diffHtml+=`<div style="margin-bottom:6px"><b>${escHtml(t('build_diff_rm_pass'))}:</b> ${chipList(d.passiveNodesToRemove,'rm',buildNodeName)}</div>`;
  diffHtml+=`<div style="margin-bottom:6px"><b>${escHtml(t('build_diff_add_asc'))}:</b> ${chipList(d.ascendancyNodesToAdd,'add',buildNodeName)}</div>`;
  if((d.statGaps||[]).length){
    diffHtml+=`<div style="margin-top:6px"><b>${escHtml(t('build_diff_stat_gaps'))}:</b><ul class="bdiff-list warn">${d.statGaps.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  if((d.changesSincePreviousPlan||[]).length){
    diffHtml+=`<div style="margin-top:6px"><b>${escHtml(t('build_diff_changes'))}:</b><ul class="bdiff-list ok">${d.changesSincePreviousPlan.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul></div>`;
  }
  if($('bpDiffBody')) $('bpDiffBody').innerHTML=diffHtml;

  // Passive & Ascendancy Path Plans
  const renderPathList=(arr,titleKey,isAsc)=>{
    let h=`<h4><span>${escHtml(t(titleKey))}</span></h4>`;
    if(!arr||!arr.length) return h+`<div style="font-size:11px;color:#667;margin-bottom:6px">${escHtml(t('build_none'))}</div>`;
    h+=arr.map((pl,idx)=>{
      const tName=lang==='zh'?(pl.targetNameZh||pl.targetName||pl.targetNodeId):(pl.targetName||pl.targetNameZh||pl.targetNodeId);
      const note=lang==='zh'?(pl.notesZh||pl.notes||''):(pl.notes||pl.notesZh||'');
      const pathStr=(pl.nodesToAllocate||[]).map(id=>escHtml(buildNodeName(id))).join(' → ');
      return `<div class="bskill-item">
        <div class="bsk-name">
          <span>${escHtml(tName)} <span style="color:#ffd266">(${pl.pointCost??0} ${escHtml(t('build_pts_unit'))})</span></span>
          <span class="build-row" style="gap:4px">
            <span class="b-badge ${pl.reachable?'b-ok':'b-err'}" style="font-size:10px">${escHtml(pl.reachable?t('build_reachable'):t('build_unreachable'))}</span>
            ${(pl.nodesToAllocate||[]).length?`<button class="btn" style="background:#263a5c;color:#aef;padding:1px 6px;font-size:10px" onclick="previewPlannedPath(${isAsc?1:0},${idx})">${escHtml(t('build_btn_preview_path'))}</button>`:''}
          </span>
        </div>
        ${pathStr?`<div class="bsk-sub" style="color:#cfe2ff">${pathStr}</div>`:''}
        ${note?`<div class="bsk-sub">${escHtml(note)}</div>`:''}
      </div>`;
    }).join('');
    return h;
  };
  let pathsHtml=renderPathList(p.nextPassivePlans,'build_next_pass_plans',false)+renderPathList(p.nextAscendancyPlans,'build_next_asc_plans',true);
  if((p.safeRespecCandidates||[]).length){
    pathsHtml+=`<h4><span>${escHtml(t('build_safe_respec'))}</span></h4><div class="build-row">`+
      p.safeRespecCandidates.map(id=>`<button class="btn" style="background:#4a2428;color:#ffb4ba;font-size:11px" onclick="previewPassiveNodes([],['${escAttr(id)}'])">${escHtml(t('build_btn_preview_respec'))}: ${escHtml(buildNodeName(id))}</button>`).join('')+
      `</div>`;
  }
  if($('bpPathsBody')) $('bpPathsBody').innerHTML=pathsHtml;

  // Gear, Playstyle, Pending Verification & Warnings
  const renderBiSection=(arr,titleKey,cls='')=>{
    let h=`<h4><span>${escHtml(t(titleKey))}</span></h4>`;
    if(!arr||!arr.length) return h+`<div style="font-size:11px;color:#667;margin-bottom:4px">${escHtml(t('build_none'))}</div>`;
    return h+`<ul class="bdiff-list ${cls}">${arr.map(x=>`<li>${escHtml(bi(x))}</li>`).join('')}</ul>`;
  };
  if($('bpNotesBody')){
    $('bpNotesBody').innerHTML=
      renderBiSection(p.gearRecommendations,'build_gear_rec','')+
      renderBiSection(p.playstyleTips,'build_playstyle','ok')+
      renderBiSection(p.pendingVerification,'build_pending_ver','warn')+
      renderBiSection(p.warnings,'build_warnings','err');
  }
}

// ── AUTO LOGIN ──
const alState={
  hasPassword:false,
  passwordMask:'',
  lastStatus:null,
  lastDetectStatus:'',
  lastWindowCheck:null,
  lastWinAction:null,
  calibBusy:false,
  pickingTarget:'',
  lastPickBanner:null,
  pollTimer:null,
  pollInFlight:false,
  toastTimer:null
};

function alNum(id,def){
  const v=parseFloat($(id)?.value);
  return Number.isFinite(v)?v:def;
}
function alInt(id,def){
  const v=parseInt($(id)?.value,10);
  return Number.isFinite(v)?v:def;
}
function alStateLabel(state){
  if(!state) return t('al_st_Idle');
  const k='al_st_'+state;
  return (I18N[lang]&&I18N[lang][k])||(I18N.en&&I18N.en[k])||state;
}
function alStateBadgeClass(st){
  if(!st) return 'b-muted';
  const s=String(st.state||'Idle');
  if(s==='Failed'||s==='Error'||st.lastError) return 'b-err';
  if(s.includes('Pause')||s.includes('Manual')||s.includes('Verification')) return 'b-warn';
  if(s==='Completed'||s==='Succeeded'||s==='InGame') return 'b-ok';
  if(st.running) return st.dryRun?'b-warn':'b-info';
  return 'b-muted';
}
function updateAutoLoginPwdUi(){
  const pwd=$('alPassword'), badge=$('alPwdBadge'), clr=$('alBtnClearPwd');
  if(pwd) pwd.placeholder=alState.hasPassword?t('al_ph_pwd_saved'):t('al_ph_pwd_empty');
  if(badge){
    if(alState.hasPassword){
      badge.className='b-badge b-ok';
      badge.textContent=t('al_pwd_encrypted')+(alState.passwordMask?` (${alState.passwordMask})`:'');
    }else{
      badge.className='b-badge b-muted';
      badge.textContent=t('al_pwd_not_set');
    }
  }
  if(clr) clr.disabled=!alState.hasPassword;
}
function updateAutoLoginPollBadge(){
  const el=$('alPollIndicator'); if(!el) return;
  if(alState.pollTimer){
    el.className='b-badge b-info';
    el.textContent=t('al_polling_on');
  }else{
    el.className='b-badge b-muted';
    el.textContent=t('al_polling_off');
  }
}
function getAutoLoginReqSize(){
  const w=Math.max(320,Math.min(7680,alInt('alReqW',1920)));
  const h=Math.max(240,Math.min(4320,alInt('alReqH',1080)));
  return {w,h};
}
function updateAutoLoginPixelPreview(){
  const {w,h}=getAutoLoginReqSize();
  const slot=Math.max(1,Math.min(24,alInt('alCharSlot',1)));
  const ex=Math.round(alNum('alEmailFieldX',0.5)*w);
  const ey=Math.round(alNum('alEmailFieldY',0.58)*h);
  const px=Math.round(alNum('alPasswordFieldX',0.5)*w);
  const py=Math.round(alNum('alPasswordFieldY',0.64)*h);
  const lx=Math.round(alNum('alLoginButtonX',0.5)*w);
  const ly=Math.round(alNum('alLoginButtonY',0.72)*h);
  const cx=Math.round(alNum('alCharListX',0.82)*w);
  const c1y=Math.round(alNum('alCharFirstRowY',0.22)*h);
  const c2y=Math.round((alNum('alCharFirstRowY',0.22)+alNum('alCharRowStepY',0.065))*h);
  const cy=Math.round((alNum('alCharFirstRowY',0.22)+(slot-1)*alNum('alCharRowStepY',0.065))*h);
  const plx=Math.round(alNum('alPlayButtonX',0.82)*w);
  const ply=Math.round(alNum('alPlayButtonY',0.88)*h);
  const pts={email:[ex,ey],password:[px,py],login:[lx,ly],char1:[cx,c1y],char2:[cx,c2y],play:[plx,ply]};
  for(const [k,xy] of Object.entries(pts)){
    const pe=$('alCalibPx_'+k);
    if(pe) pe.textContent=`${xy[0]}, ${xy[1]} px`;
  }
  const el=$('alPxPreview');
  if(!el) return;
  el.textContent=t('al_px_preview_fmt')
    .replace('{w}',w).replace('{h}',h)
    .replace('{ex}',ex).replace('{ey}',ey)
    .replace('{px}',px).replace('{py}',py)
    .replace('{lx}',lx).replace('{ly}',ly)
    .replace('{slot}',slot).replace('{cx}',cx).replace('{cy}',cy)
    .replace('{plx}',plx).replace('{ply}',ply);
}
function alCalibTargetLabel(target){
  const k='al_calib_tgt_'+target;
  return (I18N[lang]&&I18N[lang][k])||(I18N.en&&I18N.en[k])||target;
}
function setAutoLoginCalibBusy(busy,pickingTarget){
  alState.calibBusy=!!busy;
  alState.pickingTarget=pickingTarget||'';
  document.querySelectorAll('[data-al-calib-btn="1"]').forEach(btn=>{ btn.disabled=!!busy; });
  ['email','password','login','char1','char2','play'].forEach(k=>{
    const item=$('alCalibItem_'+k);
    if(item) item.classList.toggle('picking',!!busy && k===alState.pickingTarget);
  });
}
function renderAutoLoginPickBanner(){
  const el=$('alPickBanner'); if(!el) return;
  const b=alState.lastPickBanner;
  if(!b){
    el.className='al-pick-banner';
    el.textContent='';
    return;
  }
  const name=alCalibTargetLabel(b.target||'');
  if(b.kind==='wait'){
    el.className='al-pick-banner picking';
    el.textContent=t('al_pick_wait').replace('{sec}',String(b.sec||15)).replace('{name}',name);
  }else if(b.kind==='pick_ok'){
    el.className='al-pick-banner ok';
    el.textContent=t('al_pick_ok').replace('{name}',name).replace('{px}',String(b.px)).replace('{py}',String(b.py));
  }else if(b.kind==='pick_cancelled'){
    el.className='al-pick-banner warn';
    el.textContent=t('al_pick_cancelled').replace('{name}',name);
  }else if(b.kind==='pick_err'){
    el.className='al-pick-banner err';
    el.textContent=t('al_pick_err').replace('{name}',name).replace('{err}',b.err||'');
  }else if(b.kind==='test_running'){
    el.className='al-pick-banner info';
    el.textContent=t('al_test_running').replace('{name}',name);
  }else if(b.kind==='test_ok'){
    el.className='al-pick-banner info';
    el.textContent=t('al_test_ok')
      .replace('{sx}',String(b.sx)).replace('{sy}',String(b.sy))
      .replace('{lx}',String(b.lx)).replace('{ly}',String(b.ly));
  }else if(b.kind==='test_err'){
    el.className='al-pick-banner err';
    el.textContent=t('al_test_err').replace('{name}',name).replace('{err}',b.err||'');
  }
}
async function pickAutoLoginPoint(target){
  if(alState.calibBusy) return;
  const timeoutSec=15;
  setAutoLoginCalibBusy(true,target);
  alState.lastPickBanner={kind:'wait',target,sec:timeoutSec};
  renderAutoLoginPickBanner();
  try{
    const r=await fetch('/api/autologin/pick-point',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify({target,timeoutSec})
    });
    const res=await r.json().catch(()=>({ok:false,error:'HTTP '+r.status}));
    if(res.ok){
      if(res.config) applyAutoLoginConfigToForm(res.config);
      else updateAutoLoginPixelPreview();
      const {w,h}=getAutoLoginReqSize();
      const px=Number.isFinite(res.pixelX)?res.pixelX:Math.round((Number(res.ratioX)||0)*(res.windowWidth||w));
      const py=Number.isFinite(res.pixelY)?res.pixelY:Math.round((Number(res.ratioY)||0)*(res.windowHeight||h));
      alState.lastPickBanner={kind:'pick_ok',target,px,py};
      checkAutoLoginWindow();
    }else if(res.cancelled){
      alState.lastPickBanner={kind:'pick_cancelled',target};
    }else{
      alState.lastPickBanner={kind:'pick_err',target,err:res.error||('HTTP '+r.status)};
    }
    renderAutoLoginPickBanner();
  }catch(e){
    alState.lastPickBanner={kind:'pick_err',target,err:e.message};
    renderAutoLoginPickBanner();
  }finally{
    setAutoLoginCalibBusy(false,'');
  }
}
async function testAutoLoginPoint(target){
  if(alState.calibBusy) return;
  setAutoLoginCalibBusy(true,'');
  alState.lastPickBanner={kind:'test_running',target};
  renderAutoLoginPickBanner();
  try{
    const r=await fetch('/api/autologin/test-point',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify({target})
    });
    const res=await r.json().catch(()=>({ok:false,error:'HTTP '+r.status}));
    if(!r.ok || !res.ok){
      alState.lastPickBanner={kind:'test_err',target,err:res.error||('HTTP '+r.status)};
    }else{
      alState.lastPickBanner={kind:'test_ok',target,sx:res.screenX,sy:res.screenY,lx:res.localX,ly:res.localY};
    }
    renderAutoLoginPickBanner();
  }catch(e){
    alState.lastPickBanner={kind:'test_err',target,err:e.message};
    renderAutoLoginPickBanner();
  }finally{
    setAutoLoginCalibBusy(false,'');
  }
}
function updateAutoLoginResolutionUi(){
  const {w,h}=getAutoLoginReqSize();
  if($('alWinReqBadge')) $('alWinReqBadge').textContent=`${w} × ${h}`;
  if($('alWinReqBody')) $('alWinReqBody').innerHTML=t('al_win_req_body').replace('{w}',w).replace('{h}',h);
  if($('alBtnResizeWin')) $('alBtnResizeWin').textContent=t('al_win_btn_resize').replace('{w}',w).replace('{h}',h);
  document.querySelectorAll('.al-preset-btn').forEach(btn=>{
    const pw=parseInt(btn.getAttribute('data-w'),10);
    const ph=parseInt(btn.getAttribute('data-h'),10);
    btn.classList.toggle('active',pw===w&&ph===h);
  });
  updateAutoLoginPixelPreview();
  if(!alState.lastWindowCheck) renderAutoLoginWindowCheck(null);
}
function onAutoLoginResolutionChanged(){
  updateAutoLoginResolutionUi();
}
function applyAutoLoginResPreset(w,h){
  if($('alReqW')) $('alReqW').value=String(w);
  if($('alReqH')) $('alReqH').value=String(h);
  updateAutoLoginResolutionUi();
}
function renderAutoLoginWindowCheck(wc){
  if(wc!==undefined) alState.lastWindowCheck=wc;
  const cur=alState.lastWindowCheck;
  const pill=$('alWinStatusPill');
  if(!pill) return;
  const req=getAutoLoginReqSize();
  const rw=(cur&&Number.isFinite(cur.requiredWidth)&&cur.requiredWidth>0)?cur.requiredWidth:req.w;
  const rh=(cur&&Number.isFinite(cur.requiredHeight)&&cur.requiredHeight>0)?cur.requiredHeight:req.h;
  if(!cur||!cur.windowFound){
    pill.className='b-badge b-muted al-win-pill';
    pill.textContent=t('al_win_status_not_found').replace('{rw}',rw).replace('{rh}',rh);
    return;
  }
  const cw=cur.currentWidth||0;
  const ch=cur.currentHeight||0;
  if(cur.sizeMatched){
    pill.className='b-badge b-ok al-win-pill';
    pill.textContent=t('al_win_status_matched').replace('{cw}',cw).replace('{ch}',ch);
  }else{
    pill.className='b-badge b-err al-win-pill';
    pill.textContent=t('al_win_status_mismatch').replace('{cw}',cw).replace('{ch}',ch).replace('{rw}',rw).replace('{rh}',rh);
  }
}
function renderAutoLoginWinAction(){
  const el=$('alWinActionMsg'); if(!el) return;
  const act=alState.lastWinAction;
  if(!act){
    el.style.display='none';
    el.textContent='';
    return;
  }
  el.style.display='block';
  el.style.color=act.isErr?'#ff8f96':(act.isInfo?'#9cf':'#7ff0a4');
  if(act.key){
    el.textContent=t(act.key)+(act.suffix||'');
  }else{
    el.textContent=(lang==='zh'?(act.zh||act.en):(act.en||act.zh))||'';
  }
}
async function checkAutoLoginWindow(){
  const btn=$('alBtnCheckWin');
  if(btn) btn.disabled=true;
  try{
    const r=await fetch('/api/autologin/window-check');
    if(!r.ok) return null;
    const wc=await r.json();
    renderAutoLoginWindowCheck(wc);
    return wc;
  }catch{
    return null;
  }finally{
    if(btn) btn.disabled=false;
  }
}
async function resizeAutoLoginWindow(){
  const btn=$('alBtnResizeWin');
  if(btn) btn.disabled=true;
  alState.lastWinAction={key:'al_win_resizing',isInfo:true,isErr:false};
  renderAutoLoginWinAction();
  try{
    const r=await fetch('/api/autologin/resize-window',{method:'POST'});
    const res=await r.json().catch(()=>({ok:false,error:'HTTP '+r.status}));
    if(res.windowCheck) renderAutoLoginWindowCheck(res.windowCheck);
    else await checkAutoLoginWindow();
    if(!r.ok||!res.ok){
      const detail=res.error||(res.windowCheck&&(lang==='zh'?res.windowCheck.messageZh:res.windowCheck.messageEn))||('HTTP '+r.status);
      alState.lastWinAction={key:'al_win_resize_err',suffix:detail,isErr:true};
    }else{
      const wc=res.windowCheck;
      if(wc&&(wc.messageZh||wc.messageEn)){
        alState.lastWinAction={zh:wc.messageZh,en:wc.messageEn,isErr:false};
      }else{
        alState.lastWinAction={key:'al_win_resize_ok',isErr:false};
      }
    }
    renderAutoLoginWinAction();
  }catch(e){
    alState.lastWinAction={key:'al_win_resize_err',suffix:e.message,isErr:true};
    renderAutoLoginWinAction();
  }finally{
    if(btn) btn.disabled=false;
  }
}
function refreshAutoLoginI18n(){
  updateAutoLoginPwdUi();
  updateAutoLoginPollBadge();
  updateAutoLoginResolutionUi();
  renderAutoLoginWindowCheck();
  renderAutoLoginWinAction();
  renderAutoLoginPickBanner();
  if(alState.lastStatus) renderAutoLoginStatus(alState.lastStatus);
  if(alState.lastDetectStatus && $('alDetectMsg')){
    $('alDetectMsg').textContent=t(alState.lastDetectStatus);
  }
}
function applyAutoLoginConfigToForm(cfg){
  if(!cfg) return;
  if($('alExePath')) $('alExePath').value=cfg.gameExePath||'';
  if($('alLaunchArgs')) $('alLaunchArgs').value=cfg.launchArgs||'';
  if($('alEmail')) $('alEmail').value=cfg.accountEmail||'';
  if($('alPassword')) $('alPassword').value='';
  alState.hasPassword=!!cfg.hasPassword;
  alState.passwordMask=cfg.passwordMask||'';
  if($('alCharName')) $('alCharName').value=cfg.characterName||'';
  const slot1=Math.max(1,Math.min(24,(Number.isFinite(cfg.characterSlotIndex)?cfg.characterSlotIndex:0)+1));
  if($('alCharSlot')) $('alCharSlot').value=String(slot1);
  if($('alReqW')) $('alReqW').value=String(cfg.requiredWindowWidth??1920);
  if($('alReqH')) $('alReqH').value=String(cfg.requiredWindowHeight??1080);
  if($('alAutoLaunch')) $('alAutoLaunch').checked=cfg.autoLaunchIfNotRunning!==false;
  if($('alAutoSelect')) $('alAutoSelect').checked=cfg.autoSelectCharacter!==false;
  if($('alEnforceSize')) $('alEnforceSize').checked=cfg.enforceWindowSize!==false;
  if($('alAutoResize')) $('alAutoResize').checked=!!cfg.autoResizeWindow;

  const numMap=[
    ['alWindowWaitTimeoutSec','windowWaitTimeoutSec',60],
    ['alLoginWaitTimeoutSec','loginWaitTimeoutSec',45],
    ['alCharSelectWaitTimeoutSec','charSelectWaitTimeoutSec',45],
    ['alEnterGameWaitTimeoutSec','enterGameWaitTimeoutSec',60],
    ['alEmailFieldX','emailFieldX',0.5],
    ['alEmailFieldY','emailFieldY',0.58],
    ['alPasswordFieldX','passwordFieldX',0.5],
    ['alPasswordFieldY','passwordFieldY',0.64],
    ['alLoginButtonX','loginButtonX',0.5],
    ['alLoginButtonY','loginButtonY',0.72],
    ['alCharListX','charListX',0.82],
    ['alCharFirstRowY','charFirstRowY',0.22],
    ['alCharRowStepY','charRowStepY',0.065],
    ['alPlayButtonX','playButtonX',0.82],
    ['alPlayButtonY','playButtonY',0.88]
  ];
  for(const [id,key,def] of numMap){
    const el=$(id);
    if(el) el.value=String(cfg[key]??def);
  }
  updateAutoLoginPwdUi();
  updateAutoLoginResolutionUi();
}
function collectAutoLoginConfigPayload(clearPwd){
  const slot1=Math.max(1,Math.min(24,alInt('alCharSlot',1)));
  const payload={
    gameExePath:($('alExePath')?.value||'').trim(),
    launchArgs:($('alLaunchArgs')?.value||'').trim(),
    accountEmail:($('alEmail')?.value||'').trim(),
    characterName:($('alCharName')?.value||'').trim(),
    characterSlotIndex:slot1-1,
    requiredWindowWidth:alInt('alReqW',1920),
    requiredWindowHeight:alInt('alReqH',1080),
    enforceWindowSize:!!$('alEnforceSize')?.checked,
    autoResizeWindow:!!$('alAutoResize')?.checked,
    autoLaunchIfNotRunning:!!$('alAutoLaunch')?.checked,
    autoSelectCharacter:!!$('alAutoSelect')?.checked,
    windowWaitTimeoutSec:alInt('alWindowWaitTimeoutSec',60),
    loginWaitTimeoutSec:alInt('alLoginWaitTimeoutSec',45),
    charSelectWaitTimeoutSec:alInt('alCharSelectWaitTimeoutSec',45),
    enterGameWaitTimeoutSec:alInt('alEnterGameWaitTimeoutSec',60),
    emailFieldX:alNum('alEmailFieldX',0.5),
    emailFieldY:alNum('alEmailFieldY',0.58),
    passwordFieldX:alNum('alPasswordFieldX',0.5),
    passwordFieldY:alNum('alPasswordFieldY',0.64),
    loginButtonX:alNum('alLoginButtonX',0.5),
    loginButtonY:alNum('alLoginButtonY',0.72),
    charListX:alNum('alCharListX',0.82),
    charFirstRowY:alNum('alCharFirstRowY',0.22),
    charRowStepY:alNum('alCharRowStepY',0.065),
    playButtonX:alNum('alPlayButtonX',0.82),
    playButtonY:alNum('alPlayButtonY',0.88)
  };
  if(clearPwd){
    payload.clearPassword=true;
  }else{
    const rawPwd=$('alPassword')?.value||'';
    if(rawPwd.length>0) payload.password=rawPwd;
    payload.clearPassword=false;
  }
  return payload;
}
function showAutoLoginToast(msg,isErr){
  const fb=$('alSaveFeedback'), toast=$('alSaveToast');
  if(fb){
    fb.style.color=isErr?'#ff8f96':'#7ff0a4';
    fb.textContent=msg||'';
  }
  if(toast && !isErr){
    toast.textContent=msg||t('al_saved_ok');
    toast.classList.add('show');
    clearTimeout(alState.toastTimer);
    alState.toastTimer=setTimeout(()=>toast.classList.remove('show'),2000);
  }
}
async function loadAutoLoginConfig(){
  try{
    const r=await fetch('/api/autologin/config');
    if(!r.ok) return;
    const cfg=await r.json();
    applyAutoLoginConfigToForm(cfg);
  }catch{}
}
async function saveAutoLoginConfig(clearPwd){
  try{
    const payload=collectAutoLoginConfigPayload(!!clearPwd);
    const r=await fetch('/api/autologin/config',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify(payload)
    });
    const res=await r.json().catch(()=>({ok:false,error:'HTTP '+r.status}));
    if(!r.ok || !res.ok){
      showAutoLoginToast(t('al_save_err')+(res.error||('HTTP '+r.status)),true);
      return false;
    }
    if($('alPassword')) $('alPassword').value='';
    if(res.config) applyAutoLoginConfigToForm(res.config);
    else if(clearPwd){ alState.hasPassword=false; alState.passwordMask=''; updateAutoLoginPwdUi(); }
    showAutoLoginToast(clearPwd?t('al_pwd_cleared'):t('al_saved_ok'),false);
    checkAutoLoginWindow();
    return true;
  }catch(e){
    showAutoLoginToast(t('al_save_err')+e.message,true);
    return false;
  }
}
async function clearAutoLoginPassword(){
  await saveAutoLoginConfig(true);
}
async function detectAutoLoginExe(){
  const btn=$('alBtnDetect'), msg=$('alDetectMsg');
  if(btn) btn.disabled=true;
  alState.lastDetectStatus='al_detecting';
  if(msg){ msg.style.color='#9cf'; msg.textContent=t('al_detecting'); }
  try{
    const r=await fetch('/api/autologin/detect-exe');
    const res=await r.json();
    if(res.found && res.path){
      if($('alExePath')) $('alExePath').value=res.path;
      alState.lastDetectStatus='al_detect_found';
      if(msg){ msg.style.color='#7ff0a4'; msg.textContent=t('al_detect_found'); }
    }else{
      alState.lastDetectStatus='al_detect_not_found';
      if(msg){ msg.style.color='#ffd266'; msg.textContent=t('al_detect_not_found'); }
    }
  }catch(e){
    alState.lastDetectStatus='';
    if(msg){ msg.style.color='#ff8f96'; msg.textContent=t('al_err_prefix')+e.message; }
  }finally{
    if(btn) btn.disabled=false;
  }
}
function renderAutoLoginStatus(st){
  if(!st) return;
  alState.lastStatus=st;
  const running=!!st.running;
  const dryRun=!!st.dryRun;
  const pct=Math.max(0,Math.min(100,Math.round(Number(st.progressPct)||0)));

  const pill=$('alStatePill');
  if(pill){
    pill.className='b-badge '+alStateBadgeClass(st);
    pill.textContent=alStateLabel(st.state);
  }
  const dryBadge=$('alDryBadge');
  if(dryBadge){
    dryBadge.style.display=dryRun?'inline-block':'none';
    dryBadge.textContent=t('al_badge_dry');
  }
  if($('alProgressPct')) $('alProgressPct').textContent=pct+'%';
  const bar=$('alProgressBar');
  if(bar){
    bar.style.width=pct+'%';
    bar.className='al-progress-fill'+(st.lastError?' err':(dryRun?' dry':''));
  }

  if($('alStepMsg')){
    const msg=lang==='zh'?(st.messageZh||st.messageEn||''):(st.messageEn||st.messageZh||'');
    $('alStepMsg').textContent=msg||t('al_step_idle');
  }
  renderAutoLoginObservation(st.observation);

  const errEl=$('alErrorBox');
  if(errEl){
    if(st.lastError){
      errEl.style.display='block';
      errEl.textContent=t('al_err_prefix')+st.lastError;
    }else{
      errEl.style.display='none';
      errEl.textContent='';
    }
  }

  if($('alBtnDryRun')) $('alBtnDryRun').disabled=running;
  if($('alBtnStart')) $('alBtnStart').disabled=running;
  if($('alBtnStop')) $('alBtnStop').disabled=!running;

  const logsEl=$('alLogs');
  if(logsEl){
    const atBottom=logsEl.scrollTop+logsEl.clientHeight>=logsEl.scrollHeight-24;
    const arr=Array.isArray(st.logs)?st.logs:[];
    if(!arr.length){
      logsEl.innerHTML=`<span style="color:#667">${escHtml(t('al_logs_empty'))}</span>`;
    }else{
      logsEl.innerHTML=arr.map(line=>{
        const raw=typeof line==='string'?line:String(line??'');
        const safe=escHtml(raw);
        if(raw.includes('[ERROR]')||raw.includes('[FAIL]')) return `<span style="color:#ff8f96">${safe}</span>`;
        if(raw.includes('[DRY-RUN]')||raw.includes('[DRY]')) return `<span style="color:#ffd266">${safe}</span>`;
        if(raw.includes('[WARN]')||raw.includes('CAPTCHA')||raw.includes('2FA')) return `<span style="color:#ffb86c">${safe}</span>`;
        if(raw.includes('[OK]')||raw.includes('InGame')||raw.includes('Completed')) return `<span style="color:#7ff0a4">${safe}</span>`;
        return safe;
      }).join('\n');
    }
    if(atBottom) logsEl.scrollTop=logsEl.scrollHeight;
  }
}
function renderAutoLoginObservation(obs){
  const badge=$('alObsScreenBadge');
  const nextEl=$('alObsNextText');
  if(!badge || !nextEl) return;
  if(!obs){
    badge.className='b-badge b-muted';
    badge.textContent='—';
    return;
  }
  const scr=obs.screen||'';
  let cls='b-muted';
  if(scr==='InGame') cls='b-ok';
  else if(scr==='CharacterSelectScreen' || scr==='LoadingScreen' || scr==='ConnectingOrQueue') cls='b-info';
  else if(scr==='LoginScreen') cls='b-warn';
  else if(scr==='LoginErrorModal' || scr==='CaptchaOrUnlock2FA') cls='b-err';
  badge.className='b-badge '+cls;
  const label=lang==='zh'?(obs.screenZh||obs.screenEn||scr):(obs.screenEn||obs.screenZh||scr);
  const mem=obs.hasLiveMemoryUi?(' '+t('al_obs_mem_tag')):'';
  const detail=obs.detail?(' · '+obs.detail):'';
  badge.textContent=label+mem+detail;
  const nextMsg=lang==='zh'?(obs.nextActionZh||obs.nextActionEn||''):(obs.nextActionEn||obs.nextActionZh||'');
  nextEl.textContent=t('al_obs_next_prefix')+nextMsg;
}
function isAutoLoginTabVisible(){
  const panel=$('tab-autologin');
  return activeTab==='autologin' && !!panel && panel.classList.contains('active');
}
function startAutoLoginPolling(){
  if(!isAutoLoginTabVisible()){
    stopAutoLoginPolling();
    return;
  }
  if(alState.pollTimer) return;
  alState.pollTimer=setInterval(()=>{
    if(!isAutoLoginTabVisible() || (alState.lastStatus && !alState.lastStatus.running)){
      stopAutoLoginPolling();
      return;
    }
    pollAutoLoginStatus();
  },600);
  updateAutoLoginPollBadge();
}
function stopAutoLoginPolling(){
  if(alState.pollTimer){
    clearInterval(alState.pollTimer);
    alState.pollTimer=null;
  }
  updateAutoLoginPollBadge();
}
async function pollAutoLoginStatus(){
  if(!isAutoLoginTabVisible()){
    stopAutoLoginPolling();
    return;
  }
  if(alState.pollInFlight) return;
  alState.pollInFlight=true;
  try{
    const r=await fetch('/api/autologin/status');
    if(!r.ok) return;
    const st=await r.json();
    renderAutoLoginStatus(st);
    if(st.running && isAutoLoginTabVisible()) startAutoLoginPolling();
    else stopAutoLoginPolling();
  }catch{
    if(!isAutoLoginTabVisible()) stopAutoLoginPolling();
  }
  finally{ alState.pollInFlight=false; }
}
async function startAutoLogin(dryRun){
  const errEl=$('alErrorBox');
  if(errEl){ errEl.style.display='none'; errEl.textContent=''; }
  try{
    const r=await fetch('/api/autologin/start',{
      method:'POST',
      headers:{'Content-Type':'application/json'},
      body:JSON.stringify({dryRun:!!dryRun})
    });
    const res=await r.json().catch(()=>({ok:false,error:'HTTP '+r.status}));
    if(!r.ok || !res.ok){
      if(errEl){
        errEl.style.display='block';
        errEl.textContent=t('al_err_prefix')+(res.error||('HTTP '+r.status));
      }
      return;
    }
    if(res.status){
      renderAutoLoginStatus(res.status);
      if(res.status.running && isAutoLoginTabVisible()) startAutoLoginPolling();
      else stopAutoLoginPolling();
    }else if(isAutoLoginTabVisible()){
      startAutoLoginPolling();
      pollAutoLoginStatus();
    }
  }catch(e){
    if(errEl){
      errEl.style.display='block';
      errEl.textContent=t('al_err_prefix')+e.message;
    }
  }
}
async function stopAutoLogin(){
  try{
    const r=await fetch('/api/autologin/stop',{method:'POST'});
    const res=await r.json().catch(()=>({}));
    if(res.status){
      renderAutoLoginStatus(res.status);
      if(!res.status.running) stopAutoLoginPolling();
    }else{
      await pollAutoLoginStatus();
    }
  }catch{}
}
async function loadAutoLoginTab(){
  await Promise.all([loadAutoLoginConfig(),pollAutoLoginStatus(),checkAutoLoginWindow()]);
}

async function initApp(){
  try{
    settings=await(await fetch('/api/settings')).json();
    if(settings.language){lang=settings.language;localStorage.setItem('poe2radar_lang',lang);}
  }catch{}
  applyI18n();
  refresh();refreshWatched();
  setInterval(refresh,2000);setInterval(inspAutoTick,2000);setInterval(pollScriptStatus,600);
}
initApp();
</script></body></html>
""";
}
