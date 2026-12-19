namespace POE2Radar.Overlay.Web;

public static class PassiveTreeHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>POE2 天赋树模拟器 | Passive Skill Tree</title>
<link rel="icon" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 32 32'%3E%3Crect width='32' height='32' rx='6' fill='%230b0d12'/%3E%3Ccircle cx='16' cy='16' r='9' fill='none' stroke='%23e6b85c' stroke-width='2.5'/%3E%3Ccircle cx='16' cy='16' r='3.5' fill='%23f8d486'/%3E%3C/svg%3E">
<style>
:root {
  --bg-canvas: #0b0d12;
  --bg-bar: #11151f;
  --bg-panel: #10141e;
  --bg-card: #161c2a;
  --bg-card-hover: #1d2538;
  --bg-input: #0d111a;
  --border: #253047;
  --border-strong: #374766;
  --text: #e6ecf8;
  --text-muted: #94a3b8;
  --text-dim: #64748b;
  --gold: #e6b85c;
  --gold-bright: #f8d486;
  --gold-dim: rgba(230, 184, 92, 0.16);
  --cyan: #38bdf8;
  --cyan-dim: rgba(56, 189, 248, 0.16);
  --orange: #fb923c;
  --orange-dim: rgba(251, 146, 60, 0.16);
  --purple: #c084fc;
  --purple-dim: rgba(192, 132, 252, 0.16);
  --green: #34d399;
  --green-dim: rgba(52, 211, 153, 0.15);
  --red: #f87171;
  --red-dim: rgba(248, 113, 113, 0.16);
  --amber: #f59e0b;
  --amber-dim: rgba(245, 158, 11, 0.15);
  --str: #ef4444;
  --dex: #22c55e;
  --int: #3b82f6;
}
* { box-sizing: border-box; margin: 0; padding: 0; }
html, body {
  width: 100%; height: 100%; overflow: hidden;
  background: var(--bg-canvas); color: var(--text);
  font-family: 'Microsoft YaHei UI', 'Segoe UI', system-ui, -apple-system, sans-serif;
  font-size: 13px; line-height: 1.4;
  user-select: none;
}
.app-shell {
  display: flex; flex-direction: column; width: 100vw; height: 100vh;
}

/* Top Command Bar */
.topbar {
  min-height: 52px; padding: 6px 12px;
  background: linear-gradient(180deg, #161c2b 0%, #10141f 100%);
  border-top: 2px solid rgba(230, 184, 92, 0.45);
  border-bottom: 1px solid var(--border);
  display: flex; align-items: center; gap: 8px; flex-wrap: wrap;
  z-index: 30;
}
.brand {
  display: flex; align-items: center; gap: 7px;
  font-weight: 700; font-size: 14px; color: var(--gold-bright);
  letter-spacing: 0.3px; white-space: nowrap; margin-right: 4px;
}
.brand-gem {
  width: 12px; height: 12px; transform: rotate(45deg);
  background: linear-gradient(135deg, var(--gold-bright), #a16207);
  border: 1px solid #fef08a; box-shadow: 0 0 8px rgba(230, 184, 92, 0.5);
  flex-shrink: 0;
}
.ctrl-group {
  display: flex; align-items: center; gap: 5px;
}
.divider {
  width: 1px; height: 22px; background: var(--border); margin: 0 2px;
}
select, input[type="text"], textarea {
  background: var(--bg-input); color: var(--text);
  border: 1px solid var(--border); border-radius: 5px;
  font-family: inherit; font-size: 12px; outline: none;
  transition: border-color 0.15s, box-shadow 0.15s;
}
select { height: 30px; padding: 0 8px; cursor: pointer; }
input[type="text"] { height: 30px; padding: 0 9px; }
select:focus, input[type="text"]:focus, textarea:focus {
  border-color: var(--gold); box-shadow: 0 0 0 2px rgba(230, 184, 92, 0.16);
}
.btn {
  height: 30px; padding: 0 10px;
  background: var(--bg-card); color: var(--text);
  border: 1px solid var(--border); border-radius: 5px;
  font-family: inherit; font-size: 12px; font-weight: 500;
  cursor: pointer; display: inline-flex; align-items: center; gap: 5px;
  white-space: nowrap; transition: all 0.14s ease;
}
.btn:hover:not(:disabled) {
  background: var(--bg-card-hover); border-color: var(--border-strong);
}
.btn:disabled { opacity: 0.42; cursor: not-allowed; }
.btn-sm { height: 25px; padding: 0 8px; font-size: 11px; }
.btn-gold {
  background: linear-gradient(180deg, rgba(230, 184, 92, 0.24), rgba(161, 98, 7, 0.24));
  border-color: rgba(230, 184, 92, 0.65); color: var(--gold-bright); font-weight: 600;
}
.btn-gold:hover:not(:disabled) {
  background: linear-gradient(180deg, rgba(230, 184, 92, 0.36), rgba(161, 98, 7, 0.34));
  border-color: var(--gold-bright);
}
.btn-green {
  background: rgba(52, 211, 153, 0.16); border-color: rgba(52, 211, 153, 0.55); color: #6ee7b7;
}
.btn-green:hover:not(:disabled) { background: rgba(52, 211, 153, 0.28); }
.btn-amber {
  background: rgba(245, 158, 11, 0.22); border-color: rgba(245, 158, 11, 0.7); color: #fcd34d; font-weight: 600;
}
.btn-amber:hover:not(:disabled) { background: rgba(245, 158, 11, 0.34); }
.btn-red {
  background: rgba(248, 113, 113, 0.16); border-color: rgba(248, 113, 113, 0.5); color: #fca5a5;
}
.btn-red:hover:not(:disabled) { background: rgba(248, 113, 113, 0.28); }

/* Segmented Layer Toggle */
.seg-group {
  display: inline-flex; background: var(--bg-input);
  border: 1px solid var(--border); border-radius: 6px; padding: 2px; gap: 2px;
}
.seg-btn {
  height: 24px; padding: 0 9px; border: none; border-radius: 4px;
  background: transparent; color: var(--text-muted);
  font-family: inherit; font-size: 11.5px; font-weight: 600;
  cursor: pointer; transition: all 0.14s; white-space: nowrap;
}
.seg-btn:hover { color: var(--text); }
.seg-btn.active-main { background: var(--gold-dim); color: var(--gold-bright); box-shadow: inset 0 0 0 1px rgba(230,184,92,0.5); }
.seg-btn.active-set1 { background: var(--cyan-dim); color: var(--cyan); box-shadow: inset 0 0 0 1px rgba(56,189,248,0.5); }
.seg-btn.active-set2 { background: var(--orange-dim); color: var(--orange); box-shadow: inset 0 0 0 1px rgba(251,146,60,0.5); }

/* Search Bar */
.search-wrap {
  position: relative; display: flex; align-items: center; gap: 4px;
}
.search-wrap input { width: 210px; padding-right: 54px; }
.search-badge {
  position: absolute; right: 78px; top: 50%; transform: translateY(-50%);
  font-size: 11px; color: var(--gold-bright); background: rgba(230,184,92,0.16);
  padding: 1px 6px; border-radius: 10px; pointer-events: none; display: none;
}
.search-badge.visible { display: inline-block; }
.search-dropdown {
  position: absolute; top: 34px; left: 0; width: 340px; max-height: 360px;
  overflow-y: auto; background: #141926; border: 1px solid var(--border-strong);
  border-radius: 7px; box-shadow: 0 12px 32px rgba(0, 0, 0, 0.7);
  z-index: 60; display: none;
}
.search-dropdown.open { display: block; }
.search-item {
  padding: 7px 10px; border-bottom: 1px solid rgba(37, 48, 71, 0.65);
  display: flex; align-items: flex-start; justify-content: space-between; gap: 8px;
  cursor: pointer; transition: background 0.12s;
}
.search-item:hover { background: var(--bg-card-hover); }
.search-item-title { font-weight: 600; color: var(--text); font-size: 12px; }
.search-item-sub { font-size: 11px; color: var(--text-muted); margin-top: 2px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 240px; }

/* Main Split Workspace */
.workspace {
  flex: 1; min-height: 0; display: flex; position: relative;
}
.stage-wrap {
  flex: 1; min-width: 0; position: relative; overflow: hidden;
  background: radial-gradient(circle at 50% 50%, #111726 0%, #0b0d12 72%);
}
#canvas-wrap {
  width: 100%; height: 100%; position: relative; cursor: grab;
}
#canvas-wrap.dragging { cursor: grabbing; }
#canvas-wrap.hover-node { cursor: pointer; }
#canvas-wrap canvas { display: block; width: 100%; height: 100%; }

/* Floating Banners on Canvas */
.banner-stack {
  position: absolute; top: 12px; left: 50%; transform: translateX(-50%);
  display: flex; flex-direction: column; align-items: center; gap: 8px;
  z-index: 40; pointer-events: none; max-width: calc(100% - 28px);
}
.banner {
  pointer-events: auto;
  display: none; align-items: center; gap: 10px; flex-wrap: wrap;
  padding: 8px 14px; border-radius: 8px; font-size: 12.5px;
  backdrop-filter: blur(8px); box-shadow: 0 8px 24px rgba(0, 0, 0, 0.55);
}
.banner.visible { display: flex; }
.banner-orphan {
  background: rgba(45, 29, 8, 0.94); border: 1px solid rgba(245, 158, 11, 0.75); color: #fde68a;
}
.banner-plan {
  background: rgba(24, 28, 58, 0.94); border: 1px solid rgba(129, 140, 248, 0.75); color: #c7d2fe;
}
.toast {
  pointer-events: auto;
  padding: 6px 14px; border-radius: 7px; font-size: 12px;
  background: rgba(17, 23, 36, 0.94); border: 1px solid var(--border-strong); color: var(--text);
  box-shadow: 0 8px 24px rgba(0, 0, 0, 0.55);
  opacity: 0; transform: translateY(-6px); transition: opacity 0.18s, transform 0.18s;
  display: none;
}
.toast.visible { display: block; opacity: 1; transform: translateY(0); }
.toast.err { border-color: var(--red); color: #fecaca; background: rgba(48, 16, 20, 0.95); }
.toast.ok { border-color: var(--green); color: #a7f3d0; background: rgba(11, 38, 30, 0.95); }

/* Bottom HUD & Legend */
.hud-left {
  position: absolute; left: 12px; bottom: 12px; z-index: 25;
  display: flex; align-items: center; gap: 8px;
  padding: 5px 10px; border-radius: 7px;
  background: rgba(14, 18, 28, 0.86); border: 1px solid rgba(55, 71, 102, 0.65);
  backdrop-filter: blur(6px); font-size: 11.5px; color: var(--text-muted);
  font-family: 'Consolas', 'Cascadia Code', monospace;
}
.hud-left b { color: var(--text); font-weight: 600; }
.hud-zoom-btn {
  width: 20px; height: 20px; border-radius: 4px; border: 1px solid var(--border);
  background: var(--bg-card); color: var(--text); cursor: pointer;
  display: inline-flex; align-items: center; justify-content: center; font-size: 13px;
}
.hud-zoom-btn:hover { background: var(--bg-card-hover); border-color: var(--gold); }

.hud-legend {
  position: absolute; right: 12px; bottom: 12px; z-index: 25;
  display: flex; align-items: center; gap: 10px; flex-wrap: wrap;
  padding: 5px 11px; border-radius: 7px;
  background: rgba(14, 18, 28, 0.86); border: 1px solid rgba(55, 71, 102, 0.65);
  backdrop-filter: blur(6px); font-size: 11px; color: var(--text-muted);
}
.legend-dot {
  display: inline-flex; align-items: center; gap: 4px;
}
.dot { width: 8px; height: 8px; border-radius: 50%; display: inline-block; }

/* Floating Node Tooltip */
.tooltip {
  position: fixed; z-index: 80; pointer-events: none;
  min-width: 240px; max-width: 360px;
  background: rgba(13, 17, 26, 0.96);
  border: 1px solid rgba(230, 184, 92, 0.55);
  border-radius: 8px; padding: 10px 12px;
  box-shadow: 0 14px 36px rgba(0, 0, 0, 0.78);
  display: none;
}
.tooltip.visible { display: block; }
.tt-head {
  display: flex; align-items: center; justify-content: space-between; gap: 8px;
  border-bottom: 1px solid rgba(55, 71, 102, 0.6); padding-bottom: 6px; margin-bottom: 7px;
}
.tt-title { font-size: 13.5px; font-weight: 700; color: var(--gold-bright); }
.tt-sub { font-size: 11px; color: var(--text-dim); margin-top: 1px; }
.tt-badges { display: flex; gap: 4px; flex-wrap: wrap; margin-bottom: 6px; }
.badge {
  display: inline-flex; align-items: center; padding: 1px 6px; border-radius: 4px;
  font-size: 10.5px; font-weight: 600; border: 1px solid transparent;
}
.badge-kind { background: rgba(100,116,139,0.2); color: #cbd5e1; border-color: rgba(148,163,184,0.3); }
.badge-main { background: var(--gold-dim); color: var(--gold-bright); border-color: rgba(230,184,92,0.5); }
.badge-set1 { background: var(--cyan-dim); color: var(--cyan); border-color: rgba(56,189,248,0.5); }
.badge-set2 { background: var(--orange-dim); color: var(--orange); border-color: rgba(251,146,60,0.5); }
.badge-asc { background: var(--purple-dim); color: var(--purple); border-color: rgba(192,132,252,0.5); }
.badge-ok { background: var(--green-dim); color: var(--green); border-color: rgba(52,211,153,0.45); }
.badge-err { background: var(--red-dim); color: var(--red); border-color: rgba(248,113,113,0.45); }
.tt-stats { list-style: none; display: flex; flex-direction: column; gap: 3px; margin-bottom: 7px; }
.tt-stats li { font-size: 12px; color: #dbeafe; }
.tt-variant {
  padding: 4px 7px; border-radius: 5px; margin-bottom: 4px;
  background: rgba(30, 41, 59, 0.55); border: 1px solid rgba(55, 71, 102, 0.5);
  font-size: 11.5px; color: #cbd5e1;
}
.tt-variant.active {
  background: rgba(192, 132, 252, 0.16); border-color: rgba(192, 132, 252, 0.65); color: #f3e8ff;
}
.tt-cost {
  padding: 5px 8px; border-radius: 5px; font-size: 11.5px; font-weight: 600;
  margin-top: 4px;
}
.tt-cost.ok { background: var(--green-dim); color: #6ee7b7; border: 1px solid rgba(52,211,153,0.35); }
.tt-cost.bad { background: var(--red-dim); color: #fca5a5; border: 1px solid rgba(248,113,113,0.35); }
.tt-cost.info { background: rgba(100,116,139,0.16); color: var(--text-muted); }
.tt-hint { font-size: 10.5px; color: var(--text-dim); margin-top: 6px; }

/* Inline Choice Popover (Attribute / Variant) */
.popover {
  position: fixed; z-index: 90; min-width: 240px; max-width: 340px;
  background: #141a29; border: 1px solid var(--gold);
  border-radius: 8px; padding: 10px;
  box-shadow: 0 16px 40px rgba(0, 0, 0, 0.8);
  display: none;
}
.popover.visible { display: block; }
.pop-head {
  display: flex; align-items: center; justify-content: space-between;
  margin-bottom: 8px; padding-bottom: 6px; border-bottom: 1px solid var(--border);
  font-weight: 700; color: var(--gold-bright); font-size: 12.5px;
}
.pop-close {
  background: transparent; border: none; color: var(--text-muted); cursor: pointer; font-size: 15px; line-height: 1;
}
.pop-close:hover { color: var(--text); }
.pop-options { display: flex; flex-direction: column; gap: 6px; }
.pop-opt {
  text-align: left; padding: 7px 10px; border-radius: 6px;
  background: var(--bg-card); border: 1px solid var(--border); color: var(--text);
  cursor: pointer; font-family: inherit; font-size: 12px; transition: all 0.13s;
}
.pop-opt:hover { background: var(--bg-card-hover); border-color: var(--gold); }
.pop-opt.selected { background: var(--gold-dim); border-color: var(--gold-bright); color: var(--gold-bright); font-weight: 600; }
.pop-opt-str { border-left: 3px solid var(--str); }
.pop-opt-dex { border-left: 3px solid var(--dex); }
.pop-opt-int { border-left: 3px solid var(--int); }

/* Right Inspector Sidebar */
.sidebar {
  width: 405px; flex-shrink: 0;
  background: var(--bg-panel); border-left: 1px solid var(--border);
  display: flex; flex-direction: column; min-height: 0; z-index: 20;
}
.tabs-nav {
  display: flex; border-bottom: 1px solid var(--border); background: #0d111a;
}
.tab-btn {
  flex: 1; height: 38px; border: none; background: transparent;
  color: var(--text-muted); font-family: inherit; font-size: 12px; font-weight: 600;
  cursor: pointer; border-bottom: 2px solid transparent; transition: all 0.14s;
}
.tab-btn:hover { color: var(--text); background: rgba(255,255,255,0.02); }
.tab-btn.active {
  color: var(--gold-bright); border-bottom-color: var(--gold);
  background: rgba(230, 184, 92, 0.06);
}
.tab-body {
  flex: 1; min-height: 0; overflow-y: auto; padding: 12px;
  display: none; flex-direction: column; gap: 11px;
}
.tab-body.active { display: flex; }

.card {
  background: var(--bg-card); border: 1px solid var(--border);
  border-radius: 8px; padding: 10px 11px;
}
.card-title {
  font-size: 12px; font-weight: 700; color: var(--gold-bright);
  display: flex; align-items: center; justify-content: space-between;
  margin-bottom: 8px;
}
.card-amber {
  background: rgba(38, 25, 9, 0.72); border-color: rgba(245, 158, 11, 0.55);
}
.card-amber .card-title { color: #fbbf24; }

/* Point Budget Bars */
.budget-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-bottom: 8px; }
.budget-item {
  background: var(--bg-input); border: 1px solid var(--border);
  border-radius: 6px; padding: 6px 8px;
}
.budget-top {
  display: flex; justify-content: space-between; font-size: 11px; color: var(--text-muted); margin-bottom: 4px;
}
.budget-val { font-family: 'Consolas', monospace; font-weight: 700; color: var(--text); }
.bar-track {
  height: 5px; background: #1e293b; border-radius: 3px; overflow: hidden;
}
.bar-fill { height: 100%; border-radius: 3px; transition: width 0.2s; }
.bar-gold { background: linear-gradient(90deg, #b45309, var(--gold)); }
.bar-purple { background: linear-gradient(90deg, #7e22ce, var(--purple)); }
.bar-cyan { background: var(--cyan); }
.bar-orange { background: var(--orange); }

/* Attributes Trio */
.attr-trio { display: grid; grid-template-columns: repeat(3, 1fr); gap: 7px; margin-bottom: 8px; }
.attr-box {
  background: var(--bg-input); border: 1px solid var(--border); border-radius: 6px;
  padding: 6px 8px; text-align: center;
}
.attr-box.str { border-top: 2px solid var(--str); }
.attr-box.dex { border-top: 2px solid var(--dex); }
.attr-box.int { border-top: 2px solid var(--int); }
.attr-lbl { font-size: 11px; color: var(--text-muted); }
.attr-num { font-size: 17px; font-weight: 700; font-family: 'Consolas', monospace; margin-top: 1px; }
.attr-box.str .attr-num { color: #fca5a5; }
.attr-box.dex .attr-num { color: #86efac; }
.attr-box.int .attr-num { color: #93c5fd; }

/* Stat Rows */
.stat-list { display: flex; flex-direction: column; gap: 3px; max-height: 250px; overflow-y: auto; }
.stat-row {
  display: flex; justify-content: space-between; align-items: baseline; gap: 8px;
  padding: 4px 7px; border-radius: 4px; background: rgba(13, 17, 26, 0.65);
  font-size: 12px;
}
.stat-row:nth-child(even) { background: rgba(20, 26, 40, 0.55); }
.stat-label { color: #cbd5e1; }
.stat-val { font-family: 'Consolas', monospace; font-weight: 700; color: var(--gold-bright); white-space: nowrap; }
.delta-pos { color: var(--green); }
.delta-neg { color: var(--red); }

details summary {
  cursor: pointer; font-size: 11.5px; color: var(--text-muted); padding: 4px 0;
  user-select: none;
}
details summary:hover { color: var(--text); }
.raw-lines {
  margin-top: 5px; max-height: 170px; overflow-y: auto;
  display: flex; flex-direction: column; gap: 3px;
  font-size: 11.5px; color: #93c5fd; padding-left: 6px; border-left: 2px solid var(--border);
}

/* Unimplemented Mechanics */
.policy-box {
  font-size: 11.5px; color: #fde68a; background: rgba(245, 158, 11, 0.11);
  border: 1px solid rgba(245, 158, 11, 0.3); border-radius: 5px;
  padding: 6px 8px; margin-bottom: 8px; line-height: 1.45;
}
.unimpl-list { display: flex; flex-direction: column; gap: 6px; max-height: 220px; overflow-y: auto; }
.unimpl-item {
  background: rgba(15, 18, 28, 0.72); border: 1px solid rgba(245, 158, 11, 0.28);
  border-radius: 6px; padding: 6px 8px; font-size: 11.5px;
}
.unimpl-node {
  color: #fbbf24; font-weight: 700; cursor: pointer; text-decoration: underline;
  text-decoration-style: dotted;
}
.unimpl-node:hover { color: #fef08a; }
.unimpl-stat { color: #e2e8f0; margin-top: 2px; }
.unimpl-reason { color: var(--text-muted); font-size: 11px; margin-top: 2px; }

/* Compare & Plan */
.row-actions { display: flex; gap: 6px; flex-wrap: wrap; align-items: center; }
.chip-list { display: flex; flex-wrap: wrap; gap: 5px; margin-top: 6px; }
.chip {
  display: inline-flex; align-items: center; gap: 5px;
  padding: 3px 7px; border-radius: 12px; font-size: 11px;
  background: var(--bg-input); border: 1px solid var(--border-strong); color: var(--text);
  cursor: pointer;
}
.chip:hover { border-color: var(--gold); }
.chip-rm {
  background: none; border: none; color: var(--text-muted); cursor: pointer;
  font-size: 12px; line-height: 1; padding: 0 2px;
}
.chip-rm:hover { color: var(--red); }
.plan-search-wrap { position: relative; width: 100%; }
.plan-search-wrap input { width: 100%; }
.plan-dropdown {
  position: absolute; left: 0; right: 0; top: 33px; max-height: 220px; overflow-y: auto;
  background: #141926; border: 1px solid var(--border-strong); border-radius: 6px;
  box-shadow: 0 10px 24px rgba(0,0,0,0.65); z-index: 50; display: none;
}
.plan-dropdown.open { display: block; }
.plan-row {
  display: flex; align-items: center; justify-content: space-between; gap: 6px;
  padding: 5px 7px; border-radius: 5px; background: rgba(13,17,26,0.68);
  border: 1px solid rgba(37,48,71,0.7); font-size: 11.5px;
}
.diff-table { width: 100%; border-collapse: collapse; font-size: 11.5px; margin-top: 6px; }
.diff-table th {
  text-align: left; padding: 4px 5px; color: var(--text-muted);
  border-bottom: 1px solid var(--border); font-weight: 600;
}
.diff-table td { padding: 4px 5px; border-bottom: 1px solid rgba(37,48,71,0.5); }
.diff-table td.num { font-family: 'Consolas', monospace; text-align: right; }

/* Import / Export */
textarea.code-box {
  width: 100%; min-height: 76px; padding: 7px 9px; resize: vertical;
  font-family: 'Consolas', 'Cascadia Code', monospace; font-size: 11.5px;
  line-height: 1.4; user-select: text;
}
.meta-kv { display: grid; grid-template-columns: 88px 1fr; gap: 4px 8px; font-size: 11.5px; }
.meta-k { color: var(--text-dim); }
.meta-v { color: var(--text-muted); word-break: break-all; }

/* Loading Overlay */
.loading-mask {
  position: absolute; inset: 0; z-index: 70;
  background: rgba(11, 13, 18, 0.88); backdrop-filter: blur(4px);
  display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 12px;
}
.loading-mask.hidden { display: none; }
.spinner {
  width: 34px; height: 34px; border-radius: 50%;
  border: 3px solid rgba(230, 184, 92, 0.2); border-top-color: var(--gold);
  animation: spin 0.8s linear infinite;
}
@keyframes spin { to { transform: rotate(360deg); } }

/* Scrollbars */
::-webkit-scrollbar { width: 7px; height: 7px; }
::-webkit-scrollbar-track { background: #0d111a; }
::-webkit-scrollbar-thumb { background: #2b3852; border-radius: 4px; }
::-webkit-scrollbar-thumb:hover { background: #3e4f73; }
</style>
</head>
<body>
<div class="app-shell">
  <!-- Top Control Bar -->
  <header class="topbar">
    <div class="brand">
      <span class="brand-gem"></span>
      <span id="ui-brand">POE2 天赋树模拟器</span>
    </div>

    <div class="ctrl-group">
      <select id="sel-version" title="Tree Version"></select>
      <select id="sel-class" title="Class"></select>
      <select id="sel-ascendancy" title="Ascendancy"></select>
    </div>

    <div class="divider"></div>

    <div class="seg-group" id="layer-group">
      <button class="seg-btn active-main" data-layer="Main" id="btn-layer-main">主天赋</button>
      <button class="seg-btn" data-layer="WeaponSet1" id="btn-layer-set1">武器组 I</button>
      <button class="seg-btn" data-layer="WeaponSet2" id="btn-layer-set2">武器组 II</button>
    </div>

    <div class="divider"></div>

    <div class="search-wrap">
      <input type="text" id="inp-search" placeholder="搜索节点/属性/ID..." autocomplete="off">
      <span class="search-badge" id="search-badge">0</span>
      <button class="btn btn-sm" id="btn-search-next" disabled>下一个</button>
      <button class="btn btn-sm" id="btn-search-clear" title="Clear">×</button>
      <div class="search-dropdown" id="search-dropdown"></div>
    </div>

    <div class="divider"></div>

    <div class="ctrl-group">
      <button class="btn btn-gold" id="btn-preset-deadeye">锐眼闪电箭开荒</button>
      <button class="btn" id="btn-undo" disabled title="Ctrl+Z">撤销</button>
      <button class="btn" id="btn-redo" disabled title="Ctrl+Y">重做</button>
      <button class="btn btn-red" id="btn-reset">重置</button>
    </div>

    <div class="divider"></div>

    <div class="ctrl-group">
      <button class="btn btn-sm" id="btn-cam-fit">全览</button>
      <button class="btn btn-sm" id="btn-cam-class">职业起点</button>
      <button class="btn btn-sm" id="btn-cam-asc">升华</button>
    </div>

    <div style="margin-left:auto" class="ctrl-group">
      <button class="btn" id="btn-lang">EN / 中文</button>
    </div>
  </header>

  <!-- Main Workspace -->
  <div class="workspace">
    <!-- PixiJS Canvas Stage -->
    <main class="stage-wrap">
      <div id="canvas-wrap"></div>

      <div class="loading-mask" id="loading-mask">
        <div class="spinner"></div>
        <div id="loading-text" style="color:var(--gold-bright);font-weight:600">正在初始化 WebGL 天赋树引擎...</div>
      </div>

      <!-- Floating Banners -->
      <div class="banner-stack">
        <div class="banner banner-orphan" id="orphan-banner">
          <span id="orphan-text"></span>
          <button class="btn btn-sm btn-amber" id="btn-orphan-cascade"></button>
          <button class="btn btn-sm" id="btn-orphan-dismiss"></button>
        </div>
        <div class="banner banner-plan" id="plan-banner">
          <span id="plan-banner-text"></span>
          <button class="btn btn-sm btn-green" id="btn-plan-banner-apply"></button>
          <button class="btn btn-sm" id="btn-plan-banner-clear"></button>
        </div>
        <div class="toast" id="toast"></div>
      </div>

      <!-- Telemetry HUD -->
      <div class="hud-left" id="hud-telemetry">
        <span id="hud-renderer">WebGL</span>
        <span>|</span>
        <span>FPS <b id="hud-fps">--</b></span>
        <span>|</span>
        <span id="hud-vis-label">可见节点</span> <b id="hud-visible">0/0</b>
        <span>|</span>
        <span id="hud-zoom">100%</span>
        <button class="hud-zoom-btn" id="btn-zoom-out" title="Zoom Out">−</button>
        <button class="hud-zoom-btn" id="btn-zoom-in" title="Zoom In">+</button>
      </div>

      <!-- Legend -->
      <div class="hud-legend" id="hud-legend">
        <span class="legend-dot"><i class="dot" style="background:var(--gold)"></i><span id="leg-main">主天赋</span></span>
        <span class="legend-dot"><i class="dot" style="background:var(--purple)"></i><span id="leg-asc">升华</span></span>
        <span class="legend-dot"><i class="dot" style="background:var(--cyan)"></i><span id="leg-set1">武器 I</span></span>
        <span class="legend-dot"><i class="dot" style="background:var(--orange)"></i><span id="leg-set2">武器 II</span></span>
        <span class="legend-dot"><i class="dot" style="background:var(--green)"></i><span id="leg-path">路径预览</span></span>
        <span style="color:var(--text-dim)" id="leg-hint">左键分配 · 右键退点 · Shift+右键级联 · 滚轮缩放</span>
      </div>
    </main>

    <!-- Right Inspector Sidebar -->
    <aside class="sidebar">
      <nav class="tabs-nav">
        <button class="tab-btn active" data-tab="stats" id="tab-btn-stats">属性汇总</button>
        <button class="tab-btn" data-tab="plan" id="tab-btn-plan">对比 & 规划</button>
        <button class="tab-btn" data-tab="io" id="tab-btn-io">导入 / 导出</button>
      </nav>

      <!-- Tab 1: Stats & Unimplemented Mechanics -->
      <section class="tab-body active" id="tab-stats">
        <div class="card">
          <div class="card-title">
            <span id="lbl-points-title">点数预算与连通校验</span>
            <span class="badge badge-ok" id="lbl-conn-badge">连通有效</span>
          </div>
          <div class="budget-grid">
            <div class="budget-item">
              <div class="budget-top"><span id="lbl-pt-normal">普通天赋</span><span class="budget-val" id="val-pt-normal">0 / 123</span></div>
              <div class="bar-track"><div class="bar-fill bar-gold" id="bar-pt-normal" style="width:0%"></div></div>
            </div>
            <div class="budget-item">
              <div class="budget-top"><span id="lbl-pt-asc">升华天赋</span><span class="budget-val" id="val-pt-asc">0 / 8</span></div>
              <div class="bar-track"><div class="bar-fill bar-purple" id="bar-pt-asc" style="width:0%"></div></div>
            </div>
            <div class="budget-item">
              <div class="budget-top"><span id="lbl-pt-set1">武器组 I</span><span class="budget-val" id="val-pt-set1">0 / 24</span></div>
              <div class="bar-track"><div class="bar-fill bar-cyan" id="bar-pt-set1" style="width:0%"></div></div>
            </div>
            <div class="budget-item">
              <div class="budget-top"><span id="lbl-pt-set2">武器组 II</span><span class="budget-val" id="val-pt-set2">0 / 24</span></div>
              <div class="bar-track"><div class="bar-fill bar-orange" id="bar-pt-set2" style="width:0%"></div></div>
            </div>
          </div>
          <div id="validation-errors" style="display:none;font-size:11.5px;color:#fca5a5;background:var(--red-dim);border:1px solid rgba(248,113,113,0.4);border-radius:5px;padding:6px 8px;margin-top:4px"></div>
        </div>

        <div class="card">
          <div class="card-title">
            <span id="lbl-stats-title">词缀汇总</span>
            <div class="seg-group" id="stats-layer-group">
              <button class="seg-btn active-main" data-stat-layer="main" id="btn-sl-main">主天赋</button>
              <button class="seg-btn" data-stat-layer="weaponSet1" id="btn-sl-set1">武器 I</button>
              <button class="seg-btn" data-stat-layer="weaponSet2" id="btn-sl-set2">武器 II</button>
            </div>
          </div>
          <div class="attr-trio">
            <div class="attr-box str"><div class="attr-lbl" id="lbl-str">力量 STR</div><div class="attr-num" id="val-str">0</div></div>
            <div class="attr-box dex"><div class="attr-lbl" id="lbl-dex">敏捷 DEX</div><div class="attr-num" id="val-dex">0</div></div>
            <div class="attr-box int"><div class="attr-lbl" id="lbl-int">智慧 INT</div><div class="attr-num" id="val-int">0</div></div>
          </div>
          <div class="stat-list" id="aggregated-stats-list"></div>
          <details style="margin-top:6px" id="raw-stats-details">
            <summary id="lbl-raw-stats">展开原始词缀明细 (0)</summary>
            <div class="raw-lines" id="raw-stats-list"></div>
          </details>
        </div>

        <div class="card card-amber">
          <div class="card-title">
            <span id="lbl-unimpl-title">未实现机制（不伪造 DPS）</span>
            <span class="badge" style="background:rgba(245,158,11,0.2);color:#fbbf24;border-color:rgba(245,158,11,0.45)" id="val-unimpl-count">0</span>
          </div>
          <div class="policy-box" id="dps-policy-text"></div>
          <div class="unimpl-list" id="unimpl-list"></div>
        </div>
      </section>

      <!-- Tab 2: Compare & Plan -->
      <section class="tab-body" id="tab-plan">
        <div class="card">
          <div class="card-title">
            <span id="lbl-cmp-title">构筑方案对比</span>
            <span style="font-size:11px;color:var(--text-muted)" id="lbl-snap-status">未保存方案 A</span>
          </div>
          <div class="row-actions">
            <button class="btn btn-sm btn-gold" id="btn-save-snap-a">保存为方案 A</button>
            <button class="btn btn-sm btn-green" id="btn-compare-a" disabled>对比 A 与当前</button>
            <button class="btn btn-sm" id="btn-clear-snap-a" disabled>清除</button>
          </div>
          <div id="compare-result" style="margin-top:8px"></div>
        </div>

        <div class="card">
          <div class="card-title">
            <span id="lbl-plan-title">目标节点最短路径规划</span>
            <span style="font-size:11px;color:var(--text-muted)" id="lbl-plan-count">0 个目标</span>
          </div>
          <div class="plan-search-wrap">
            <input type="text" id="inp-plan-search" placeholder="输入核心大点/基石名称加入规划..." autocomplete="off">
            <div class="plan-dropdown" id="plan-dropdown"></div>
          </div>
          <div class="chip-list" id="plan-candidates-chips"></div>
          <div class="row-actions" style="margin-top:8px">
            <button class="btn btn-sm btn-gold" id="btn-run-plan" disabled>计算路径规划</button>
            <button class="btn btn-sm" id="btn-plan-toggle-preview" disabled>画布预览</button>
            <button class="btn btn-sm btn-green" id="btn-plan-apply" disabled>一键分配路径</button>
            <button class="btn btn-sm" id="btn-plan-clear-all" disabled>清空</button>
          </div>
          <div id="plan-result" style="margin-top:8px"></div>
        </div>
      </section>

      <!-- Tab 3: Import / Export -->
      <section class="tab-body" id="tab-io">
        <div class="card">
          <div class="card-title"><span id="lbl-build-name">构筑名称</span></div>
          <input type="text" id="inp-build-name" style="width:100%" placeholder="构筑名称 / Build Name">
        </div>

        <div class="card">
          <div class="card-title"><span id="lbl-export-title">导出分享码与 JSON</span></div>
          <div class="row-actions" style="margin-bottom:7px">
            <button class="btn btn-sm btn-gold" id="btn-do-export">生成分享码与 JSON</button>
            <button class="btn btn-sm" id="btn-copy-code" disabled>复制分享码</button>
            <button class="btn btn-sm" id="btn-copy-json" disabled>复制 JSON</button>
            <button class="btn btn-sm" id="btn-dl-json" disabled>下载 .json</button>
          </div>
          <div style="font-size:11px;color:var(--text-muted);margin-bottom:3px" id="lbl-share-code">分享码 (POE2TREE1:...)</div>
          <textarea class="code-box" id="txt-export-code" readonly style="min-height:58px;margin-bottom:7px"></textarea>
          <div style="font-size:11px;color:var(--text-muted);margin-bottom:3px" id="lbl-export-json">完整构筑 JSON</div>
          <textarea class="code-box" id="txt-export-json" readonly style="min-height:110px"></textarea>
        </div>

        <div class="card">
          <div class="card-title"><span id="lbl-import-title">导入构筑</span></div>
          <textarea class="code-box" id="txt-import" placeholder="粘贴 POE2TREE1:... 分享码或 JSON 文本..." style="min-height:90px;margin-bottom:7px"></textarea>
          <div class="row-actions">
            <button class="btn btn-sm btn-green" id="btn-do-import">导入并加载构筑</button>
            <button class="btn btn-sm" id="btn-clear-import">清空</button>
          </div>
          <div id="import-status" style="margin-top:6px;font-size:11.5px"></div>
        </div>

        <div class="card">
          <div class="card-title"><span id="lbl-meta-title">天赋树数据版本与声明</span></div>
          <div class="meta-kv" id="tree-meta-kv"></div>
        </div>
      </section>
    </aside>
  </div>
</div>

<!-- Floating Node Tooltip -->
<div class="tooltip" id="node-tooltip"></div>

<!-- Inline Choice Popover -->
<div class="popover" id="choice-popover">
  <div class="pop-head">
    <span id="pop-title"></span>
    <button class="pop-close" id="pop-close">×</button>
  </div>
  <div class="pop-options" id="pop-options"></div>
</div>

<script src="/assets/pixi.min.js"></script>
<script>
(() => {
  'use strict';

  // ==================== Bilingual Dictionary ====================
  const I18N = {
    zh: {
      brand: 'POE2 天赋树模拟器',
      loadingEngine: '正在初始化 WebGL 天赋树引擎...',
      loadingData: '正在加载离线天赋树数据...',
      layerMain: '主天赋',
      layerSet1: '武器组 I',
      layerSet2: '武器组 II',
      searchPlaceholder: '搜索节点名称 / 属性 / ID...',
      next: '下一个',
      presetDeadeye: '锐眼闪电箭开荒',
      undo: '撤销',
      redo: '重做',
      reset: '重置',
      camFit: '全览',
      camClass: '职业起点',
      camAsc: '升华',
      langBtn: 'EN / 中文',
      noAscendancy: '未选择升华',
      visNodes: '可见节点',
      legMain: '主天赋',
      legAsc: '升华',
      legSet1: '武器 I',
      legSet2: '武器 II',
      legPath: '路径预览',
      legHint: '左键分配 · 右键退点 · Shift+右键级联 · 滚轮缩放',
      tabStats: '属性汇总',
      tabPlan: '对比 & 规划',
      tabIo: '导入 / 导出',
      pointsTitle: '点数预算与连通校验',
      connected: '连通有效',
      disconnected: '存在校验异常',
      ptNormal: '普通天赋',
      ptAsc: '升华天赋',
      ptSet1: '武器组 I',
      ptSet2: '武器组 II',
      statsTitle: '词缀汇总',
      strLbl: '力量 STR',
      dexLbl: '敏捷 DEX',
      intLbl: '智慧 INT',
      rawStats: '展开原始词缀明细',
      noStats: '当前图层暂无已聚合数值词缀。',
      unimplTitle: '未实现机制（不伪造 DPS）',
      unimplEmpty: '当前已分配节点不包含未实现的条件/触发/特殊机制。',
      cmpTitle: '构筑方案对比',
      noSnapA: '未保存方案 A',
      snapSaved: '已保存方案 A',
      saveSnapA: '保存为方案 A',
      compareA: '对比 A 与当前',
      clear: '清除',
      planTitle: '目标节点最短路径规划',
      planTargets: '个目标',
      planPlaceholder: '输入核心大点 / 基石 / 升华名称加入规划...',
      runPlan: '计算路径规划',
      previewCanvas: '画布预览',
      hidePreview: '隐藏预览',
      applyPlan: '一键分配路径',
      clearAll: '清空',
      buildName: '构筑名称',
      exportTitle: '导出分享码与 JSON',
      doExport: '生成分享码与 JSON',
      copyCode: '复制分享码',
      copyJson: '复制 JSON',
      dlJson: '下载 .json',
      shareCodeLbl: '分享码 (POE2TREE1:...)',
      exportJsonLbl: '完整构筑 JSON',
      importTitle: '导入构筑',
      importPlaceholder: '粘贴 POE2TREE1:... 分享码或 JSON 文本...',
      doImport: '导入并加载构筑',
      metaTitle: '天赋树数据版本与声明',
      addToPlan: '+规划',
      addedPlan: '已加入',
      orphanPrefix: '撤回「{name}」将导致 {n} 个依赖节点断开连接',
      orphanCascadeBtn: '级联退点 {n} 个关联节点',
      cancel: '取消',
      planBannerText: '正在预览规划路径：共 {pts} 点（{nodes} 个节点）',
      planBannerApply: '一键分配',
      planBannerClear: '关闭预览',
      attrPopTitle: '选择 +5 属性节点',
      variantPopTitle: '切换分支效果',
      attrStr: '+5 力量 (Strength)',
      attrDex: '+5 敏捷 (Dexterity)',
      attrInt: '+5 智慧 (Intelligence)',
      variantPrefix: '分支',
      activeTag: '当前生效',
      allocatedMain: '已分配 · 主天赋',
      allocatedSet1: '已分配 · 武器组 I',
      allocatedSet2: '已分配 · 武器组 II',
      unallocated: '未分配',
      costPreview: '最短路径需消耗 +{n} 点（共 {nodes} 个节点）',
      costFree: '路径免费（0 点）',
      alreadyAlloc: '该节点已在当前图层分配',
      clickHintUnalloc: '左键按最短路径分配',
      clickHintAlloc: '右键退点 · Shift+右键级联退点',
      clickHintAttr: '左键切换 +5 力量/敏捷/智慧 · 右键退点',
      clickHintVariant: '左键切换分支变体 · 右键退点',
      toastPresetOk: '已加载「锐眼闪电箭开荒」构筑预设',
      toastAllocated: '已分配 {n} 个节点',
      toastRefunded: '已撤回 {n} 个节点',
      toastReset: '已重置当前职业天赋树',
      toastSnapA: '已将当前构筑保存为方案 A',
      toastCopied: '已复制到剪贴板',
      toastImported: '构筑导入成功',
      toastExported: '已生成分享码与 JSON',
      toastAttrChanged: '已切换属性为 {attr}',
      toastVariantChanged: '已切换至分支 #{idx}',
      toastPlanApplied: '已按规划分配 {n} 个节点',
      toastPlanEmpty: '所有规划目标均已分配或不可达',
      diffAdded: '新增',
      diffRemoved: '移除',
      diffMetric: '词缀',
      diffNoDelta: '两个方案在当前图层无数值词缀差异。',
      planCombined: '贪心合并总消耗：+{pts} 点（共 {nodes} 个待分配节点）',
      planAlready: '已分配',
      planUnreachable: '不可达',
      planCostPts: '+{n} 点',
      metaVer: '数据版本',
      metaSrc: '数据来源',
      metaCommit: '提交哈希',
      metaDate: '发布时间',
      metaLic: '开源声明',
      kindMap: {
        Root: '根节点', Small: '小天赋', AttributeChoice: '属性节点', Notable: '核心大点',
        Keystone: '核心基石', JewelSocket: '珠宝插槽', ClassStart: '职业起点',
        AscendancyStart: '升华起点', AscendancySmall: '升华小点', AscendancyNotable: '升华大点',
        MultipleChoice: '多选节点', MultipleChoiceOption: '多选分支', Mastery: '专精'
      }
    },
    en: {
      brand: 'POE2 Passive Tree',
      loadingEngine: 'Initializing WebGL Passive Tree Engine...',
      loadingData: 'Loading offline passive tree data...',
      layerMain: 'Main',
      layerSet1: 'Set I',
      layerSet2: 'Set II',
      searchPlaceholder: 'Search node name / stat / ID...',
      next: 'Next',
      presetDeadeye: 'Deadeye Preset',
      undo: 'Undo',
      redo: 'Redo',
      reset: 'Reset',
      camFit: 'Fit All',
      camClass: 'Class',
      camAsc: 'Ascendancy',
      langBtn: '中文 / EN',
      noAscendancy: 'No Ascendancy',
      visNodes: 'Visible',
      legMain: 'Main',
      legAsc: 'Ascendancy',
      legSet1: 'Set I',
      legSet2: 'Set II',
      legPath: 'Path Preview',
      legHint: 'L-Click Allocate · R-Click Refund · Shift+R-Click Cascade · Scroll Zoom',
      tabStats: 'Stats',
      tabPlan: 'Compare & Plan',
      tabIo: 'Import / Export',
      pointsTitle: 'Point Budget & Connectivity',
      connected: 'Connected',
      disconnected: 'Validation Issues',
      ptNormal: 'Normal',
      ptAsc: 'Ascendancy',
      ptSet1: 'Weapon Set I',
      ptSet2: 'Weapon Set II',
      statsTitle: 'Aggregated Stats',
      strLbl: 'STR',
      dexLbl: 'DEX',
      intLbl: 'INT',
      rawStats: 'Show Raw Stat Lines',
      noStats: 'No aggregated numeric stats on this layer yet.',
      unimplTitle: 'Unimplemented Mechanics (No Fabricated DPS)',
      unimplEmpty: 'No unimplemented conditional or special mechanics among currently allocated nodes.',
      cmpTitle: 'Build Comparison',
      noSnapA: 'No Snapshot A',
      snapSaved: 'Snapshot A Ready',
      saveSnapA: 'Save Snapshot A',
      compareA: 'Compare A vs Current',
      clear: 'Clear',
      planTitle: 'Target Candidate Path Planner',
      planTargets: 'targets',
      planPlaceholder: 'Search Notable / Keystone / Ascendancy to add...',
      runPlan: 'Compute Plan',
      previewCanvas: 'Preview Path',
      hidePreview: 'Hide Preview',
      applyPlan: 'Allocate Planned',
      clearAll: 'Clear',
      buildName: 'Build Name',
      exportTitle: 'Export Share Code & JSON',
      doExport: 'Generate Share Code & JSON',
      copyCode: 'Copy Code',
      copyJson: 'Copy JSON',
      dlJson: 'Download .json',
      shareCodeLbl: 'Share Code (POE2TREE1:...)',
      exportJsonLbl: 'Full Build JSON',
      importTitle: 'Import Build',
      importPlaceholder: 'Paste POE2TREE1:... share code or build JSON...',
      doImport: 'Import & Load Build',
      metaTitle: 'Tree Version & License',
      addToPlan: '+Plan',
      addedPlan: 'Added',
      orphanPrefix: 'Refunding "{name}" would disconnect {n} dependent node(s)',
      orphanCascadeBtn: 'Cascade Refund {n} Nodes',
      cancel: 'Cancel',
      planBannerText: 'Previewing Planned Path: +{pts} pts ({nodes} nodes)',
      planBannerApply: 'Allocate Path',
      planBannerClear: 'Close Preview',
      attrPopTitle: 'Choose +5 Attribute',
      variantPopTitle: 'Select Variant Effect',
      attrStr: '+5 Strength',
      attrDex: '+5 Dexterity',
      attrInt: '+5 Intelligence',
      variantPrefix: 'Variant',
      activeTag: 'Active',
      allocatedMain: 'Allocated · Main',
      allocatedSet1: 'Allocated · Weapon Set I',
      allocatedSet2: 'Allocated · Weapon Set II',
      unallocated: 'Unallocated',
      costPreview: 'Shortest path cost: +{n} pt(s) ({nodes} node(s))',
      costFree: 'Free path (0 pts)',
      alreadyAlloc: 'Already allocated on current layer',
      clickHintUnalloc: 'Left-Click to allocate along shortest path',
      clickHintAlloc: 'Right-Click to refund · Shift+Right-Click to cascade',
      clickHintAttr: 'Left-Click to switch +5 STR/DEX/INT · Right-Click to refund',
      clickHintVariant: 'Left-Click to switch variant · Right-Click to refund',
      toastPresetOk: 'Loaded Deadeye Lightning Arrow Leveling preset',
      toastAllocated: 'Allocated {n} node(s)',
      toastRefunded: 'Refunded {n} node(s)',
      toastReset: 'Reset passive tree for current class',
      toastSnapA: 'Saved current build as Snapshot A',
      toastCopied: 'Copied to clipboard',
      toastImported: 'Build imported successfully',
      toastExported: 'Generated share code & JSON',
      toastAttrChanged: 'Changed attribute to {attr}',
      toastVariantChanged: 'Switched to Variant #{idx}',
      toastPlanApplied: 'Allocated {n} planned node(s)',
      toastPlanEmpty: 'All candidate targets are already allocated or unreachable',
      diffAdded: 'Added',
      diffRemoved: 'Removed',
      diffMetric: 'Stat',
      diffNoDelta: 'No numeric stat deltas on this layer.',
      planCombined: 'Combined greedy total: +{pts} pt(s) ({nodes} nodes to allocate)',
      planAlready: 'Allocated',
      planUnreachable: 'Unreachable',
      planCostPts: '+{n} pt(s)',
      metaVer: 'Version',
      metaSrc: 'Source',
      metaCommit: 'Commit',
      metaDate: 'Released',
      metaLic: 'License',
      kindMap: {
        Root: 'Root', Small: 'Small', AttributeChoice: 'Attribute', Notable: 'Notable',
        Keystone: 'Keystone', JewelSocket: 'Jewel Socket', ClassStart: 'Class Start',
        AscendancyStart: 'Ascendancy Start', AscendancySmall: 'Ascendancy Small',
        AscendancyNotable: 'Ascendancy Notable', MultipleChoice: 'Multiple Choice',
        MultipleChoiceOption: 'Variant Option', Mastery: 'Mastery'
      }
    }
  };

  // ==================== Application State ====================
  const CELL = 1600;
  const MIN_ZOOM = 0.035;
  const MAX_ZOOM = 1.8;

  const state = {
    ready: false,
    lang: 'zh',
    versions: [],
    currentVersion: '1.0.0',
    tree: null,
    nodesList: [],
    nodesById: new Map(),
    edgesByPair: new Map(),
    spatialGrid: new Map(),
    classesByIndex: new Map(),
    ascById: new Map(),

    build: null,
    report: null,
    activeLayer: 'Main', // 'Main' | 'WeaponSet1' | 'WeaponSet2'
    statsLayer: 'main',  // 'main' | 'weaponSet1' | 'weaponSet2'
    compareLayer: 'main',

    undoStack: [],
    redoStack: [],
    isMutating: false,

    hoveredNodeId: null,
    hoverPreview: null,
    orphanTargetId: null,
    orphanNodeIds: [],

    searchQuery: '',
    searchMatchIds: [],
    searchCursor: -1,

    snapshotA: null,
    comparison: null,

    planCandidateIds: [],
    planReport: null,
    planPreviewActive: false,

    popoverNodeId: null,
    lastExport: null,

    camera: {
      x: 0,
      y: 0,
      scale: 0.08,
      anim: null
    },
    telemetry: {
      rendererType: 'webgl',
      fps: 0,
      totalNodes: 0,
      visibleNodes: 0,
      visibleCells: 0,
      totalEdges: 0,
      textureCount: 0
    }
  };

  // ==================== PixiJS Engine References ====================
  let app = null;
  let worldContainer = null;
  let backdropLayer = null;
  let baseEdgesLayer = null;
  let activeEdgesLayer = null;
  let overlayEdgesLayer = null;
  let nodesLayer = null;
  let highlightLayer = null;

  const textures = new Map();
  const nodeSprites = new Map();
  const prevVisibleCells = new Set();
  let fpsFrameCount = 0;
  let fpsLastSample = performance.now();

  // ==================== Utility Helpers ====================
  const $ = (id) => document.getElementById(id);

  function t(key, vars) {
    let s = (I18N[state.lang] && I18N[state.lang][key]) || I18N.zh[key] || key;
    if (vars) {
      for (const [k, v] of Object.entries(vars)) {
        s = s.replaceAll('{' + k + '}', String(v));
      }
    }
    return s;
  }

  function escHtml(str) {
    if (str == null) return '';
    return String(str)
      .replaceAll('&', '&amp;')
      .replaceAll('<', '&lt;')
      .replaceAll('>', '&gt;')
      .replaceAll('"', '&quot;')
      .replaceAll("'", '&#39;');
  }

  function cloneBuild(b) {
    return b ? JSON.parse(JSON.stringify(b)) : null;
  }

  function pairKey(a, b) {
    return a < b ? a + '|' + b : b + '|' + a;
  }

  function nodeDisplayName(n) {
    if (!n) return '';
    return state.lang === 'zh' ? (n.nameZh || n.name || n.id) : (n.name || n.nameZh || n.id);
  }

  function nodeSecondaryName(n) {
    if (!n) return '';
    if (state.lang === 'zh') return n.name && n.name !== n.nameZh ? n.name : '';
    return n.nameZh && n.nameZh !== n.name ? n.nameZh : '';
  }

  function nodeStats(n) {
    if (!n) return [];
    const en = n.statsClean || n.stats || [];
    const zh = n.statsZh || en;
    return state.lang === 'zh' ? zh : en;
  }

  function kindLabel(kind) {
    const map = I18N[state.lang].kindMap || I18N.zh.kindMap;
    return map[kind] || kind || '';
  }

  function isPointFree(n) {
    return !!(n.isFree || n.isClassStart || n.isAscendancyStart || n.kind === 'ClassStart' || n.kind === 'AscendancyStart');
  }

  function isAscNode(n) {
    return !!(n && n.ascendancyId);
  }

  function isOtherClassStart(n, classIndex) {
    if (!n || !n.classStartIndices || n.classStartIndices.length === 0) return false;
    return !n.classStartIndices.includes(classIndex);
  }

  function getDefaultPrimaryAttribute(classIndex) {
    const cls = state.classesByIndex.get(classIndex);
    if (!cls) return 'Dexterity';
    const str = cls.baseStr ?? cls.baseStrength ?? 0;
    const dex = cls.baseDex ?? cls.baseDexterity ?? 0;
    const intel = cls.baseInt ?? cls.baseIntelligence ?? 0;
    if (str >= dex && str >= intel) return 'Strength';
    if (dex >= str && dex >= intel) return 'Dexterity';
    return 'Intelligence';
  }

  function getNodeLayerState(id) {
    if (!state.build) return 'unallocated';
    if (state.build.allocatedNodeIds && state.build.allocatedNodeIds.includes(id)) return 'main';
    if (state.build.weaponSet1NodeIds && state.build.weaponSet1NodeIds.includes(id)) return 'set1';
    if (state.build.weaponSet2NodeIds && state.build.weaponSet2NodeIds.includes(id)) return 'set2';
    return 'unallocated';
  }

  function nodeVisualRadius(n) {
    switch (n.kind) {
      case 'ClassStart': return 68;
      case 'Keystone': return 56;
      case 'AscendancyStart': return 52;
      case 'AscendancyNotable': return 44;
      case 'JewelSocket': return 44;
      case 'Notable': return 42;
      case 'MultipleChoice':
      case 'MultipleChoiceOption': return 44;
      case 'AscendancySmall': return 29;
      case 'AttributeChoice': return 27;
      default: return 25;
    }
  }

  let toastTimer = null;
  function showToast(msg, type = '') {
    const el = $('toast');
    el.textContent = msg;
    el.className = 'toast visible' + (type ? ' ' + type : '');
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => {
      el.classList.remove('visible');
    }, 3200);
  }

  async function apiGet(url) {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) throw new Error('HTTP ' + res.status + ' ' + url);
    return await res.json();
  }

  async function apiPost(url, body) {
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body)
    });
    const text = await res.text();
    let json = null;
    try { json = text ? JSON.parse(text) : null; } catch (_) {}
    if (!res.ok && !json) throw new Error('HTTP ' + res.status + ': ' + text);
    return json;
  }

  // ==================== PixiJS v8 Procedural GPU Texture Cache ====================
  function makePolygonPoints(sides, radius, rotOffset = -Math.PI / 2) {
    const pts = [];
    for (let i = 0; i < sides; i++) {
      const a = rotOffset + (Math.PI * 2 * i) / sides;
      pts.push(Math.cos(a) * radius, Math.sin(a) * radius);
    }
    return pts;
  }

  function makeStarPoints(points, outerR, innerR, rotOffset = -Math.PI / 2) {
    const pts = [];
    for (let i = 0; i < points * 2; i++) {
      const r = i % 2 === 0 ? outerR : innerR;
      const a = rotOffset + (Math.PI * i) / points;
      pts.push(Math.cos(a) * r, Math.sin(a) * r);
    }
    return pts;
  }

  function bakeTexture(key, halfSize, drawFn) {
    const g = new PIXI.Graphics();
    drawFn(g);
    const tex = app.renderer.generateTexture({
      target: g,
      frame: new PIXI.Rectangle(-halfSize, -halfSize, halfSize * 2, halfSize * 2),
      resolution: 2,
      antialias: true
    });
    g.destroy();
    textures.set(key, tex);
    return tex;
  }

  function getStatePalette(st, isAsc) {
    if (st === 'main') {
      return isAsc
        ? { fill: 0x2a1844, rim: 0xc084fc, rim2: 0xf0abfc, core: 0xe9d5ff, glow: 0xc084fc, glowA: 0.30 }
        : { fill: 0x2b2010, rim: 0xe6b85c, rim2: 0xfef08a, core: 0xf8d486, glow: 0xe6b85c, glowA: 0.28 };
    }
    if (st === 'set1') {
      return { fill: 0x0e2538, rim: 0x38bdf8, rim2: 0xbae6fd, core: 0x7dd3fc, glow: 0x38bdf8, glowA: 0.28 };
    }
    if (st === 'set2') {
      return { fill: 0x341c0d, rim: 0xfb923c, rim2: 0xfed7aa, core: 0xfdba74, glow: 0xfb923c, glowA: 0.28 };
    }
    return isAsc
      ? { fill: 0x151424, rim: 0x5c4a7a, rim2: 0x7c689f, core: 0x3e3254, glow: 0x000000, glowA: 0 }
      : { fill: 0x121722, rim: 0x475569, rim2: 0x64748b, core: 0x273244, glow: 0x000000, glowA: 0 };
  }

  function buildTextureAtlas() {
    for (const tex of textures.values()) {
      try { tex.destroy(true); } catch (_) {}
    }
    textures.clear();

    const kinds = [
      'Small', 'AttributeChoice', 'Notable', 'Keystone', 'JewelSocket',
      'ClassStart', 'AscendancyStart', 'AscendancySmall', 'AscendancyNotable', 'MultipleChoice'
    ];
    const states = ['unallocated', 'main', 'set1', 'set2'];

    for (const kind of kinds) {
      const isAsc = kind.startsWith('Ascendancy');
      for (const st of states) {
        const pal = getStatePalette(st, isAsc);
        const key = kind + '|' + st;

        if (kind === 'Small' || kind === 'AscendancySmall') {
          const r = kind === 'AscendancySmall' ? 28 : 24;
          bakeTexture(key, r + 14, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 9).fill({ color: pal.glow, alpha: pal.glowA });
            g.circle(0, 0, r).fill(pal.fill).stroke({ width: st === 'unallocated' ? 3.5 : 4.5, color: pal.rim });
            g.circle(0, 0, r - 6).stroke({ width: 1.5, color: pal.rim2, alpha: 0.55 });
            g.poly(makePolygonPoints(4, r * 0.38, 0)).fill({ color: pal.core, alpha: st === 'unallocated' ? 0.65 : 0.95 });
          });
        } else if (kind === 'AttributeChoice') {
          const r = 26;
          // Base neutral unallocated + per-attribute allocated variants
          bakeTexture(key, r + 14, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 9).fill({ color: pal.glow, alpha: pal.glowA });
            g.circle(0, 0, r).fill(pal.fill).stroke({ width: st === 'unallocated' ? 3.5 : 4.5, color: pal.rim });
            // Tri-attribute pip emblem
            g.circle(0, -7, 4.2).fill({ color: 0xef4444, alpha: 0.8 });
            g.circle(-6.5, 5, 4.2).fill({ color: 0x22c55e, alpha: 0.8 });
            g.circle(6.5, 5, 4.2).fill({ color: 0x3b82f6, alpha: 0.8 });
          });

          if (st !== 'unallocated') {
            const attrDefs = [
              ['Strength', 0xef4444, 0xfca5a5],
              ['Dexterity', 0x22c55e, 0x86efac],
              ['Intelligence', 0x3b82f6, 0x93c5fd]
            ];
            for (const [attrName, cMain, cBright] of attrDefs) {
              bakeTexture(key + '|' + attrName, r + 14, (g) => {
                g.circle(0, 0, r + 9).fill({ color: pal.glow, alpha: pal.glowA });
                g.circle(0, 0, r).fill(pal.fill).stroke({ width: 4.5, color: pal.rim });
                g.circle(0, 0, r - 8).fill({ color: cMain, alpha: 0.9 });
                g.circle(0, 0, r - 14).fill({ color: cBright, alpha: 0.85 });
              });
            }
          }
        } else if (kind === 'Notable' || kind === 'AscendancyNotable') {
          const r = kind === 'AscendancyNotable' ? 44 : 41;
          bakeTexture(key, r + 18, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 13).fill({ color: pal.glow, alpha: pal.glowA });
            g.poly(makePolygonPoints(8, r, Math.PI / 8)).fill(pal.fill).stroke({ width: st === 'unallocated' ? 4.5 : 5.5, color: pal.rim });
            g.poly(makePolygonPoints(8, r - 8, Math.PI / 8)).stroke({ width: 2, color: pal.rim2, alpha: 0.65 });
            g.poly(makeStarPoints(4, r * 0.48, r * 0.21, -Math.PI / 2)).fill({ color: pal.core, alpha: st === 'unallocated' ? 0.6 : 0.96 });
          });
        } else if (kind === 'Keystone') {
          const r = 56;
          bakeTexture(key, r + 22, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 16).fill({ color: pal.glow, alpha: pal.glowA + 0.06 });
            g.poly(makePolygonPoints(4, r + 3, 0)).fill(pal.fill).stroke({ width: 6, color: pal.rim });
            g.poly(makePolygonPoints(8, r - 11, Math.PI / 8)).stroke({ width: 2.5, color: pal.rim2, alpha: 0.78 });
            g.poly(makeStarPoints(8, r * 0.45, r * 0.22, 0)).fill({ color: pal.core, alpha: st === 'unallocated' ? 0.55 : 0.98 });
          });
        } else if (kind === 'JewelSocket') {
          const r = 43;
          bakeTexture(key, r + 18, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 12).fill({ color: pal.glow, alpha: pal.glowA });
            g.poly(makePolygonPoints(6, r, Math.PI / 6)).fill(0x0c1322).stroke({ width: 5, color: st === 'unallocated' ? 0x38bdf8 : pal.rim });
            g.poly(makePolygonPoints(4, r * 0.56, 0)).fill({ color: st === 'unallocated' ? 0x164e63 : 0x0ea5e9, alpha: 0.88 }).stroke({ width: 2, color: 0xbae6fd });
          });
        } else if (kind === 'ClassStart') {
          const r = 66;
          bakeTexture(key, r + 24, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 18).fill({ color: pal.glow, alpha: 0.34 });
            g.circle(0, 0, r).fill(pal.fill).stroke({ width: 6.5, color: pal.rim });
            g.circle(0, 0, r - 12).stroke({ width: 2.5, color: pal.rim2, alpha: 0.75 });
            g.poly(makeStarPoints(8, r * 0.62, r * 0.28, -Math.PI / 2)).fill({ color: pal.core, alpha: st === 'unallocated' ? 0.45 : 0.95 });
            g.circle(0, 0, r * 0.2).fill(st === 'unallocated' ? 0x334155 : 0xffffff);
          });
        } else if (kind === 'AscendancyStart') {
          const r = 52;
          bakeTexture(key, r + 20, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 14).fill({ color: 0xc084fc, alpha: 0.32 });
            g.circle(0, 0, r).fill(pal.fill).stroke({ width: 5.5, color: pal.rim });
            g.poly(makeStarPoints(6, r * 0.66, r * 0.30, -Math.PI / 2)).fill({ color: pal.core, alpha: st === 'unallocated' ? 0.5 : 0.96 });
          });
        } else if (kind === 'MultipleChoice') {
          const r = 44;
          bakeTexture(key, r + 18, (g) => {
            if (pal.glowA > 0) g.circle(0, 0, r + 13).fill({ color: pal.glow, alpha: pal.glowA });
            g.poly(makePolygonPoints(6, r, 0)).fill(pal.fill).stroke({ width: 5, color: pal.rim });
            g.circle(-11, 0, 10).fill({ color: 0x38bdf8, alpha: 0.82 }).stroke({ width: 2, color: 0xe0f2fe });
            g.circle(11, 0, 10).fill({ color: 0xfb923c, alpha: 0.82 }).stroke({ width: 2, color: 0xffedd5 });
          });
        }
      }
    }

    // Highlight ring textures
    const ringSpecs = [
      ['ring|hover', 0xfef08a, 4.5, 0.95, false],
      ['ring|search', 0x38bdf8, 5.5, 0.95, true],
      ['ring|previewOk', 0x34d399, 5.5, 0.95, true],
      ['ring|previewBad', 0xf87171, 5.5, 0.95, true],
      ['ring|orphan', 0xf59e0b, 6.0, 0.98, true],
      ['ring|plan', 0x818cf8, 5.5, 0.95, true]
    ];
    for (const [rKey, color, width, alpha, hasFill] of ringSpecs) {
      bakeTexture(rKey, 76, (g) => {
        if (hasFill) g.circle(0, 0, 66).fill({ color, alpha: 0.16 });
        g.circle(0, 0, 58).stroke({ width, color, alpha });
        g.circle(0, 0, 68).stroke({ width: 2, color, alpha: alpha * 0.45 });
      });
    }

    state.telemetry.textureCount = textures.size;
  }

  function resolveNodeTexture(n) {
    let kind = n.kind || 'Small';
    if (n.isMultipleChoiceVariant || kind === 'MultipleChoiceOption') kind = 'MultipleChoice';
    else if (n.isGenericAttribute) kind = 'AttributeChoice';
    else if (n.isKeystone) kind = 'Keystone';
    else if (n.isJewelSocket) kind = 'JewelSocket';
    else if (n.isClassStart) kind = 'ClassStart';
    else if (n.isAscendancyStart) kind = 'AscendancyStart';
    else if (isAscNode(n)) kind = n.isNotable ? 'AscendancyNotable' : 'AscendancySmall';
    else if (n.isNotable) kind = 'Notable';
    else if (!textures.has(kind + '|unallocated')) kind = 'Small';

    const st = getNodeLayerState(n.id);
    if (kind === 'AttributeChoice' && st !== 'unallocated' && state.build && state.build.attributeChoices) {
      const attr = state.build.attributeChoices[n.id];
      const attrKey = kind + '|' + st + '|' + attr;
      if (textures.has(attrKey)) return textures.get(attrKey);
    }
    return textures.get(kind + '|' + st) || textures.get('Small|' + st);
  }

  // ==================== PixiJS Geometry & Rendering ====================
  function drawEdgePath(g, conn) {
    const a = state.nodesById.get(conn.fromId);
    const b = state.nodesById.get(conn.toId);
    if (!a || !b) return;
    if (conn.isCurved && conn.arcRadius > 0 && Number.isFinite(conn.startAngle) && Number.isFinite(conn.endAngle)) {
      const sx = conn.arcCenterX + conn.arcRadius * Math.cos(conn.startAngle);
      const sy = conn.arcCenterY + conn.arcRadius * Math.sin(conn.startAngle);
      g.moveTo(sx, sy);
      g.arc(conn.arcCenterX, conn.arcCenterY, conn.arcRadius, conn.startAngle, conn.endAngle, !!conn.anticlockwise);
    } else {
      g.moveTo(a.x, a.y);
      g.lineTo(b.x, b.y);
    }
  }

  function renderBackdrop() {
    backdropLayer.clear();
    if (!state.tree) return;

    // Subtle concentric atlas sector rings around (0,0)
    const radii = [1250, 2600, 4200, 6000, 8000, 10200, 12400];
    for (let i = 0; i < radii.length; i++) {
      backdropLayer.circle(0, 0, radii[i]).stroke({
        width: i === 0 ? 18 : 12,
        color: i === 0 ? 0x4c3575 : 0x1e293b,
        alpha: i === 0 ? 0.35 : 0.32
      });
    }

    // 6 subtle radial sector spokes
    for (let i = 0; i < 6; i++) {
      const ang = (Math.PI * 2 * i) / 6 - Math.PI / 2;
      backdropLayer
        .moveTo(Math.cos(ang) * 1250, Math.sin(ang) * 1250)
        .lineTo(Math.cos(ang) * 12400, Math.sin(ang) * 12400)
        .stroke({ width: 10, color: 0x1e293b, alpha: 0.26 });
    }

    // Central ascendancy sanctuary aura
    backdropLayer.circle(0, 0, 1180).fill({ color: 0x2e1065, alpha: 0.14 });

    // Subtle halos behind class start nodes
    for (const cls of (state.tree.classes || [])) {
      if (!cls.startNodeId) continue;
      const n = state.nodesById.get(cls.startNodeId);
      if (!n) continue;
      const isSelected = state.build && state.build.classIndex === cls.index;
      backdropLayer.circle(n.x, n.y, isSelected ? 220 : 140).fill({
        color: isSelected ? 0xe6b85c : 0x334155,
        alpha: isSelected ? 0.14 : 0.08
      });
    }
  }

  function renderBaseEdges() {
    baseEdgesLayer.clear();
    if (!state.tree) return;

    const normalConns = [];
    const ascConns = [];
    const bridgeConns = [];

    for (const c of state.tree.connections) {
      if (!state.nodesById.has(c.fromId) || !state.nodesById.has(c.toId)) continue;
      const isBridge = c.isBridge ?? c.isClassToAscendancyBridge ?? false;
      const isAsc = c.isAscendancy ?? c.isAscendancyConnection ?? false;
      if (isBridge) {
        bridgeConns.push(c);
      } else if (isAsc) {
        ascConns.push(c);
      } else {
        normalConns.push(c);
      }
    }

    if (bridgeConns.length > 0) {
      for (const c of bridgeConns) drawEdgePath(baseEdgesLayer, c);
      baseEdgesLayer.stroke({ width: 7, color: 0x475569, alpha: 0.14 });
    }
    if (normalConns.length > 0) {
      for (const c of normalConns) drawEdgePath(baseEdgesLayer, c);
      baseEdgesLayer.stroke({ width: 10, color: 0x38465e, alpha: 0.62 });
    }
    if (ascConns.length > 0) {
      for (const c of ascConns) drawEdgePath(baseEdgesLayer, c);
      baseEdgesLayer.stroke({ width: 10, color: 0x5c477a, alpha: 0.72 });
    }
  }

  function renderActiveEdges() {
    activeEdgesLayer.clear();
    if (!state.tree || !state.build) return;

    const mainSet = new Set(state.build.allocatedNodeIds || []);
    const set1Set = new Set(state.build.weaponSet1NodeIds || []);
    const set2Set = new Set(state.build.weaponSet2NodeIds || []);

    const mainNorm = [];
    const mainAsc = [];
    const set1Edges = [];
    const set2Edges = [];

    for (const c of state.tree.connections) {
      const isBridge = c.isBridge ?? c.isClassToAscendancyBridge ?? false;
      if (isBridge) continue;
      const a = c.fromId, b = c.toId;
      const aM = mainSet.has(a), bM = mainSet.has(b);
      const a1 = set1Set.has(a), b1 = set1Set.has(b);
      const a2 = set2Set.has(a), b2 = set2Set.has(b);

      if (aM && bM) {
        const isAsc = c.isAscendancy ?? c.isAscendancyConnection ?? false;
        if (isAsc) mainAsc.push(c);
        else mainNorm.push(c);
      } else if ((aM || a1) && (bM || b1) && (a1 || b1)) {
        set1Edges.push(c);
      } else if ((aM || a2) && (bM || b2) && (a2 || b2)) {
        set2Edges.push(c);
      }
    }

    const strokePair = (list, color, width, glowW) => {
      if (list.length === 0) return;
      for (const c of list) drawEdgePath(activeEdgesLayer, c);
      activeEdgesLayer.stroke({ width: glowW, color, alpha: 0.22 });
      for (const c of list) drawEdgePath(activeEdgesLayer, c);
      activeEdgesLayer.stroke({ width, color, alpha: 0.96 });
    };

    strokePair(mainNorm, 0xe6b85c, 16, 30);
    strokePair(mainAsc, 0xc084fc, 16, 30);
    strokePair(set1Edges, 0x38bdf8, 15, 28);
    strokePair(set2Edges, 0xfb923c, 15, 28);
  }

  function renderOverlayEdgesAndHighlights() {
    overlayEdgesLayer.clear();
    while (highlightLayer.children.length > 0) {
      const ch = highlightLayer.removeChildAt(0);
      ch.destroy();
    }
    if (!state.tree) return;

    const addRing = (nodeId, ringKey, scaleMult = 1.0) => {
      const n = state.nodesById.get(nodeId);
      if (!n) return;
      const tex = textures.get(ringKey);
      if (!tex) return;
      const sp = new PIXI.Sprite(tex);
      sp.anchor.set(0.5);
      sp.x = n.x;
      sp.y = n.y;
      const targetR = nodeVisualRadius(n) * 1.48 * scaleMult;
      const scale = targetR / 58;
      sp.scale.set(scale);
      highlightLayer.addChild(sp);
    };

    // 1. Search match rings
    for (const id of state.searchMatchIds) {
      addRing(id, 'ring|search', 1.08);
    }

    // 2. Active plan preview path
    if (state.planPreviewActive && state.planReport && state.planReport.combinedOrderedNodesToAllocate) {
      const planSet = new Set(state.planReport.combinedOrderedNodesToAllocate);
      const mainSet = new Set((state.build && state.build.allocatedNodeIds) || []);
      const planConns = [];
      for (const c of state.tree.connections) {
        if (c.isBridge ?? c.isClassToAscendancyBridge) continue;
        const aP = planSet.has(c.fromId), bP = planSet.has(c.toId);
        const aM = mainSet.has(c.fromId), bM = mainSet.has(c.toId);
        if ((aP || aM) && (bP || bM) && (aP || bP)) {
          planConns.push(c);
        }
      }
      if (planConns.length > 0) {
        for (const c of planConns) drawEdgePath(overlayEdgesLayer, c);
        overlayEdgesLayer.stroke({ width: 32, color: 0x818cf8, alpha: 0.24 });
        for (const c of planConns) drawEdgePath(overlayEdgesLayer, c);
        overlayEdgesLayer.stroke({ width: 17, color: 0x818cf8, alpha: 0.94 });
      }
      for (const id of planSet) addRing(id, 'ring|plan', 1.02);
    }

    // 3. Dependent orphan warning highlights
    if (state.orphanNodeIds.length > 0) {
      if (state.orphanTargetId) addRing(state.orphanTargetId, 'ring|previewBad', 1.15);
      for (const id of state.orphanNodeIds) addRing(id, 'ring|orphan', 1.08);
    }

    // 4. Hover shortest path preview
    if (state.hoverPreview && state.hoverPreview.edgePairs && state.hoverPreview.edgePairs.length > 0) {
      const ok = state.hoverPreview.reachable && state.hoverPreview.affordable;
      const color = ok ? 0x34d399 : 0xf87171;
      for (const [u, v] of state.hoverPreview.edgePairs) {
        const conn = state.edgesByPair.get(pairKey(u, v));
        if (conn) {
          drawEdgePath(overlayEdgesLayer, conn);
        } else {
          const nu = state.nodesById.get(u), nv = state.nodesById.get(v);
          if (nu && nv) { overlayEdgesLayer.moveTo(nu.x, nu.y); overlayEdgesLayer.lineTo(nv.x, nv.y); }
        }
      }
      overlayEdgesLayer.stroke({ width: 32, color, alpha: 0.26 });
      for (const [u, v] of state.hoverPreview.edgePairs) {
        const conn = state.edgesByPair.get(pairKey(u, v));
        if (conn) {
          drawEdgePath(overlayEdgesLayer, conn);
        } else {
          const nu = state.nodesById.get(u), nv = state.nodesById.get(v);
          if (nu && nv) { overlayEdgesLayer.moveTo(nu.x, nu.y); overlayEdgesLayer.lineTo(nv.x, nv.y); }
        }
      }
      overlayEdgesLayer.stroke({ width: 18, color, alpha: 0.96 });

      const ringKey = ok ? 'ring|previewOk' : 'ring|previewBad';
      for (const id of state.hoverPreview.nodesToAllocate) {
        addRing(id, ringKey, 1.04);
      }
    }

    // 5. Hovered node ring
    if (state.hoveredNodeId) {
      addRing(state.hoveredNodeId, 'ring|hover', 1.12);
    }
  }

  function rebuildAllNodeSprites() {
    while (nodesLayer.children.length > 0) {
      const ch = nodesLayer.removeChildAt(0);
      ch.destroy();
    }
    nodeSprites.clear();
    prevVisibleCells.clear();

    for (const n of state.nodesList) {
      const sp = new PIXI.Sprite(resolveNodeTexture(n));
      sp.anchor.set(0.5);
      sp.x = n.x;
      sp.y = n.y;
      sp.visible = false;
      nodesLayer.addChild(sp);
      nodeSprites.set(n.id, sp);
    }
    updateViewportCulling(true);
  }

  function refreshNodeTextures() {
    for (const n of state.nodesList) {
      const sp = nodeSprites.get(n.id);
      if (!sp) continue;
      const nextTex = resolveNodeTexture(n);
      if (sp.texture !== nextTex) sp.texture = nextTex;
    }
  }

  // ==================== Spatial Grid Viewport Culling (CELL = 1600) ====================
  function applyCameraTransform() {
    if (!worldContainer || !app) return;
    const w = app.renderer.width / app.renderer.resolution;
    const h = app.renderer.height / app.renderer.resolution;
    worldContainer.scale.set(state.camera.scale);
    worldContainer.x = w * 0.5 - state.camera.x * state.camera.scale;
    worldContainer.y = h * 0.5 - state.camera.y * state.camera.scale;
    updateViewportCulling(false);
    $('hud-zoom').textContent = Math.round(state.camera.scale * 100) + '%';
  }

  function updateViewportCulling(forceAll = false) {
    if (!app || !state.tree) return;
    const w = app.renderer.width / app.renderer.resolution;
    const h = app.renderer.height / app.renderer.resolution;
    const sc = state.camera.scale;
    const margin = Math.max(260, 140 / sc);

    const viewMinX = state.camera.x - (w * 0.5) / sc - margin;
    const viewMaxX = state.camera.x + (w * 0.5) / sc + margin;
    const viewMinY = state.camera.y - (h * 0.5) / sc - margin;
    const viewMaxY = state.camera.y + (h * 0.5) / sc + margin;

    const minCx = Math.floor(viewMinX / CELL);
    const maxCx = Math.floor(viewMaxX / CELL);
    const minCy = Math.floor(viewMinY / CELL);
    const maxCy = Math.floor(viewMaxY / CELL);

    const nextCells = new Set();
    for (let cx = minCx; cx <= maxCx; cx++) {
      for (let cy = minCy; cy <= maxCy; cy++) {
        const key = cx + ',' + cy;
        if (state.spatialGrid.has(key)) nextCells.add(key);
      }
    }

    if (forceAll) {
      for (const sp of nodeSprites.values()) sp.visible = false;
      prevVisibleCells.clear();
    } else {
      for (const oldKey of prevVisibleCells) {
        if (!nextCells.has(oldKey)) {
          const list = state.spatialGrid.get(oldKey);
          if (list) {
            for (let i = 0; i < list.length; i++) {
              const sp = nodeSprites.get(state.nodesList[list[i]].id);
              if (sp) sp.visible = false;
            }
          }
        }
      }
    }

    let visibleCount = 0;
    for (const key of nextCells) {
      const list = state.spatialGrid.get(key);
      if (!list) continue;
      for (let i = 0; i < list.length; i++) {
        const n = state.nodesList[list[i]];
        const inView = n.x >= viewMinX && n.x <= viewMaxX && n.y >= viewMinY && n.y <= viewMaxY;
        const sp = nodeSprites.get(n.id);
        if (sp) sp.visible = inView;
        if (inView) visibleCount++;
      }
    }

    prevVisibleCells.clear();
    for (const k of nextCells) prevVisibleCells.add(k);

    state.telemetry.visibleNodes = visibleCount;
    state.telemetry.visibleCells = nextCells.size;
    $('hud-visible').textContent = visibleCount + '/' + state.telemetry.totalNodes;
  }

  function screenToWorld(sx, sy) {
    return {
      x: (sx - worldContainer.x) / state.camera.scale,
      y: (sy - worldContainer.y) / state.camera.scale
    };
  }

  function worldToScreen(wx, wy) {
    return {
      x: wx * state.camera.scale + worldContainer.x,
      y: wy * state.camera.scale + worldContainer.y
    };
  }

  function hitTestNode(wx, wy) {
    const cx = Math.floor(wx / CELL);
    const cy = Math.floor(wy / CELL);
    const minHitPadding = 16 / Math.max(state.camera.scale, 0.05);

    let bestNode = null;
    let bestDistSq = Infinity;

    for (let dx = -1; dx <= 1; dx++) {
      for (let dy = -1; dy <= 1; dy++) {
        const list = state.spatialGrid.get((cx + dx) + ',' + (cy + dy));
        if (!list) continue;
        for (let i = 0; i < list.length; i++) {
          const n = state.nodesList[list[i]];
          const r = Math.max(nodeVisualRadius(n) * 1.25, minHitPadding);
          const ddx = wx - n.x;
          const ddy = wy - n.y;
          const dSq = ddx * ddx + ddy * ddy;
          if (dSq <= r * r && dSq < bestDistSq) {
            bestDistSq = dSq;
            bestNode = n;
          }
        }
      }
    }
    return bestNode;
  }

  function animateCameraTo(targetX, targetY, targetScale, durationMs = 340) {
    const clampedScale = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, targetScale));
    if (durationMs <= 0) {
      state.camera.anim = null;
      state.camera.x = targetX;
      state.camera.y = targetY;
      state.camera.scale = clampedScale;
      applyCameraTransform();
      return;
    }
    state.camera.anim = {
      startTime: performance.now(),
      duration: durationMs,
      fromX: state.camera.x,
      fromY: state.camera.y,
      fromScale: state.camera.scale,
      toX: targetX,
      toY: targetY,
      toScale: clampedScale
    };
  }

  function fitAll(instant = false) {
    if (!state.tree || !app) return;
    const w = app.renderer.width / app.renderer.resolution;
    const h = app.renderer.height / app.renderer.resolution;
    const bw = Math.max(1000, state.tree.maxX - state.tree.minX);
    const bh = Math.max(1000, state.tree.maxY - state.tree.minY);
    const sc = Math.min((w * 0.90) / bw, (h * 0.90) / bh);
    const cx = (state.tree.minX + state.tree.maxX) * 0.5;
    const cy = (state.tree.minY + state.tree.maxY) * 0.5;
    animateCameraTo(cx, cy, Math.max(MIN_ZOOM, Math.min(0.25, sc)), instant ? 0 : 380);
  }

  function focusNode(nodeId, targetZoom = 0.42, instant = false) {
    const n = state.nodesById.get(String(nodeId));
    if (!n) return false;
    animateCameraTo(n.x, n.y, targetZoom, instant ? 0 : 340);
    return true;
  }

  function focusClass(instant = false) {
    if (!state.build) return;
    const cls = state.classesByIndex.get(state.build.classIndex);
    if (cls && cls.startNodeId && state.nodesById.has(cls.startNodeId)) {
      focusNode(cls.startNodeId, 0.24, instant);
    } else {
      fitAll(instant);
    }
  }

  function focusAscendancy(instant = false) {
    if (state.build && state.build.ascendancyId) {
      const asc = state.ascById.get(state.build.ascendancyId);
      if (asc && asc.startNodeId && state.nodesById.has(asc.startNodeId)) {
        focusNode(asc.startNodeId, 0.42, instant);
        return;
      }
    }
    animateCameraTo(0, 0, 0.34, instant ? 0 : 340);
  }

  function focusBuildBounds(instant = false) {
    if (!state.build || !app) return fitAll(instant);
    const ids = [
      ...(state.build.allocatedNodeIds || []),
      ...(state.build.weaponSet1NodeIds || []),
      ...(state.build.weaponSet2NodeIds || [])
    ];
    let minX = Infinity, maxX = -Infinity, minY = Infinity, maxY = -Infinity, count = 0;
    for (const id of ids) {
      const n = state.nodesById.get(id);
      if (!n) continue;
      if (n.x < minX) minX = n.x;
      if (n.x > maxX) maxX = n.x;
      if (n.y < minY) minY = n.y;
      if (n.y > maxY) maxY = n.y;
      count++;
    }
    if (count <= 1) return focusClass(instant);
    const w = app.renderer.width / app.renderer.resolution;
    const h = app.renderer.height / app.renderer.resolution;
    const pad = 900;
    const sc = Math.min((w * 0.85) / Math.max(1200, maxX - minX + pad), (h * 0.85) / Math.max(1200, maxY - minY + pad));
    animateCameraTo((minX + maxX) * 0.5, (minY + maxY) * 0.5, Math.max(0.08, Math.min(0.45, sc)), instant ? 0 : 420);
  }

  // ==================== Client-Side Fast BFS Hover Path Preview ====================
  function computeHoverPath(targetId) {
    if (!state.tree || !state.build || !targetId) return null;
    const target = state.nodesById.get(targetId);
    if (!target) return null;

    const layer = state.activeLayer;
    const mainSet = new Set(state.build.allocatedNodeIds || []);
    const set1Set = new Set(state.build.weaponSet1NodeIds || []);
    const set2Set = new Set(state.build.weaponSet2NodeIds || []);
    const pts = state.report ? state.report.points : null;

    if (target.kind === 'Root') {
      return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Root node cannot be allocated.', reasonZh: '根节点不可分配。' };
    }
    if (isOtherClassStart(target, state.build.classIndex)) {
      return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: "Cannot allocate another class's starting node.", reasonZh: '不能分配其他职业的起始节点。' };
    }

    const runMultiBfs = (frontier, canTraverse) => {
      const visited = new Set();
      const parent = new Map();
      const queue = [];
      let head = 0;

      for (const s of frontier) {
        if (!visited.has(s)) {
          visited.add(s);
          parent.set(s, null);
          queue.push(s);
        }
      }
      if (visited.has(targetId)) return { nodes: [], edges: [] };

      let found = false;
      while (head < queue.length) {
        const curId = queue[head++];
        const cur = state.nodesById.get(curId);
        if (!cur) continue;
        const nbs = cur.neighbors || cur.neighborIds || [];
        for (let i = 0; i < nbs.length; i++) {
          const nbId = nbs[i];
          if (visited.has(nbId)) continue;
          const nb = state.nodesById.get(nbId);
          if (!nb || !canTraverse(nb)) continue;
          visited.add(nbId);
          parent.set(nbId, curId);
          if (nbId === targetId) { found = true; break; }
          queue.push(nbId);
        }
        if (found) break;
      }
      if (!found) return null;

      const revNodes = [];
      const edges = [];
      let cur = targetId;
      while (cur != null) {
        const prev = parent.get(cur);
        if (prev == null) break;
        revNodes.push(cur);
        edges.push([prev, cur]);
        cur = prev;
      }
      revNodes.reverse();
      return { nodes: revNodes, edges };
    };

    const calcCost = (ids) => {
      let c = 0;
      for (const id of ids) {
        const n = state.nodesById.get(id);
        if (n && !isPointFree(n)) c++;
      }
      return c;
    };

    // Ascendancy branch
    if (isAscNode(target)) {
      if (layer !== 'Main') {
        return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Ascendancy nodes cannot be allocated to a Weapon Set.', reasonZh: '升华天赋节点不能分配到武器组中。' };
      }
      if (!state.build.ascendancyId || state.build.ascendancyId.toLowerCase() !== target.ascendancyId.toLowerCase()) {
        return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Select matching Ascendancy first.', reasonZh: '请先选择对应的升华职业。' };
      }
      if (mainSet.has(targetId)) {
        return { reachable: true, affordable: true, alreadyAllocated: true, nodesToAllocate: [], edgePairs: [], pointCost: 0 };
      }

      const frontier = [];
      for (const id of mainSet) {
        const n = state.nodesById.get(id);
        if (n && n.ascendancyId && n.ascendancyId.toLowerCase() === target.ascendancyId.toLowerCase()) frontier.push(id);
      }
      if (frontier.length === 0) {
        const asc = state.ascById.get(state.build.ascendancyId);
        if (asc && asc.startNodeId && state.nodesById.has(asc.startNodeId)) frontier.push(asc.startNodeId);
      }
      const res = runMultiBfs(frontier, (nb) =>
        nb.kind !== 'Root' && !nb.isClassStart && nb.ascendancyId && nb.ascendancyId.toLowerCase() === target.ascendancyId.toLowerCase()
      );
      if (!res) {
        return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Ascendancy node not reachable.', reasonZh: '无法连通至该升华节点。' };
      }
      const cost = calcCost(res.nodes);
      const ascRem = pts ? (pts.ascendancyMax - pts.ascendancyUsed) : 8;
      return {
        reachable: true,
        affordable: cost <= ascRem,
        nodesToAllocate: res.nodes,
        edgePairs: res.edges,
        pointCost: cost,
        reasonEn: cost > ascRem ? 'Insufficient ascendancy points (' + ascRem + ' left).' : null,
        reasonZh: cost > ascRem ? '升华点数不足（剩余 ' + ascRem + ' 点）。' : null
      };
    }

    // Normal branch
    if (layer !== 'Main' && (target.isJewelSocket || target.isKeystone || target.isClassStart)) {
      return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Jewel sockets, keystones, and class starts cannot be in a Weapon Set.', reasonZh: '珠宝插槽、核心基石和职业起点不可分配到武器组。' };
    }

    if (layer === 'Main' && mainSet.has(targetId)) {
      return { reachable: true, affordable: true, alreadyAllocated: true, nodesToAllocate: [], edgePairs: [], pointCost: 0 };
    }
    if (layer === 'WeaponSet1' && (mainSet.has(targetId) || set1Set.has(targetId))) {
      return { reachable: true, affordable: true, alreadyAllocated: true, nodesToAllocate: [], edgePairs: [], pointCost: 0 };
    }
    if (layer === 'WeaponSet2' && (mainSet.has(targetId) || set2Set.has(targetId))) {
      return { reachable: true, affordable: true, alreadyAllocated: true, nodesToAllocate: [], edgePairs: [], pointCost: 0 };
    }

    const oppSet = layer === 'WeaponSet1' ? set2Set : layer === 'WeaponSet2' ? set1Set : null;
    if (oppSet && oppSet.has(targetId)) {
      const nbs = target.neighbors || target.neighborIds || [];
      const adjMain = nbs.find((id) => mainSet.has(id));
      if (adjMain) {
        const c = isPointFree(target) ? 0 : 1;
        return { reachable: true, affordable: true, nodesToAllocate: [targetId], edgePairs: [[adjMain, targetId]], pointCost: c };
      }
      return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Allocated in opposite Weapon Set; promote path to Main first.', reasonZh: '已分配在另一武器组且未连接主天赋树。' };
    }

    const frontier = [];
    const frontierSet = new Set();
    for (const id of mainSet) {
      const n = state.nodesById.get(id);
      if (n && !isAscNode(n) && n.kind !== 'Root' && !frontierSet.has(id)) { frontierSet.add(id); frontier.push(id); }
    }
    if (layer === 'WeaponSet1') {
      for (const id of set1Set) {
        const n = state.nodesById.get(id);
        if (n && !isAscNode(n) && n.kind !== 'Root' && !frontierSet.has(id)) { frontierSet.add(id); frontier.push(id); }
      }
    } else if (layer === 'WeaponSet2') {
      for (const id of set2Set) {
        const n = state.nodesById.get(id);
        if (n && !isAscNode(n) && n.kind !== 'Root' && !frontierSet.has(id)) { frontierSet.add(id); frontier.push(id); }
      }
    }
    if (frontier.length === 0) {
      const cls = state.classesByIndex.get(state.build.classIndex);
      if (cls && cls.startNodeId) frontier.push(cls.startNodeId);
    }

    const res = runMultiBfs(frontier, (nb) => {
      if (nb.kind === 'Root' || isAscNode(nb)) return false;
      if (isOtherClassStart(nb, state.build.classIndex)) return false;
      if (layer !== 'Main') {
        if (oppSet && oppSet.has(nb.id)) return false;
        if (!frontierSet.has(nb.id) && (nb.isJewelSocket || nb.isKeystone || nb.isClassStart)) return false;
      }
      return true;
    });

    if (!res) {
      return { reachable: false, affordable: false, nodesToAllocate: [], edgePairs: [], pointCost: 0, reasonEn: 'Node not reachable on current layer.', reasonZh: '无法在当前图层连通至该节点。' };
    }

    const cost = calcCost(res.nodes);
    let affordable = true;
    let reasonEn = null, reasonZh = null;
    if (pts) {
      const remNormal = pts.normalBudgetMax - pts.totalNormalBudgetUsed;
      if (layer === 'Main' && cost > remNormal) {
        affordable = false;
        reasonEn = 'Insufficient passive points (' + remNormal + ' left).';
        reasonZh = '普通天赋点不足（剩余 ' + remNormal + ' 点）。';
      } else if (layer === 'WeaponSet1') {
        const set1Rem = Math.min(pts.weaponSetBudgetMax - pts.weaponSet1Used, pts.normalBudgetMax - (pts.normalMainUsed + pts.weaponSet1Used));
        if (cost > set1Rem) {
          affordable = false;
          reasonEn = 'Weapon Set I budget exceeded (' + set1Rem + ' left).';
          reasonZh = '武器组 I 点数不足（剩余 ' + set1Rem + ' 点）。';
        }
      } else if (layer === 'WeaponSet2') {
        const set2Rem = Math.min(pts.weaponSetBudgetMax - pts.weaponSet2Used, pts.normalBudgetMax - (pts.normalMainUsed + pts.weaponSet2Used));
        if (cost > set2Rem) {
          affordable = false;
          reasonEn = 'Weapon Set II budget exceeded (' + set2Rem + ' left).';
          reasonZh = '武器组 II 点数不足（剩余 ' + set2Rem + ' 点）。';
        }
      }
    }
    return { reachable: true, affordable, nodesToAllocate: res.nodes, edgePairs: res.edges, pointCost: cost, reasonEn, reasonZh };
  }

  // ==================== Tooltip & Inline Popovers ====================
  function showTooltip(node, clientX, clientY) {
    const el = $('node-tooltip');
    if (!node) {
      el.classList.remove('visible');
      return;
    }

    const layerSt = getNodeLayerState(node.id);
    const title = nodeDisplayName(node);
    const sec = nodeSecondaryName(node);

    let statusBadge = '<span class="badge badge-kind">' + escHtml(t('unallocated')) + '</span>';
    if (layerSt === 'main') statusBadge = '<span class="badge badge-main">' + escHtml(t('allocatedMain')) + '</span>';
    else if (layerSt === 'set1') statusBadge = '<span class="badge badge-set1">' + escHtml(t('allocatedSet1')) + '</span>';
    else if (layerSt === 'set2') statusBadge = '<span class="badge badge-set2">' + escHtml(t('allocatedSet2')) + '</span>';

    let html = '<div class="tt-head"><div><div class="tt-title">' + escHtml(title) + '</div>'
      + (sec ? '<div class="tt-sub">' + escHtml(sec) + '</div>' : '')
      + '</div><span style="font-size:10.5px;color:var(--text-dim);font-family:Consolas,monospace">#' + escHtml(node.id) + '</span></div>';

    html += '<div class="tt-badges"><span class="badge badge-kind">' + escHtml(kindLabel(node.kind)) + '</span>' + statusBadge;
    if (isAscNode(node)) {
      const asc = state.ascById.get(node.ascendancyId);
      const ascName = asc ? (state.lang === 'zh' ? (asc.nameZh || asc.name) : asc.name) : node.ascendancyId;
      html += '<span class="badge badge-asc">' + escHtml(ascName) + '</span>';
    }
    html += '</div>';

    // Stats / Attribute / Variant details
    if (node.isGenericAttribute) {
      const chosen = state.build && state.build.attributeChoices && state.build.attributeChoices[node.id];
      const attrMap = { Strength: t('attrStr'), Dexterity: t('attrDex'), Intelligence: t('attrInt') };
      html += '<ul class="tt-stats">';
      if (layerSt !== 'unallocated' && chosen) {
        html += '<li style="color:var(--gold-bright);font-weight:600">✓ ' + escHtml(attrMap[chosen] || ('+5 ' + chosen)) + '</li>';
      } else {
        html += '<li>' + escHtml(state.lang === 'zh' ? '可选 +5 力量 / +5 敏捷 / +5 智慧' : 'Choose +5 Strength, +5 Dexterity, or +5 Intelligence') + '</li>';
      }
      html += '</ul>';
    } else if (node.isMultipleChoiceVariant && node.variantEffects && node.variantEffects.length > 0) {
      const activeIdx = (state.build && state.build.variantChoices && state.build.variantChoices[node.id] != null)
        ? state.build.variantChoices[node.id] : 0;
      for (let i = 0; i < node.variantEffects.length; i++) {
        const ve = node.variantEffects[i];
        const vStats = state.lang === 'zh'
          ? (ve.statsZh && ve.statsZh.length ? ve.statsZh : (ve.statsClean || ve.stats || []))
          : (ve.statsClean || ve.stats || []);
        const isAct = layerSt !== 'unallocated' && i === activeIdx;
        html += '<div class="tt-variant' + (isAct ? ' active' : '') + '">'
          + '<div style="font-weight:700;margin-bottom:2px">' + escHtml(t('variantPrefix')) + ' ' + (i + 1)
          + (isAct ? ' · ' + escHtml(t('activeTag')) : '') + '</div>'
          + vStats.map((s) => '<div>' + escHtml(s) + '</div>').join('')
          + '</div>';
      }
    } else {
      const stLines = nodeStats(node);
      if (stLines.length > 0) {
        html += '<ul class="tt-stats">' + stLines.map((s) => '<li>' + escHtml(s) + '</li>').join('') + '</ul>';
      }
    }

    // Hover path cost section
    const hp = state.hoverPreview;
    if (hp) {
      if (hp.alreadyAllocated) {
        html += '<div class="tt-cost info">' + escHtml(t('alreadyAlloc')) + '</div>';
      } else if (hp.reachable && hp.affordable) {
        const msg = hp.pointCost === 0
          ? t('costFree')
          : t('costPreview', { n: hp.pointCost, nodes: hp.nodesToAllocate.length });
        html += '<div class="tt-cost ok">' + escHtml(msg) + '</div>';
      } else {
        const rsn = state.lang === 'zh' ? (hp.reasonZh || hp.reasonEn || t('planUnreachable')) : (hp.reasonEn || hp.reasonZh || t('planUnreachable'));
        html += '<div class="tt-cost bad">' + escHtml(rsn) + '</div>';
      }
    }

    // Action hint
    let hint = t('clickHintUnalloc');
    if (layerSt !== 'unallocated') {
      if (node.isGenericAttribute) hint = t('clickHintAttr');
      else if (node.isMultipleChoiceVariant && node.variantEffects && node.variantEffects.length > 0) hint = t('clickHintVariant');
      else hint = t('clickHintAlloc');
    }
    html += '<div class="tt-hint">' + escHtml(hint) + '</div>';

    el.innerHTML = html;
    el.classList.add('visible');

    // Clamp tooltip cleanly inside viewport
    const pad = 16;
    const rect = el.getBoundingClientRect();
    let left = clientX + 18;
    let top = clientY + 18;
    if (left + rect.width > window.innerWidth - pad) left = clientX - rect.width - 16;
    if (top + rect.height > window.innerHeight - pad) top = window.innerHeight - rect.height - pad;
    if (left < pad) left = pad;
    if (top < pad) top = pad;
    el.style.left = left + 'px';
    el.style.top = top + 'px';
  }

  function closeChoicePopover() {
    state.popoverNodeId = null;
    $('choice-popover').classList.remove('visible');
  }

  function openChoicePopover(node, clientX, clientY) {
    const pop = $('choice-popover');
    const opts = $('pop-options');
    opts.innerHTML = '';
    state.popoverNodeId = node.id;

    if (node.isGenericAttribute) {
      $('pop-title').textContent = t('attrPopTitle') + ' · #' + node.id;
      const cur = (state.build.attributeChoices && state.build.attributeChoices[node.id]) || '';
      const choices = [
        { val: 'Strength', label: t('attrStr'), cls: 'pop-opt-str' },
        { val: 'Dexterity', label: t('attrDex'), cls: 'pop-opt-dex' },
        { val: 'Intelligence', label: t('attrInt'), cls: 'pop-opt-int' }
      ];
      for (const ch of choices) {
        const btn = document.createElement('button');
        btn.className = 'pop-opt ' + ch.cls + (cur === ch.val ? ' selected' : '');
        btn.textContent = (cur === ch.val ? '✓ ' : '') + ch.label;
        btn.addEventListener('click', async () => {
          closeChoicePopover();
          await setAttributeChoice(node.id, ch.val);
        });
        opts.appendChild(btn);
      }
    } else if (node.isMultipleChoiceVariant && node.variantEffects && node.variantEffects.length > 0) {
      $('pop-title').textContent = t('variantPopTitle') + ' · ' + nodeDisplayName(node);
      const cur = (state.build.variantChoices && state.build.variantChoices[node.id] != null)
        ? state.build.variantChoices[node.id] : 0;
      node.variantEffects.forEach((ve, idx) => {
        const vStats = state.lang === 'zh'
          ? (ve.statsZh && ve.statsZh.length ? ve.statsZh : (ve.statsClean || ve.stats || []))
          : (ve.statsClean || ve.stats || []);
        const btn = document.createElement('button');
        btn.className = 'pop-opt' + (cur === idx ? ' selected' : '');
        btn.innerHTML = '<div style="font-weight:700;margin-bottom:2px">' + (cur === idx ? '✓ ' : '')
          + escHtml(t('variantPrefix')) + ' ' + (idx + 1) + '</div>'
          + '<div style="font-size:11.5px;color:#cbd5e1">' + vStats.map(escHtml).join('<br>') + '</div>';
        btn.addEventListener('click', async () => {
          closeChoicePopover();
          await setVariantChoice(node.id, idx);
        });
        opts.appendChild(btn);
      });
    } else {
      return;
    }

    pop.classList.add('visible');
    const rect = pop.getBoundingClientRect();
    const pad = 12;
    let left = clientX + 12;
    let top = clientY + 12;
    if (left + rect.width > window.innerWidth - pad) left = window.innerWidth - rect.width - pad;
    if (top + rect.height > window.innerHeight - pad) top = window.innerHeight - rect.height - pad;
    if (left < pad) left = pad;
    if (top < pad) top = pad;
    pop.style.left = left + 'px';
    pop.style.top = top + 'px';
  }

  // ==================== Build Mutations & API Actions ====================
  function pushUndo(prevBuild) {
    if (!prevBuild) return;
    state.undoStack.push(cloneBuild(prevBuild));
    if (state.undoStack.length > 100) state.undoStack.shift();
    state.redoStack = [];
    updateUndoRedoButtons();
  }

  function updateUndoRedoButtons() {
    $('btn-undo').disabled = state.undoStack.length === 0;
    $('btn-redo').disabled = state.redoStack.length === 0;
  }

  function clearOrphanWarning() {
    state.orphanTargetId = null;
    state.orphanNodeIds = [];
    $('orphan-banner').classList.remove('visible');
    renderOverlayEdgesAndHighlights();
  }

  function showOrphanWarning(nodeId, orphanIds) {
    state.orphanTargetId = nodeId;
    state.orphanNodeIds = orphanIds.slice();
    const n = state.nodesById.get(nodeId);
    const name = nodeDisplayName(n) || nodeId;
    $('orphan-text').textContent = t('orphanPrefix', { name, n: orphanIds.length });
    $('btn-orphan-cascade').textContent = t('orphanCascadeBtn', { n: orphanIds.length });
    $('btn-orphan-dismiss').textContent = t('cancel');
    $('orphan-banner').classList.add('visible');
    renderOverlayEdgesAndHighlights();
  }

  function syncAfterBuildChange(newBuild, newReport, keepPlanPreview = false) {
    state.build = newBuild;
    if (newReport) state.report = newReport;
    if (!keepPlanPreview) {
      state.planPreviewActive = false;
      $('plan-banner').classList.remove('visible');
    }
    clearOrphanWarning();
    if (state.hoveredNodeId) {
      state.hoverPreview = computeHoverPath(state.hoveredNodeId);
    }
    syncHeaderControls();
    renderBackdrop();
    refreshNodeTextures();
    renderActiveEdges();
    renderOverlayEdgesAndHighlights();
    renderInspector();
    updateUndoRedoButtons();
  }

  async function evaluateCurrentBuild(buildSnapshot) {
    const report = await apiPost('/api/tree/evaluate', {
      version: state.currentVersion,
      build: buildSnapshot
    });
    return report;
  }

  async function allocateNode(targetNodeId, layerOverride = null) {
    if (!state.build || state.isMutating) return null;
    state.isMutating = true;
    try {
      const layer = layerOverride || state.activeLayer;
      const defaultAttribute = getDefaultPrimaryAttribute(state.build.classIndex);
      const prev = cloneBuild(state.build);
      const resp = await apiPost('/api/tree/allocate', {
        version: state.currentVersion,
        build: state.build,
        targetNodeId: String(targetNodeId),
        layer,
        defaultAttribute
      });
      const res = resp && resp.result ? resp.result : null;
      if (res && res.success) {
        if (res.addedNodeIds && res.addedNodeIds.length > 0) {
          pushUndo(prev);
          syncAfterBuildChange(res.build, resp.report);
          showToast(t('toastAllocated', { n: res.addedNodeIds.length }), 'ok');
        }
      } else {
        const err = res
          ? (state.lang === 'zh' ? (res.errorZh || res.error) : (res.error || res.errorZh))
          : 'Allocation failed';
        showToast(err || 'Allocation failed', 'err');
      }
      return resp;
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    } finally {
      state.isMutating = false;
    }
  }

  async function deallocateNode(nodeId, cascade = false) {
    if (!state.build || state.isMutating) return null;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const resp = await apiPost('/api/tree/deallocate', {
        version: state.currentVersion,
        build: state.build,
        nodeId: String(nodeId),
        cascade: !!cascade
      });
      const res = resp && resp.result ? resp.result : null;
      if (res && res.success) {
        pushUndo(prev);
        syncAfterBuildChange(res.build, resp.report);
        showToast(t('toastRefunded', { n: (res.removedNodeIds || []).length }), 'ok');
      } else if (res && res.dependentOrphanIds && res.dependentOrphanIds.length > 0) {
        showOrphanWarning(String(nodeId), res.dependentOrphanIds);
      } else {
        const err = res
          ? (state.lang === 'zh' ? (res.errorZh || res.error) : (res.error || res.errorZh))
          : 'Deallocation failed';
        showToast(err || 'Deallocation failed', 'err');
      }
      return resp;
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    } finally {
      state.isMutating = false;
    }
  }

  async function setAttributeChoice(nodeId, attr) {
    if (!state.build || state.isMutating) return null;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const next = cloneBuild(state.build);
      next.attributeChoices = next.attributeChoices || {};
      next.attributeChoices[String(nodeId)] = attr;
      const report = await evaluateCurrentBuild(next);
      pushUndo(prev);
      syncAfterBuildChange(next, report);
      showToast(t('toastAttrChanged', { attr }), 'ok');
      return { build: next, report };
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    } finally {
      state.isMutating = false;
    }
  }

  async function setVariantChoice(nodeId, variantIndex) {
    if (!state.build || state.isMutating) return null;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const next = cloneBuild(state.build);
      next.variantChoices = next.variantChoices || {};
      next.variantChoices[String(nodeId)] = Number(variantIndex);
      const report = await evaluateCurrentBuild(next);
      pushUndo(prev);
      syncAfterBuildChange(next, report);
      showToast(t('toastVariantChanged', { idx: Number(variantIndex) + 1 }), 'ok');
      return { build: next, report };
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    } finally {
      state.isMutating = false;
    }
  }

  function makeFreshClassBuild(classIndex, ascendancyId = null) {
    const cls = state.classesByIndex.get(Number(classIndex)) || (state.tree && state.tree.classes[0]);
    const alloc = [];
    if (cls && cls.startNodeId && state.nodesById.has(cls.startNodeId)) alloc.push(cls.startNodeId);
    let finalAsc = null;
    if (ascendancyId) {
      const asc = state.ascById.get(ascendancyId);
      if (asc && asc.isAvailable && asc.classIndex === cls.index) {
        finalAsc = asc.id;
        if (asc.startNodeId && state.nodesById.has(asc.startNodeId) && !alloc.includes(asc.startNodeId)) {
          alloc.push(asc.startNodeId);
        }
      }
    }
    return {
      treeVersion: state.currentVersion,
      name: (cls ? cls.name : 'New') + ' Build',
      nameZh: (cls ? (cls.nameZh || cls.name) : '新建') + '构筑',
      classIndex: cls ? cls.index : 2,
      ascendancyId: finalAsc,
      maxNormalPoints: 123,
      maxAscendancyPoints: 8,
      maxWeaponSetPoints: 24,
      allocatedNodeIds: alloc,
      weaponSet1NodeIds: [],
      weaponSet2NodeIds: [],
      attributeChoices: {},
      variantChoices: {}
    };
  }

  async function switchClass(classIndex) {
    if (!state.tree || state.isMutating) return;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const next = makeFreshClassBuild(Number(classIndex), null);
      const report = await evaluateCurrentBuild(next);
      if (prev) pushUndo(prev);
      syncAfterBuildChange(next, report);
      focusClass();
    } catch (e) {
      showToast(String(e.message || e), 'err');
    } finally {
      state.isMutating = false;
    }
  }

  async function switchAscendancy(ascId) {
    if (!state.build || state.isMutating) return;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const next = cloneBuild(state.build);
      const cleanAscId = ascId ? String(ascId) : null;
      // Strip previous ascendancy nodes
      next.allocatedNodeIds = (next.allocatedNodeIds || []).filter((id) => {
        const n = state.nodesById.get(id);
        if (n && isAscNode(n)) {
          if (next.attributeChoices) delete next.attributeChoices[id];
          if (next.variantChoices) delete next.variantChoices[id];
          return false;
        }
        return true;
      });
      next.ascendancyId = cleanAscId;
      if (cleanAscId) {
        const asc = state.ascById.get(cleanAscId);
        if (asc && asc.startNodeId && state.nodesById.has(asc.startNodeId) && !next.allocatedNodeIds.includes(asc.startNodeId)) {
          next.allocatedNodeIds.push(asc.startNodeId);
        }
      }
      const report = await evaluateCurrentBuild(next);
      pushUndo(prev);
      syncAfterBuildChange(next, report);
      if (cleanAscId) focusAscendancy();
    } catch (e) {
      showToast(String(e.message || e), 'err');
    } finally {
      state.isMutating = false;
    }
  }

  async function loadDeadeyePreset() {
    if (state.isMutating) return null;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const resp = await apiGet('/api/tree/preset?id=deadeye_leveling&version=' + encodeURIComponent(state.currentVersion));
      if (resp && resp.ok && resp.build) {
        if (prev) pushUndo(prev);
        syncAfterBuildChange(resp.build, resp.report);
        focusBuildBounds();
        showToast(t('toastPresetOk'), 'ok');
      }
      return resp;
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    } finally {
      state.isMutating = false;
    }
  }

  async function undo() {
    if (state.undoStack.length === 0 || state.isMutating) return;
    state.isMutating = true;
    try {
      const prev = state.undoStack.pop();
      state.redoStack.push(cloneBuild(state.build));
      const report = await evaluateCurrentBuild(prev);
      syncAfterBuildChange(prev, report);
    } catch (e) {
      showToast(String(e.message || e), 'err');
    } finally {
      state.isMutating = false;
    }
  }

  async function redo() {
    if (state.redoStack.length === 0 || state.isMutating) return;
    state.isMutating = true;
    try {
      const next = state.redoStack.pop();
      state.undoStack.push(cloneBuild(state.build));
      const report = await evaluateCurrentBuild(next);
      syncAfterBuildChange(next, report);
    } catch (e) {
      showToast(String(e.message || e), 'err');
    } finally {
      state.isMutating = false;
    }
  }

  async function resetBuild() {
    if (!state.build || state.isMutating) return;
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      const next = makeFreshClassBuild(state.build.classIndex, state.build.ascendancyId);
      const report = await evaluateCurrentBuild(next);
      pushUndo(prev);
      syncAfterBuildChange(next, report);
      focusClass();
      showToast(t('toastReset'), 'ok');
    } catch (e) {
      showToast(String(e.message || e), 'err');
    } finally {
      state.isMutating = false;
    }
  }

  // ==================== Search & Highlighting ====================
  function runSearch(query, showDropdown = true) {
    state.searchQuery = (query || '').trim();
    const q = state.searchQuery.toLowerCase();
    const dd = $('search-dropdown');
    const badge = $('search-badge');

    if (!q) {
      state.searchMatchIds = [];
      state.searchCursor = -1;
      badge.classList.remove('visible');
      $('btn-search-next').disabled = true;
      dd.classList.remove('open');
      dd.innerHTML = '';
      renderOverlayEdgesAndHighlights();
      return [];
    }

    const exact = [];
    const others = [];
    for (const n of state.nodesList) {
      const idHit = n.id.toLowerCase() === q;
      const nameEn = (n.name || '').toLowerCase();
      const nameZh = (n.nameZh || '').toLowerCase();
      const sEn = (n.statsClean || n.stats || []).join(' ').toLowerCase();
      const sZh = (n.statsZh || []).join(' ').toLowerCase();

      if (idHit || nameEn === q || nameZh === q) {
        exact.push(n);
      } else if (nameEn.includes(q) || nameZh.includes(q) || sEn.includes(q) || sZh.includes(q) || n.id.includes(q)) {
        others.push(n);
      }
    }

    // Prioritize Notables/Keystones/Ascendancy in result order
    const rank = (n) => n.isKeystone ? 0 : (n.isNotable || n.kind === 'AscendancyNotable') ? 1 : n.isJewelSocket ? 2 : 3;
    others.sort((a, b) => rank(a) - rank(b));

    const matched = exact.concat(others);
    state.searchMatchIds = matched.map((n) => n.id);
    state.searchCursor = matched.length > 0 ? 0 : -1;

    badge.textContent = String(matched.length);
    badge.classList.add('visible');
    $('btn-search-next').disabled = matched.length === 0;
    renderOverlayEdgesAndHighlights();

    if (showDropdown && matched.length > 0) {
      dd.innerHTML = '';
      const slice = matched.slice(0, 28);
      for (const n of slice) {
        const item = document.createElement('div');
        item.className = 'search-item';
        const inPlan = state.planCandidateIds.includes(n.id);
        const stPreview = nodeStats(n)[0] || kindLabel(n.kind);
        item.innerHTML =
          '<div style="min-width:0;flex:1">'
          + '<div class="search-item-title">' + escHtml(nodeDisplayName(n)) + ' <span style="color:var(--text-dim);font-weight:400;font-size:10.5px">#' + escHtml(n.id) + '</span></div>'
          + '<div class="search-item-sub">' + escHtml(stPreview) + '</div>'
          + '</div>';
        item.addEventListener('click', () => {
          focusNode(n.id, 0.52);
          dd.classList.remove('open');
        });
        const addBtn = document.createElement('button');
        addBtn.className = 'btn btn-sm ' + (inPlan ? 'btn-green' : '');
        addBtn.textContent = inPlan ? t('addedPlan') : t('addToPlan');
        addBtn.addEventListener('click', (ev) => {
          ev.stopPropagation();
          addCandidateToPlan(n.id);
          addBtn.textContent = t('addedPlan');
          addBtn.className = 'btn btn-sm btn-green';
        });
        item.appendChild(addBtn);
        dd.appendChild(item);
      }
      dd.classList.add('open');
    } else {
      dd.classList.remove('open');
    }

    return state.searchMatchIds;
  }

  function nextSearchMatch() {
    if (state.searchMatchIds.length === 0) return null;
    if (state.searchCursor < 0 || state.searchCursor >= state.searchMatchIds.length) state.searchCursor = 0;
    const id = state.searchMatchIds[state.searchCursor];
    state.searchCursor = (state.searchCursor + 1) % state.searchMatchIds.length;
    focusNode(id, 0.52);
    $('search-dropdown').classList.remove('open');
    return id;
  }

  // ==================== Compare & Candidate Planner ====================
  function saveSnapshotA() {
    if (!state.build) return;
    state.snapshotA = cloneBuild(state.build);
    state.comparison = null;
    renderCompareSection();
    showToast(t('toastSnapA'), 'ok');
  }

  async function runCompareWithA() {
    if (!state.snapshotA || !state.build) return null;
    try {
      const cmp = await apiPost('/api/tree/compare', {
        version: state.currentVersion,
        buildA: state.snapshotA,
        buildB: state.build
      });
      state.comparison = cmp;
      renderCompareSection();
      return cmp;
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    }
  }

  function addCandidateToPlan(nodeId) {
    const id = String(nodeId);
    if (!state.nodesById.has(id)) return;
    if (!state.planCandidateIds.includes(id)) {
      state.planCandidateIds.push(id);
      state.planReport = null;
      state.planPreviewActive = false;
      $('plan-banner').classList.remove('visible');
      renderPlanSection();
      renderOverlayEdgesAndHighlights();
    }
  }

  function removeCandidateFromPlan(nodeId) {
    state.planCandidateIds = state.planCandidateIds.filter((x) => x !== String(nodeId));
    state.planReport = null;
    state.planPreviewActive = false;
    $('plan-banner').classList.remove('visible');
    renderPlanSection();
    renderOverlayEdgesAndHighlights();
  }

  async function runCandidatePlan() {
    if (!state.build || state.planCandidateIds.length === 0) return null;
    try {
      const plan = await apiPost('/api/tree/plan', {
        version: state.currentVersion,
        build: state.build,
        candidateNodeIds: state.planCandidateIds
      });
      state.planReport = plan;
      state.planPreviewActive = !!(plan && plan.combinedOrderedNodesToAllocate && plan.combinedOrderedNodesToAllocate.length > 0);
      renderPlanSection();
      updatePlanBanner();
      renderOverlayEdgesAndHighlights();
      return plan;
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    }
  }

  function updatePlanBanner() {
    const b = $('plan-banner');
    if (state.planPreviewActive && state.planReport && state.planReport.combinedOrderedNodesToAllocate.length > 0) {
      $('plan-banner-text').textContent = t('planBannerText', {
        pts: state.planReport.combinedTotalPointCost,
        nodes: state.planReport.combinedOrderedNodesToAllocate.length
      });
      $('btn-plan-banner-apply').textContent = t('planBannerApply');
      $('btn-plan-banner-clear').textContent = t('planBannerClear');
      b.classList.add('visible');
    } else {
      b.classList.remove('visible');
    }
  }

  async function applyPlannedPath() {
    if (!state.planReport || !state.build || state.isMutating) return;
    const targets = (state.planReport.individualCandidates || []).filter((c) => c.reachable && !c.alreadyAllocated);
    if (targets.length === 0) {
      showToast(t('toastPlanEmpty'), 'err');
      return;
    }
    state.isMutating = true;
    try {
      const prev = cloneBuild(state.build);
      let curBuild = cloneBuild(state.build);
      let lastReport = state.report;
      let totalAdded = 0;
      const defaultAttr = getDefaultPrimaryAttribute(curBuild.classIndex);

      for (const cand of targets) {
        const resp = await apiPost('/api/tree/allocate', {
          version: state.currentVersion,
          build: curBuild,
          targetNodeId: cand.nodeId,
          layer: 'Main',
          defaultAttribute: defaultAttr
        });
        if (resp && resp.result && resp.result.success) {
          curBuild = resp.result.build;
          lastReport = resp.report;
          totalAdded += (resp.result.addedNodeIds || []).length;
        } else if (resp && resp.result) {
          const err = state.lang === 'zh' ? (resp.result.errorZh || resp.result.error) : (resp.result.error || resp.result.errorZh);
          showToast(err || 'Allocation stopped', 'err');
          break;
        }
      }

      if (totalAdded > 0) {
        pushUndo(prev);
        state.planReport = null;
        state.planPreviewActive = false;
        syncAfterBuildChange(curBuild, lastReport);
        showToast(t('toastPlanApplied', { n: totalAdded }), 'ok');
      }
    } catch (e) {
      showToast(String(e.message || e), 'err');
    } finally {
      state.isMutating = false;
    }
  }

  // ==================== Import / Export ====================
  async function exportCurrentBuild() {
    if (!state.build) return null;
    try {
      const resp = await apiPost('/api/tree/export', { build: state.build });
      if (resp && resp.ok) {
        state.lastExport = resp;
        $('txt-export-code').value = resp.shareCode || '';
        $('txt-export-json').value = resp.json || '';
        $('btn-copy-code').disabled = !resp.shareCode;
        $('btn-copy-json').disabled = !resp.json;
        $('btn-dl-json').disabled = !resp.json;
        showToast(t('toastExported'), 'ok');
      }
      return resp;
    } catch (e) {
      showToast(String(e.message || e), 'err');
      return null;
    }
  }

  async function importBuildData() {
    const raw = $('txt-import').value.trim();
    const status = $('import-status');
    if (!raw) {
      status.style.color = 'var(--red)';
      status.textContent = state.lang === 'zh' ? '请先粘贴分享码或 JSON。' : 'Please paste a share code or JSON first.';
      return null;
    }
    try {
      const prev = cloneBuild(state.build);
      const resp = await apiPost('/api/tree/import', {
        version: state.currentVersion,
        data: raw
      });
      if (resp && resp.ok && resp.build) {
        if (prev) pushUndo(prev);
        syncAfterBuildChange(resp.build, resp.report);
        focusBuildBounds();
        status.style.color = 'var(--green)';
        status.textContent = t('toastImported');
        showToast(t('toastImported'), 'ok');
      } else {
        const err = (resp && resp.error) || 'Import failed';
        status.style.color = 'var(--red)';
        status.textContent = err;
        showToast(err, 'err');
      }
      return resp;
    } catch (e) {
      status.style.color = 'var(--red)';
      status.textContent = String(e.message || e);
      return null;
    }
  }

  async function copyText(str) {
    if (!str) return;
    try {
      await navigator.clipboard.writeText(str);
      showToast(t('toastCopied'), 'ok');
    } catch (_) {
      const ta = document.createElement('textarea');
      ta.value = str;
      document.body.appendChild(ta);
      ta.select();
      document.execCommand('copy');
      ta.remove();
      showToast(t('toastCopied'), 'ok');
    }
  }

  function downloadJson(jsonStr) {
    if (!jsonStr) return;
    const blob = new Blob([jsonStr], { type: 'application/json;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    const safeName = (state.build && (state.build.name || 'poe2-build') || 'poe2-build').replace(/[^a-zA-Z0-9_-]+/g, '_');
    a.href = url;
    a.download = safeName + '.json';
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  }

  // ==================== UI Rendering ====================
  function syncHeaderControls() {
    if (!state.tree || !state.build) return;

    // Class dropdown
    const selClass = $('sel-class');
    selClass.innerHTML = '';
    for (const cls of state.tree.classes) {
      const opt = document.createElement('option');
      opt.value = String(cls.index);
      opt.textContent = state.lang === 'zh'
        ? (cls.nameZh || cls.name) + ' (' + cls.name + ')'
        : cls.name + (cls.nameZh ? ' (' + cls.nameZh + ')' : '');
      if (cls.index === state.build.classIndex) opt.selected = true;
      selClass.appendChild(opt);
    }

    // Ascendancy dropdown for chosen class
    const selAsc = $('sel-ascendancy');
    selAsc.innerHTML = '';
    const noneOpt = document.createElement('option');
    noneOpt.value = '';
    noneOpt.textContent = t('noAscendancy');
    selAsc.appendChild(noneOpt);

    const cls = state.classesByIndex.get(state.build.classIndex);
    const ascs = cls ? (cls.ascendancies || []) : [];
    for (const asc of ascs) {
      if (!asc.isAvailable) continue;
      const opt = document.createElement('option');
      opt.value = asc.id;
      opt.textContent = state.lang === 'zh'
        ? (asc.nameZh || asc.name) + ' (' + asc.name + ')'
        : asc.name + (asc.nameZh ? ' (' + asc.nameZh + ')' : '');
      if (state.build.ascendancyId && state.build.ascendancyId.toLowerCase() === asc.id.toLowerCase()) {
        opt.selected = true;
      }
      selAsc.appendChild(opt);
    }

    // Build Name input
    const nameInp = $('inp-build-name');
    if (document.activeElement !== nameInp) {
      nameInp.value = state.lang === 'zh' ? (state.build.nameZh || state.build.name || '') : (state.build.name || '');
    }

    // Layer toggle buttons
    $('btn-layer-main').className = 'seg-btn' + (state.activeLayer === 'Main' ? ' active-main' : '');
    $('btn-layer-set1').className = 'seg-btn' + (state.activeLayer === 'WeaponSet1' ? ' active-set1' : '');
    $('btn-layer-set2').className = 'seg-btn' + (state.activeLayer === 'WeaponSet2' ? ' active-set2' : '');
  }

  function formatStatValue(val, unit) {
    const rounded = Math.abs(val - Math.round(val)) < 1e-6 ? Math.round(val) : Number(val.toFixed(2));
    const sign = rounded > 0 ? '+' : '';
    return sign + rounded + (unit || '');
  }

  function renderInspector() {
    renderStatsTab();
    renderCompareSection();
    renderPlanSection();
    renderTreeMeta();
  }

  function renderStatsTab() {
    const r = state.report;
    if (!r) return;

    const p = r.points;
    $('val-pt-normal').textContent = p.totalNormalBudgetUsed + ' / ' + p.normalBudgetMax;
    $('val-pt-asc').textContent = p.ascendancyUsed + ' / ' + p.ascendancyMax;
    $('val-pt-set1').textContent = p.weaponSet1Used + ' / ' + p.weaponSetBudgetMax;
    $('val-pt-set2').textContent = p.weaponSet2Used + ' / ' + p.weaponSetBudgetMax;

    $('bar-pt-normal').style.width = Math.min(100, (p.totalNormalBudgetUsed / Math.max(1, p.normalBudgetMax)) * 100) + '%';
    $('bar-pt-asc').style.width = Math.min(100, (p.ascendancyUsed / Math.max(1, p.ascendancyMax)) * 100) + '%';
    $('bar-pt-set1').style.width = Math.min(100, (p.weaponSet1Used / Math.max(1, p.weaponSetBudgetMax)) * 100) + '%';
    $('bar-pt-set2').style.width = Math.min(100, (p.weaponSet2Used / Math.max(1, p.weaponSetBudgetMax)) * 100) + '%';

    // Connectivity badge
    const badge = $('lbl-conn-badge');
    const errBox = $('validation-errors');
    if (r.validation && r.validation.valid) {
      badge.className = 'badge badge-ok';
      badge.textContent = t('connected');
      errBox.style.display = 'none';
      errBox.innerHTML = '';
    } else {
      badge.className = 'badge badge-err';
      badge.textContent = t('disconnected');
      const errs = state.lang === 'zh'
        ? ((r.validation && r.validation.errorsZh) || (r.validation && r.validation.errors) || [])
        : ((r.validation && r.validation.errors) || []);
      errBox.style.display = errs.length > 0 ? 'block' : 'none';
      errBox.innerHTML = errs.map((e) => '<div>• ' + escHtml(e) + '</div>').join('');
    }

    // Active layer stats
    $('btn-sl-main').className = 'seg-btn' + (state.statsLayer === 'main' ? ' active-main' : '');
    $('btn-sl-set1').className = 'seg-btn' + (state.statsLayer === 'weaponSet1' ? ' active-set1' : '');
    $('btn-sl-set2').className = 'seg-btn' + (state.statsLayer === 'weaponSet2' ? ' active-set2' : '');

    const layerData = r[state.statsLayer] || r.main;
    $('val-str').textContent = String(layerData ? layerData.totalStrength : 0);
    $('val-dex').textContent = String(layerData ? layerData.totalDexterity : 0);
    $('val-int').textContent = String(layerData ? layerData.totalIntelligence : 0);

    const aggList = $('aggregated-stats-list');
    const agg = (layerData && layerData.aggregatedStats) || [];
    if (agg.length === 0) {
      aggList.innerHTML = '<div style="font-size:11.5px;color:var(--text-dim);padding:6px 2px">' + escHtml(t('noStats')) + '</div>';
    } else {
      aggList.innerHTML = agg.map((s) => {
        const lbl = state.lang === 'zh' ? (s.labelZh || s.labelEn || s.key) : (s.labelEn || s.labelZh || s.key);
        return '<div class="stat-row"><span class="stat-label">' + escHtml(lbl) + '</span>'
          + '<span class="stat-val">' + escHtml(formatStatValue(s.value, s.unit)) + '</span></div>';
      }).join('');
    }

    const rawLines = state.lang === 'zh'
      ? ((layerData && layerData.rawStatsZh) || (layerData && layerData.rawStatsEn) || [])
      : ((layerData && layerData.rawStatsEn) || []);
    $('lbl-raw-stats').textContent = t('rawStats') + ' (' + rawLines.length + ')';
    $('raw-stats-list').innerHTML = rawLines.map((line) => '<div>' + escHtml(line) + '</div>').join('');

    // Unimplemented Mechanics & DPS Policy
    $('dps-policy-text').textContent = state.lang === 'zh'
      ? (r.dpsPolicyZh || r.dpsPolicyEn || '')
      : (r.dpsPolicyEn || r.dpsPolicyZh || '');

    const unimpl = r.unimplementedMechanics || [];
    $('val-unimpl-count').textContent = String(unimpl.length);
    const uList = $('unimpl-list');
    if (unimpl.length === 0) {
      uList.innerHTML = '<div style="font-size:11.5px;color:var(--text-muted)">' + escHtml(t('unimplEmpty')) + '</div>';
    } else {
      uList.innerHTML = '';
      for (const item of unimpl) {
        const div = document.createElement('div');
        div.className = 'unimpl-item';
        const nName = state.lang === 'zh' ? (item.nodeNameZh || item.nodeName || item.nodeId) : (item.nodeName || item.nodeNameZh || item.nodeId);
        const stTxt = state.lang === 'zh' ? (item.statZh || item.statEn) : (item.statEn || item.statZh);
        const rsTxt = state.lang === 'zh' ? (item.reasonZh || item.reasonEn) : (item.reasonEn || item.reasonZh);

        const titleSpan = document.createElement('span');
        titleSpan.className = 'unimpl-node';
        titleSpan.textContent = nName + ' (#' + item.nodeId + ')';
        titleSpan.addEventListener('click', () => focusNode(item.nodeId, 0.56));

        const statDiv = document.createElement('div');
        statDiv.className = 'unimpl-stat';
        statDiv.textContent = stTxt;

        const rsnDiv = document.createElement('div');
        rsnDiv.className = 'unimpl-reason';
        rsnDiv.textContent = rsTxt;

        div.appendChild(titleSpan);
        div.appendChild(statDiv);
        div.appendChild(rsnDiv);
        uList.appendChild(div);
      }
    }
  }

  function renderCompareSection() {
    const snap = state.snapshotA;
    $('btn-compare-a').disabled = !snap;
    $('btn-clear-snap-a').disabled = !snap;
    if (snap) {
      const sName = state.lang === 'zh' ? (snap.nameZh || snap.name) : (snap.name || snap.nameZh);
      $('lbl-snap-status').textContent = t('snapSaved') + ': ' + sName + ' (' + (snap.allocatedNodeIds || []).length + ')';
    } else {
      $('lbl-snap-status').textContent = t('noSnapA');
    }

    const box = $('compare-result');
    const c = state.comparison;
    if (!c) {
      box.innerHTML = '';
      return;
    }

    const deltas = state.compareLayer === 'set1'
      ? (c.set1StatDeltas || [])
      : state.compareLayer === 'set2'
        ? (c.set2StatDeltas || [])
        : (c.mainStatDeltas || []);

    let html = '<div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:6px;flex-wrap:wrap;gap:6px">'
      + '<div style="font-size:11.5px;color:var(--text-muted)">'
      + escHtml(t('ptNormal')) + ': <b style="color:var(--text)">' + c.pointsA.totalNormalBudgetUsed + ' → ' + c.pointsB.totalNormalBudgetUsed + '</b>'
      + ' · ' + escHtml(t('ptAsc')) + ': <b style="color:var(--purple)">' + c.pointsA.ascendancyUsed + ' → ' + c.pointsB.ascendancyUsed + '</b>'
      + '</div>'
      + '<div class="seg-group">'
      + '<button class="seg-btn' + (state.compareLayer === 'main' ? ' active-main' : '') + '" data-cmp-layer="main">' + escHtml(t('layerMain')) + '</button>'
      + '<button class="seg-btn' + (state.compareLayer === 'set1' ? ' active-set1' : '') + '" data-cmp-layer="set1">' + escHtml(t('layerSet1')) + '</button>'
      + '<button class="seg-btn' + (state.compareLayer === 'set2' ? ' active-set2' : '') + '" data-cmp-layer="set2">' + escHtml(t('layerSet2')) + '</button>'
      + '</div></div>';

    const addedCount = (c.addedMainNodeIds || []).length + (c.addedSet1NodeIds || []).length + (c.addedSet2NodeIds || []).length;
    const removedCount = (c.removedMainNodeIds || []).length + (c.removedSet1NodeIds || []).length + (c.removedSet2NodeIds || []).length;
    html += '<div style="display:flex;gap:8px;font-size:11.5px;margin-bottom:6px">'
      + '<span class="badge badge-ok">+' + addedCount + ' ' + escHtml(t('diffAdded')) + '</span>'
      + '<span class="badge badge-err">-' + removedCount + ' ' + escHtml(t('diffRemoved')) + '</span>'
      + '</div>';

    if (deltas.length === 0) {
      html += '<div style="font-size:11.5px;color:var(--text-dim)">' + escHtml(t('diffNoDelta')) + '</div>';
    } else {
      html += '<div style="max-height:210px;overflow-y:auto"><table class="diff-table"><thead><tr>'
        + '<th>' + escHtml(t('diffMetric')) + '</th><th style="text-align:right">A</th><th style="text-align:right">B</th><th style="text-align:right">Δ</th>'
        + '</tr></thead><tbody>';
      for (const d of deltas) {
        const lbl = state.lang === 'zh' ? (d.labelZh || d.labelEn || d.key) : (d.labelEn || d.labelZh || d.key);
        const cls = d.delta > 0 ? 'delta-pos' : d.delta < 0 ? 'delta-neg' : '';
        html += '<tr><td>' + escHtml(lbl) + '</td>'
          + '<td class="num">' + escHtml(String(Number(d.valueA.toFixed(2)))) + escHtml(d.unit || '') + '</td>'
          + '<td class="num">' + escHtml(String(Number(d.valueB.toFixed(2)))) + escHtml(d.unit || '') + '</td>'
          + '<td class="num ' + cls + '" style="font-weight:700">' + escHtml(formatStatValue(d.delta, d.unit)) + '</td></tr>';
      }
      html += '</tbody></table></div>';
    }

    box.innerHTML = html;
    box.querySelectorAll('[data-cmp-layer]').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.compareLayer = btn.getAttribute('data-cmp-layer');
        renderCompareSection();
      });
    });
  }

  function renderPlanSection() {
    $('lbl-plan-count').textContent = state.planCandidateIds.length + ' ' + t('planTargets');
    $('btn-run-plan').disabled = state.planCandidateIds.length === 0;
    $('btn-plan-clear-all').disabled = state.planCandidateIds.length === 0;

    const hasPlanPath = !!(state.planReport && state.planReport.combinedOrderedNodesToAllocate && state.planReport.combinedOrderedNodesToAllocate.length > 0);
    $('btn-plan-toggle-preview').disabled = !hasPlanPath;
    $('btn-plan-toggle-preview').textContent = state.planPreviewActive ? t('hidePreview') : t('previewCanvas');
    $('btn-plan-apply').disabled = !hasPlanPath;

    const chips = $('plan-candidates-chips');
    chips.innerHTML = '';
    for (const id of state.planCandidateIds) {
      const n = state.nodesById.get(id);
      const chip = document.createElement('span');
      chip.className = 'chip';
      const lbl = document.createElement('span');
      lbl.textContent = nodeDisplayName(n) || id;
      lbl.addEventListener('click', () => focusNode(id, 0.52));
      const rm = document.createElement('button');
      rm.className = 'chip-rm';
      rm.textContent = '×';
      rm.addEventListener('click', (e) => { e.stopPropagation(); removeCandidateFromPlan(id); });
      chip.appendChild(lbl);
      chip.appendChild(rm);
      chips.appendChild(chip);
    }

    const resBox = $('plan-result');
    if (!state.planReport) {
      resBox.innerHTML = '';
      return;
    }

    const pr = state.planReport;
    resBox.innerHTML = '';

    const summary = document.createElement('div');
    summary.style.cssText = 'padding:6px 8px;border-radius:6px;background:rgba(129,140,248,0.14);border:1px solid rgba(129,140,248,0.45);color:#c7d2fe;font-size:11.5px;font-weight:600;margin-bottom:6px';
    summary.textContent = t('planCombined', {
      pts: pr.combinedTotalPointCost,
      nodes: (pr.combinedOrderedNodesToAllocate || []).length
    });
    resBox.appendChild(summary);

    const list = document.createElement('div');
    list.style.cssText = 'display:flex;flex-direction:column;gap:4px;max-height:200px;overflow-y:auto';
    for (const item of (pr.individualCandidates || [])) {
      const row = document.createElement('div');
      row.className = 'plan-row';
      const nameSpan = document.createElement('span');
      nameSpan.style.cssText = 'cursor:pointer;color:var(--text);font-weight:600';
      nameSpan.textContent = (state.lang === 'zh' ? (item.nameZh || item.name) : (item.name || item.nameZh)) + ' (#' + item.nodeId + ')';
      nameSpan.addEventListener('click', () => focusNode(item.nodeId, 0.52));

      const right = document.createElement('span');
      if (item.alreadyAllocated) {
        right.className = 'badge badge-main';
        right.textContent = t('planAlready');
      } else if (item.reachable) {
        right.className = 'badge badge-ok';
        right.textContent = t('planCostPts', { n: item.pointCost });
      } else {
        right.className = 'badge badge-err';
        right.textContent = t('planUnreachable');
        right.title = state.lang === 'zh' ? (item.reasonZh || item.reason || '') : (item.reason || '');
      }
      row.appendChild(nameSpan);
      row.appendChild(right);
      list.appendChild(row);
    }
    resBox.appendChild(list);
  }

  function renderTreeMeta() {
    const kv = $('tree-meta-kv');
    const v = state.tree && state.tree.version;
    if (!v) { kv.innerHTML = ''; return; }
    const rows = [
      [t('metaVer'), v.version || state.currentVersion],
      [t('metaSrc'), v.source || 'Offline Embedded'],
      [t('metaCommit'), v.commit || '-'],
      [t('metaDate'), v.releasedAt || '-'],
      [t('metaLic'), v.licenseNotice || 'MIT / Offline Original Vector Renderer']
    ];
    kv.innerHTML = rows.map(([k, val]) => '<div class="meta-k">' + escHtml(k) + '</div><div class="meta-v">' + escHtml(val) + '</div>').join('');
  }

  function applyLanguage() {
    document.documentElement.lang = state.lang === 'zh' ? 'zh-CN' : 'en';
    document.title = state.lang === 'zh' ? 'POE2 天赋树模拟器 | Passive Skill Tree' : 'POE2 Passive Skill Tree Simulator';
    $('ui-brand').textContent = t('brand');
    $('btn-layer-main').textContent = t('layerMain');
    $('btn-layer-set1').textContent = t('layerSet1');
    $('btn-layer-set2').textContent = t('layerSet2');
    $('inp-search').placeholder = t('searchPlaceholder');
    $('btn-search-next').textContent = t('next');
    $('btn-preset-deadeye').textContent = t('presetDeadeye');
    $('btn-undo').textContent = t('undo');
    $('btn-redo').textContent = t('redo');
    $('btn-reset').textContent = t('reset');
    $('btn-cam-fit').textContent = t('camFit');
    $('btn-cam-class').textContent = t('camClass');
    $('btn-cam-asc').textContent = t('camAsc');
    $('btn-lang').textContent = t('langBtn');
    $('hud-vis-label').textContent = t('visNodes');
    $('leg-main').textContent = t('legMain');
    $('leg-asc').textContent = t('legAsc');
    $('leg-set1').textContent = t('legSet1');
    $('leg-set2').textContent = t('legSet2');
    $('leg-path').textContent = t('legPath');
    $('leg-hint').textContent = t('legHint');
    $('tab-btn-stats').textContent = t('tabStats');
    $('tab-btn-plan').textContent = t('tabPlan');
    $('tab-btn-io').textContent = t('tabIo');
    $('lbl-points-title').textContent = t('pointsTitle');
    $('lbl-pt-normal').textContent = t('ptNormal');
    $('lbl-pt-asc').textContent = t('ptAsc');
    $('lbl-pt-set1').textContent = t('ptSet1');
    $('lbl-pt-set2').textContent = t('ptSet2');
    $('lbl-stats-title').textContent = t('statsTitle');
    $('btn-sl-main').textContent = t('layerMain');
    $('btn-sl-set1').textContent = t('legSet1');
    $('btn-sl-set2').textContent = t('legSet2');
    $('lbl-str').textContent = t('strLbl');
    $('lbl-dex').textContent = t('dexLbl');
    $('lbl-int').textContent = t('intLbl');
    $('lbl-unimpl-title').textContent = t('unimplTitle');
    $('lbl-cmp-title').textContent = t('cmpTitle');
    $('btn-save-snap-a').textContent = t('saveSnapA');
    $('btn-compare-a').textContent = t('compareA');
    $('btn-clear-snap-a').textContent = t('clear');
    $('lbl-plan-title').textContent = t('planTitle');
    $('inp-plan-search').placeholder = t('planPlaceholder');
    $('btn-run-plan').textContent = t('runPlan');
    $('btn-plan-apply').textContent = t('applyPlan');
    $('btn-plan-clear-all').textContent = t('clearAll');
    $('lbl-build-name').textContent = t('buildName');
    $('lbl-export-title').textContent = t('exportTitle');
    $('btn-do-export').textContent = t('doExport');
    $('btn-copy-code').textContent = t('copyCode');
    $('btn-copy-json').textContent = t('copyJson');
    $('btn-dl-json').textContent = t('dlJson');
    $('lbl-share-code').textContent = t('shareCodeLbl');
    $('lbl-export-json').textContent = t('exportJsonLbl');
    $('lbl-import-title').textContent = t('importTitle');
    $('txt-import').placeholder = t('importPlaceholder');
    $('btn-do-import').textContent = t('doImport');
    $('btn-clear-import').textContent = t('clear');
    $('lbl-meta-title').textContent = t('metaTitle');

    syncHeaderControls();
    renderInspector();
    updatePlanBanner();
    if (state.orphanTargetId && state.orphanNodeIds.length > 0) {
      showOrphanWarning(state.orphanTargetId, state.orphanNodeIds);
    }
    if (state.searchQuery) runSearch(state.searchQuery, false);
  }

  // ==================== Canvas Pointer & Wheel Interaction ====================
  function setupCanvasInput() {
    const wrap = $('canvas-wrap');
    const canvas = app.canvas;

    let isPointerDown = false;
    let isDragging = false;
    let downButton = 0;
    let downX = 0, downY = 0;
    let lastX = 0, lastY = 0;

    canvas.addEventListener('contextmenu', (e) => e.preventDefault());

    canvas.addEventListener('pointerdown', (e) => {
      if (e.button !== 0 && e.button !== 1 && e.button !== 2) return;
      closeChoicePopover();
      $('search-dropdown').classList.remove('open');
      $('plan-dropdown').classList.remove('open');

      isPointerDown = true;
      isDragging = false;
      downButton = e.button;
      downX = lastX = e.clientX;
      downY = lastY = e.clientY;
      state.camera.anim = null;
      if (e.button === 0 || e.button === 1) {
        try { canvas.setPointerCapture(e.pointerId); } catch (_) {}
      }
    });

    canvas.addEventListener('pointermove', (e) => {
      const rect = canvas.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;

      if (isPointerDown && (downButton === 0 || downButton === 1)) {
        const dx = e.clientX - lastX;
        const dy = e.clientY - lastY;
        const dist = Math.hypot(e.clientX - downX, e.clientY - downY);
        if (dist > 5) {
          isDragging = true;
          wrap.classList.add('dragging');
          wrap.classList.remove('hover-node');
          showTooltip(null);
        }
        if (isDragging) {
          state.camera.x -= dx / state.camera.scale;
          state.camera.y -= dy / state.camera.scale;
          applyCameraTransform();
          lastX = e.clientX;
          lastY = e.clientY;
          return;
        }
      }

      const wpt = screenToWorld(sx, sy);
      const hit = hitTestNode(wpt.x, wpt.y);
      const nextId = hit ? hit.id : null;

      if (nextId !== state.hoveredNodeId) {
        state.hoveredNodeId = nextId;
        state.hoverPreview = nextId ? computeHoverPath(nextId) : null;
        renderOverlayEdgesAndHighlights();
      }

      if (hit) {
        wrap.classList.add('hover-node');
        showTooltip(hit, e.clientX, e.clientY);
      } else {
        wrap.classList.remove('hover-node');
        showTooltip(null);
      }
    });

    canvas.addEventListener('pointerup', async (e) => {
      if (!isPointerDown) return;
      const wasDrag = isDragging;
      const btn = downButton;
      isPointerDown = false;
      isDragging = false;
      wrap.classList.remove('dragging');
      try { canvas.releasePointerCapture(e.pointerId); } catch (_) {}

      if (wasDrag) return;

      const rect = canvas.getBoundingClientRect();
      const wpt = screenToWorld(e.clientX - rect.left, e.clientY - rect.top);
      const hit = hitTestNode(wpt.x, wpt.y);
      if (!hit) return;

      const layerSt = getNodeLayerState(hit.id);

      if (btn === 0) {
        if (layerSt !== 'unallocated') {
          if (hit.isGenericAttribute || (hit.isMultipleChoiceVariant && hit.variantEffects && hit.variantEffects.length > 0)) {
            openChoicePopover(hit, e.clientX, e.clientY);
            return;
          }
          // Clicking an allocated node in opposite weapon set can promote if applicable
          if ((state.activeLayer === 'WeaponSet1' && layerSt === 'set2') || (state.activeLayer === 'WeaponSet2' && layerSt === 'set1')) {
            await allocateNode(hit.id);
          }
          return;
        }
        await allocateNode(hit.id);
        if (state.hoveredNodeId === hit.id) {
          state.hoverPreview = computeHoverPath(hit.id);
          showTooltip(hit, e.clientX, e.clientY);
        }
      } else if (btn === 2) {
        if (layerSt !== 'unallocated') {
          await deallocateNode(hit.id, e.shiftKey);
          if (state.hoveredNodeId === hit.id) {
            state.hoverPreview = computeHoverPath(hit.id);
            showTooltip(hit, e.clientX, e.clientY);
          }
        }
      }
    });

    canvas.addEventListener('pointerleave', () => {
      if (!isPointerDown) {
        state.hoveredNodeId = null;
        state.hoverPreview = null;
        wrap.classList.remove('hover-node');
        showTooltip(null);
        renderOverlayEdgesAndHighlights();
      }
    });

    canvas.addEventListener('wheel', (e) => {
      e.preventDefault();
      state.camera.anim = null;
      const rect = canvas.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      const before = screenToWorld(sx, sy);

      const factor = e.deltaY < 0 ? 1.16 : 1 / 1.16;
      const nextScale = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, state.camera.scale * factor));
      state.camera.scale = nextScale;

      const w = app.renderer.width / app.renderer.resolution;
      const h = app.renderer.height / app.renderer.resolution;
      // Keep world point under cursor stationary
      state.camera.x = before.x - (sx - w * 0.5) / nextScale;
      state.camera.y = before.y - (sy - h * 0.5) / nextScale;
      applyCameraTransform();
    }, { passive: false });
  }

  // ==================== Tree Loading & Initialization ====================
  async function loadTreeVersion(version) {
    const mask = $('loading-mask');
    $('loading-text').textContent = t('loadingData');
    mask.classList.remove('hidden');

    const data = await apiGet('/api/tree/data?version=' + encodeURIComponent(version));
    state.currentVersion = (data.version && data.version.version) || version;
    state.tree = data;

    state.nodesList = [];
    state.nodesById.clear();
    state.spatialGrid.clear();
    state.edgesByPair.clear();
    state.classesByIndex.clear();
    state.ascById.clear();

    let minX = Number.isFinite(data.minX) ? data.minX : Infinity;
    let maxX = Number.isFinite(data.maxX) ? data.maxX : -Infinity;
    let minY = Number.isFinite(data.minY) ? data.minY : Infinity;
    let maxY = Number.isFinite(data.maxY) ? data.maxY : -Infinity;

    for (const rawNode of (data.nodes || [])) {
      if (!rawNode || rawNode.kind === 'Root') continue;
      const n = rawNode;
      if (n.isClassStart == null) {
        n.isClassStart = n.kind === 'ClassStart' || (Array.isArray(n.classStartIndices) && n.classStartIndices.length > 0);
      }
      const idx = state.nodesList.length;
      state.nodesList.push(n);
      state.nodesById.set(n.id, n);

      const cx = Math.floor(n.x / CELL);
      const cy = Math.floor(n.y / CELL);
      const key = cx + ',' + cy;
      let bucket = state.spatialGrid.get(key);
      if (!bucket) { bucket = []; state.spatialGrid.set(key, bucket); }
      bucket.push(idx);

      if (n.x < minX) minX = n.x;
      if (n.x > maxX) maxX = n.x;
      if (n.y < minY) minY = n.y;
      if (n.y > maxY) maxY = n.y;
    }

    state.tree.minX = minX;
    state.tree.maxX = maxX;
    state.tree.minY = minY;
    state.tree.maxY = maxY;

    for (const c of (data.connections || [])) {
      if (c.isBridge ?? c.isClassToAscendancyBridge) continue;
      state.edgesByPair.set(pairKey(c.fromId, c.toId), c);
    }

    for (const cls of (data.classes || [])) {
      state.classesByIndex.set(cls.index, cls);
      for (const asc of (cls.ascendancies || [])) {
        state.ascById.set(asc.id, asc);
      }
    }
    const ascList = Array.isArray(data.ascendancies)
      ? data.ascendancies
      : Object.values(data.ascendancies || {});
    for (const asc of ascList) {
      if (asc && asc.id && !state.ascById.has(asc.id)) state.ascById.set(asc.id, asc);
    }

    state.telemetry.totalNodes = state.nodesList.length;
    state.telemetry.totalEdges = (data.connections || []).length;

    // Initialize default Ranger build (classIndex 2) and evaluate
    const initialBuild = makeFreshClassBuild(2, null);
    const report = await evaluateCurrentBuild(initialBuild);

    state.build = initialBuild;
    state.report = report;
    state.undoStack = [];
    state.redoStack = [];
    state.snapshotA = null;
    state.comparison = null;
    state.planCandidateIds = [];
    state.planReport = null;
    state.planPreviewActive = false;

    renderBackdrop();
    renderBaseEdges();
    rebuildAllNodeSprites();
    renderActiveEdges();
    renderOverlayEdgesAndHighlights();
    syncHeaderControls();
    renderInspector();
    updateUndoRedoButtons();
    fitAll(true);

    mask.classList.add('hidden');
  }

  async function initPixiApp() {
    const wrap = $('canvas-wrap');
    app = new PIXI.Application();
    const opts = {
      resizeTo: wrap,
      backgroundColor: 0x0b0d12,
      antialias: true,
      preference: 'webgl',
      failIfMajorPerformanceCaveat: false,
      resolution: Math.min(window.devicePixelRatio || 1, 2),
      autoDensity: true
    };
    await app.init(opts);
    wrap.appendChild(app.canvas);

    const rName = (app.renderer && app.renderer.name)
      || (app.renderer && app.renderer.type === 2 ? 'webgpu' : app.renderer && app.renderer.type === 1 ? 'webgl' : 'webgl');
    state.telemetry.rendererType = String(rName).toLowerCase();
    $('hud-renderer').textContent = state.telemetry.rendererType.toUpperCase();

    worldContainer = new PIXI.Container();
    backdropLayer = new PIXI.Graphics();
    baseEdgesLayer = new PIXI.Graphics();
    activeEdgesLayer = new PIXI.Graphics();
    overlayEdgesLayer = new PIXI.Graphics();
    nodesLayer = new PIXI.Container();
    highlightLayer = new PIXI.Container();

    worldContainer.addChild(backdropLayer);
    worldContainer.addChild(baseEdgesLayer);
    worldContainer.addChild(activeEdgesLayer);
    worldContainer.addChild(overlayEdgesLayer);
    worldContainer.addChild(nodesLayer);
    worldContainer.addChild(highlightLayer);
    app.stage.addChild(worldContainer);

    buildTextureAtlas();
    setupCanvasInput();

    // Smooth camera interpolation + FPS sampling ticker
    app.ticker.add(() => {
      fpsFrameCount++;
      const now = performance.now();
      if (now - fpsLastSample >= 500) {
        const fps = Math.round((fpsFrameCount * 1000) / (now - fpsLastSample));
        state.telemetry.fps = fps;
        $('hud-fps').textContent = String(fps);
        fpsFrameCount = 0;
        fpsLastSample = now;
      }

      if (state.camera.anim) {
        const a = state.camera.anim;
        const p = Math.min(1, (now - a.startTime) / a.duration);
        const ease = 1 - Math.pow(1 - p, 3);
        state.camera.x = a.fromX + (a.toX - a.fromX) * ease;
        state.camera.y = a.fromY + (a.toY - a.fromY) * ease;
        state.camera.scale = a.fromScale + (a.toScale - a.fromScale) * ease;
        applyCameraTransform();
        if (p >= 1) state.camera.anim = null;
      }
    });

    const ro = new ResizeObserver(() => {
      if (app && app.renderer) {
        app.resize();
        applyCameraTransform();
      }
    });
    ro.observe(wrap);
  }

  // ==================== Wire DOM Event Listeners ====================
  function wireControls() {
    $('sel-version').addEventListener('change', (e) => loadTreeVersion(e.target.value));
    $('sel-class').addEventListener('change', (e) => switchClass(Number(e.target.value)));
    $('sel-ascendancy').addEventListener('change', (e) => switchAscendancy(e.target.value || null));

    // Allocation layer toggle
    $('layer-group').querySelectorAll('[data-layer]').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.activeLayer = btn.getAttribute('data-layer');
        syncHeaderControls();
        if (state.hoveredNodeId) {
          state.hoverPreview = computeHoverPath(state.hoveredNodeId);
          renderOverlayEdgesAndHighlights();
        }
      });
    });

    // Search
    let searchTimer = null;
    $('inp-search').addEventListener('input', (e) => {
      if (searchTimer) clearTimeout(searchTimer);
      searchTimer = setTimeout(() => runSearch(e.target.value, true), 110);
    });
    $('inp-search').addEventListener('keydown', (e) => {
      if (e.key === 'Enter') nextSearchMatch();
      if (e.key === 'Escape') { $('search-dropdown').classList.remove('open'); }
    });
    $('btn-search-next').addEventListener('click', () => nextSearchMatch());
    $('btn-search-clear').addEventListener('click', () => {
      $('inp-search').value = '';
      runSearch('', false);
    });

    // Top bar actions
    $('btn-preset-deadeye').addEventListener('click', () => loadDeadeyePreset());
    $('btn-undo').addEventListener('click', () => undo());
    $('btn-redo').addEventListener('click', () => redo());
    $('btn-reset').addEventListener('click', () => resetBuild());
    $('btn-cam-fit').addEventListener('click', () => fitAll());
    $('btn-cam-class').addEventListener('click', () => focusClass());
    $('btn-cam-asc').addEventListener('click', () => focusAscendancy());
    $('btn-lang').addEventListener('click', () => {
      state.lang = state.lang === 'zh' ? 'en' : 'zh';
      applyLanguage();
    });

    // Zoom buttons
    $('btn-zoom-in').addEventListener('click', () => animateCameraTo(state.camera.x, state.camera.y, state.camera.scale * 1.35, 180));
    $('btn-zoom-out').addEventListener('click', () => animateCameraTo(state.camera.x, state.camera.y, state.camera.scale / 1.35, 180));

    // Orphan banner
    $('btn-orphan-cascade').addEventListener('click', async () => {
      const targetId = state.orphanTargetId;
      clearOrphanWarning();
      if (targetId) await deallocateNode(targetId, true);
    });
    $('btn-orphan-dismiss').addEventListener('click', () => clearOrphanWarning());

    // Plan banner
    $('btn-plan-banner-apply').addEventListener('click', () => applyPlannedPath());
    $('btn-plan-banner-clear').addEventListener('click', () => {
      state.planPreviewActive = false;
      updatePlanBanner();
      renderPlanSection();
      renderOverlayEdgesAndHighlights();
    });

    // Popover close
    $('pop-close').addEventListener('click', () => closeChoicePopover());

    // Sidebar tabs
    document.querySelectorAll('.tab-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        const target = btn.getAttribute('data-tab');
        document.querySelectorAll('.tab-btn').forEach((b) => b.classList.toggle('active', b === btn));
        document.querySelectorAll('.tab-body').forEach((p) => p.classList.toggle('active', p.id === 'tab-' + target));
      });
    });

    // Stats layer sub-toggle
    $('stats-layer-group').querySelectorAll('[data-stat-layer]').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.statsLayer = btn.getAttribute('data-stat-layer');
        renderStatsTab();
      });
    });

    // Compare buttons
    $('btn-save-snap-a').addEventListener('click', () => saveSnapshotA());
    $('btn-compare-a').addEventListener('click', () => runCompareWithA());
    $('btn-clear-snap-a').addEventListener('click', () => {
      state.snapshotA = null;
      state.comparison = null;
      renderCompareSection();
    });

    // Plan search picker
    const planInput = $('inp-plan-search');
    const planDd = $('plan-dropdown');
    let planTimer = null;
    planInput.addEventListener('input', () => {
      if (planTimer) clearTimeout(planTimer);
      planTimer = setTimeout(() => {
        const q = planInput.value.trim().toLowerCase();
        if (!q) { planDd.classList.remove('open'); planDd.innerHTML = ''; return; }
        const matches = [];
        for (const n of state.nodesList) {
          const ne = (n.name || '').toLowerCase();
          const nz = (n.nameZh || '').toLowerCase();
          if (ne.includes(q) || nz.includes(q) || n.id === q) matches.push(n);
        }
        const rank = (n) => n.isKeystone ? 0 : (n.isNotable || n.kind === 'AscendancyNotable') ? 1 : 2;
        matches.sort((a, b) => rank(a) - rank(b));
        planDd.innerHTML = '';
        for (const n of matches.slice(0, 20)) {
          const row = document.createElement('div');
          row.className = 'search-item';
          row.innerHTML = '<div><div class="search-item-title">' + escHtml(nodeDisplayName(n)) + '</div>'
            + '<div class="search-item-sub">' + escHtml(kindLabel(n.kind)) + ' · #' + escHtml(n.id) + '</div></div>';
          row.addEventListener('click', () => {
            addCandidateToPlan(n.id);
            planInput.value = '';
            planDd.classList.remove('open');
          });
          planDd.appendChild(row);
        }
        planDd.classList.toggle('open', matches.length > 0);
      }, 90);
    });

    $('btn-run-plan').addEventListener('click', () => runCandidatePlan());
    $('btn-plan-toggle-preview').addEventListener('click', () => {
      state.planPreviewActive = !state.planPreviewActive;
      updatePlanBanner();
      renderPlanSection();
      renderOverlayEdgesAndHighlights();
    });
    $('btn-plan-apply').addEventListener('click', () => applyPlannedPath());
    $('btn-plan-clear-all').addEventListener('click', () => {
      state.planCandidateIds = [];
      state.planReport = null;
      state.planPreviewActive = false;
      updatePlanBanner();
      renderPlanSection();
      renderOverlayEdgesAndHighlights();
    });

    // Import / Export
    $('inp-build-name').addEventListener('input', (e) => {
      if (!state.build) return;
      const v = e.target.value;
      if (state.lang === 'zh') state.build.nameZh = v;
      else state.build.name = v;
    });
    $('btn-do-export').addEventListener('click', () => exportCurrentBuild());
    $('btn-copy-code').addEventListener('click', () => copyText($('txt-export-code').value));
    $('btn-copy-json').addEventListener('click', () => copyText($('txt-export-json').value));
    $('btn-dl-json').addEventListener('click', () => downloadJson($('txt-export-json').value));
    $('btn-do-import').addEventListener('click', () => importBuildData());
    $('btn-clear-import').addEventListener('click', () => { $('txt-import').value = ''; $('import-status').textContent = ''; });

    // Global keyboard shortcuts
    window.addEventListener('keydown', (e) => {
      const tag = document.activeElement && document.activeElement.tagName;
      const inField = tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT';
      if (e.key === 'Escape') {
        closeChoicePopover();
        $('search-dropdown').classList.remove('open');
        $('plan-dropdown').classList.remove('open');
        return;
      }
      if (inField) return;
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z') {
        e.preventDefault();
        if (e.shiftKey) redo(); else undo();
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'y') {
        e.preventDefault();
        redo();
      }
    });

    document.addEventListener('click', (e) => {
      if (!e.target.closest('.search-wrap')) $('search-dropdown').classList.remove('open');
      if (!e.target.closest('.plan-search-wrap')) $('plan-dropdown').classList.remove('open');
      if (!e.target.closest('#choice-popover') && !e.target.closest('#canvas-wrap')) closeChoicePopover();
    });
  }

  // ==================== Verification & Automation Hook ====================
  window.__POE2_TREE__ = {
    getState() {
      return {
        ready: state.ready,
        version: state.currentVersion,
        lang: state.lang,
        layer: state.activeLayer,
        build: cloneBuild(state.build),
        report: state.report,
        totalNodes: state.nodesList.length,
        totalConnections: state.telemetry.totalEdges,
        searchQuery: state.searchQuery,
        searchMatchIds: state.searchMatchIds.slice(),
        comparison: state.comparison,
        planCandidateIds: state.planCandidateIds.slice(),
        planReport: state.planReport,
        orphanTargetId: state.orphanTargetId,
        orphanNodeIds: state.orphanNodeIds.slice(),
        hasSnapshotA: !!state.snapshotA
      };
    },
    getTelemetry() {
      return {
        rendererType: state.telemetry.rendererType,
        fps: state.telemetry.fps,
        totalNodes: state.telemetry.totalNodes,
        visibleNodes: state.telemetry.visibleNodes,
        visibleCells: state.telemetry.visibleCells,
        totalEdges: state.telemetry.totalEdges,
        zoom: state.camera.scale,
        cameraX: state.camera.x,
        cameraY: state.camera.y,
        textureCount: state.telemetry.textureCount
      };
    },
    focusNode(id, zoom = 0.52, instant = true) {
      return focusNode(id, zoom, instant);
    },
    fitAll(instant = true) {
      fitAll(instant);
    },
    focusClass(instant = true) {
      focusClass(instant);
    },
    focusAscendancy(instant = true) {
      focusAscendancy(instant);
    },
    getNodeScreenPos(id) {
      const n = state.nodesById.get(String(id));
      if (!n || !app) return null;
      const pt = worldToScreen(n.x, n.y);
      const rect = app.canvas.getBoundingClientRect();
      return { x: rect.left + pt.x, y: rect.top + pt.y, localX: pt.x, localY: pt.y, worldX: n.x, worldY: n.y };
    },
    worldToScreen(wx, wy) {
      return worldToScreen(wx, wy);
    },
    loadDeadeyePreset() {
      return loadDeadeyePreset();
    },
    allocateNode(id, layer = null) {
      return allocateNode(id, layer);
    },
    deallocateNode(id, cascade = false) {
      return deallocateNode(id, cascade);
    },
    setAttributeChoice(id, attr) {
      return setAttributeChoice(id, attr);
    },
    setVariantChoice(id, variantIndex) {
      return setVariantChoice(id, variantIndex);
    },
    setClass(classIndex) {
      return switchClass(classIndex);
    },
    setAscendancy(ascId) {
      return switchAscendancy(ascId);
    },
    setLayer(layer) {
      state.activeLayer = layer;
      syncHeaderControls();
    },
    setLang(lang) {
      state.lang = lang === 'en' ? 'en' : 'zh';
      applyLanguage();
    },
    search(q) {
      $('inp-search').value = q || '';
      return runSearch(q || '', false);
    },
    nextSearchMatch() {
      return nextSearchMatch();
    },
    undo() { return undo(); },
    redo() { return redo(); },
    reset() { return resetBuild(); },
    saveSnapshotA() { saveSnapshotA(); },
    compareWithA() { return runCompareWithA(); },
    addCandidateToPlan(id) { addCandidateToPlan(id); },
    runCandidatePlan() { return runCandidatePlan(); },
    exportBuild() { return exportCurrentBuild(); },
    importBuild(data) { $('txt-import').value = data; return importBuildData(); }
  };

  // ==================== Bootstrap ====================
  async function bootstrap() {
    try {
      wireControls();
      applyLanguage();
      await initPixiApp();

      const verResp = await apiGet('/api/tree/versions');
      state.versions = (verResp && verResp.versions) || [];
      const defaultVer = (verResp && verResp.defaultVersion) || (state.versions[0] && state.versions[0].version) || '1.0.0';

      const selVer = $('sel-version');
      selVer.innerHTML = '';
      for (const v of state.versions) {
        const opt = document.createElement('option');
        opt.value = v.version;
        opt.textContent = 'v' + v.version;
        if (v.version === defaultVer) opt.selected = true;
        selVer.appendChild(opt);
      }

      await loadTreeVersion(defaultVer);
      state.ready = true;
    } catch (err) {
      console.error('PassiveTree init failed:', err);
      $('loading-text').textContent = 'Init Error: ' + String(err && err.message ? err.message : err);
    }
  }

  bootstrap();
})();
</script>
</body>
</html>
""";
}
