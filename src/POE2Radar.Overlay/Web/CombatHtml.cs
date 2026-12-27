namespace POE2Radar.Overlay.Web;

public static class CombatHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="zh-CN"><head><meta charset="utf-8"><title>POE2Radar 战斗模块与自定义插件</title>
<style>
*{box-sizing:border-box;margin:0;padding:0}
body{background:#14141d;color:#e4e8f0;font-family:'Microsoft YaHei UI','Segoe UI',sans-serif;padding:16px;max-width:1280px;margin:0 auto}
.top{display:flex;align-items:center;justify-content:space-between;gap:10px;margin-bottom:12px;flex-wrap:wrap}
h1{font-size:19px;color:#ff9e7d}
.nav{display:flex;gap:8px;align-items:center}
.pill{padding:5px 12px;border-radius:6px;background:#232638;border:1px solid #3c4566;color:#cfe2ff;text-decoration:none;font-size:12px;cursor:pointer}
.pill:hover{background:#313954}
.grid{display:grid;grid-template-columns:300px 1fr;gap:12px;align-items:start}
@media(max-width:980px){.grid{grid-template-columns:1fr}}
.card{background:#1d1f2b;border:1px solid #2e3347;border-radius:8px;padding:12px;margin-bottom:12px}
.card h2{font-size:14px;color:#8ec8ff;margin-bottom:8px;display:flex;align-items:center;justify-content:space-between;gap:6px}
.card h3{font-size:12px;color:#ffd08a;margin:10px 0 6px}
.plist-item{padding:8px 10px;border-radius:6px;background:#252838;border-left:3px solid transparent;margin-bottom:6px;cursor:pointer}
.plist-item:hover{background:#2d3247}
.plist-item.active{background:#2c3b55;border-left-color:#ff9e7d}
.plist-name{font-size:13px;font-weight:bold;color:#fff}
.plist-meta{font-size:11px;color:#9aa7bd;margin-top:2px}
.badge{display:inline-block;padding:1px 7px;border-radius:10px;font-size:10px;font-weight:bold;background:#273b2f;color:#8ff5b0;margin-left:4px}
.badge-warn{background:#4d2c2c;color:#ff9b9b}
.form-grid{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:8px}
@media(max-width:760px){.form-grid{grid-template-columns:repeat(2,minmax(0,1fr))}}
.field{display:flex;flex-direction:column;gap:3px}
.field label{font-size:11px;color:#a5b2c7}
.field input,.field select,.field textarea{background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px}
.checks{display:flex;gap:14px;flex-wrap:wrap;margin:8px 0;font-size:12px;color:#dce5f5}
.checks label{display:flex;align-items:center;gap:6px;cursor:pointer}
.row{display:flex;gap:8px;align-items:center;flex-wrap:wrap;margin-top:8px}
.btn{padding:6px 13px;border:none;border-radius:5px;cursor:pointer;font-size:12px;font-weight:bold}
.btn-primary{background:#3461a8;color:#eef6ff}.btn-primary:hover{background:#4375c4}
.btn-ok{background:#22663a;color:#9ff7b9}.btn-ok:hover{background:#2c824a}
.btn-warn{background:#73501c;color:#ffe299}.btn-warn:hover{background:#8c6324}
.btn-del{background:#6b272c;color:#ffa6ad}.btn-del:hover{background:#873239}
.code{width:100%;height:260px;font-family:Consolas,'Cascadia Code',monospace;font-size:12px;line-height:1.45;background:#101119;color:#d6e6ff;border:1px solid #38405a;border-radius:6px;padding:8px;resize:vertical}
.out{background:#101119;border:1px solid #2b3146;border-radius:6px;padding:8px;font-family:Consolas,monospace;font-size:11px;color:#a8e8c8;white-space:pre-wrap;max-height:240px;overflow:auto;margin-top:8px}
.tbl{width:100%;border-collapse:collapse;font-size:12px;margin-top:6px}
.tbl th{text-align:left;padding:5px 8px;background:#141622;color:#8ec8ff}
.tbl td{padding:5px 8px;border-bottom:1px solid #2a2f42}
.toast{font-size:12px;color:#8ff5b0;min-height:18px}
</style>
</head><body>
<div class="top">
  <h1 data-i18n="title">⚔ 战斗模块 · 职业策略 / 自定义插件 / 智能喝药 / 自动配装加点</h1>
  <div class="nav">
    <a class="pill" href="/" data-i18n="nav_home">← 返回控制台</a>
    <a class="pill" href="/passive-tree" target="_blank" data-i18n="nav_tree">🌳 天赋树模拟器</a>
    <a class="pill" href="/modes" target="_blank" data-i18n="nav_modes">🧭 模式与方案</a>
    <button class="pill" id="langBtn" onclick="toggleLang()">EN / 中文</button>
  </div>
</div>

<div class="card" id="effectiveBanner" style="display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;padding:9px 12px">
  <div id="effectiveStatusText" style="font-size:12px;color:#cfe2ff"></div>
  <div style="display:flex;gap:6px;align-items:center">
    <button class="btn btn-primary" id="btnModeManual" onclick="setConfigMode('ManualLocked')" data-i18n="mode_manual">🔒 手动锁定 (ManualLocked)</button>
    <button class="btn btn-warn" id="btnModeAuto" onclick="setConfigMode('AutoRecommend')" data-i18n="mode_auto">🤖 构筑自动推荐 (AutoRecommend)</button>
  </div>
</div>

<div class="grid">
  <div>
    <div class="card">
      <h2><span data-i18n="profiles_hdr">职业战斗策略配置</span><button class="btn btn-primary" onclick="newProfile()" data-i18n="btn_new">+ 新建</button></h2>
      <div id="profileList"></div>
    </div>

    <div class="card">
      <h2><span data-i18n="plugins_hdr">自定义战斗插件 (.plugin.js)</span><button class="btn btn-primary" onclick="newPlugin()" data-i18n="btn_new_plugin">+ 新建插件</button></h2>
      <div id="pluginList"></div>
    </div>
  </div>

  <div>
    <div class="card">
      <h2><span data-i18n="editor_hdr">策略参数编辑（防滚入怪堆 / 走位 / 智能喝药 / 自动构筑）</span><span class="toast" id="statusToast"></span></h2>
      <div class="form-grid">
        <div class="field"><label data-i18n="lbl_id">配置 ID</label><input id="p_id"></div>
        <div class="field"><label data-i18n="lbl_name_zh">中文名称</label><input id="p_nameZh"></div>
        <div class="field"><label data-i18n="lbl_archetype">战斗流派</label>
          <select id="p_archetype">
            <option value="RangedKite">RangedKite (远程风筝)</option>
            <option value="SpellCaster">SpellCaster (元素施法)</option>
            <option value="MeleeBruiser">MeleeBruiser (近战重击)</option>
            <option value="MinionSummoner">MinionSummoner (召唤安全)</option>
            <option value="DotMobility">DotMobility (灵动游击)</option>
            <option value="Custom">Custom (自定义)</option>
          </select>
        </div>
        <div class="field"><label data-i18n="lbl_class">职业</label><input id="p_className"></div>
        <div class="field"><label data-i18n="lbl_build">联动构筑预设 (BuildProfile)</label><input id="p_buildId"></div>
        <div class="field"><label data-i18n="lbl_plugin">挂载自定义插件</label><select id="p_plugin"></select></div>
      </div>

      <h3 data-i18n="sec_range">1. 远程安全距离与防滚入怪堆策略</h3>
      <div class="form-grid">
        <div class="field"><label>最小安全距离 (MinRange)</label><input type="number" id="r_min" step="1"></div>
        <div class="field"><label>理想输出区间下限 (IdealMin)</label><input type="number" id="r_idealMin" step="1"></div>
        <div class="field"><label>理想输出区间上限 (IdealMax)</label><input type="number" id="r_idealMax" step="1"></div>
        <div class="field"><label>最大射程 (MaxRange)</label><input type="number" id="r_max" step="1"></div>
        <div class="field"><label>落点距怪最小间距 (LandingClear)</label><input type="number" id="r_landClear" step="0.5"></div>
        <div class="field"><label>落点允许贴身怪数 (MaxEnemies)</label><input type="number" id="r_maxMob" step="1"></div>
      </div>
      <div class="checks">
        <label><input type="checkbox" id="r_forbidRoll"> <span data-i18n="chk_forbid_roll">严禁翻滚/走位落入怪堆 (ForbidRollIntoMonsters)</span></label>
        <label><input type="checkbox" id="r_rollOnlyEmerg"> <span data-i18n="chk_roll_emerg">仅紧急低血或地面预警才用翻滚（常规走位拉扯）</span></label>
        <label><input type="checkbox" id="e_walkFirst"> <span data-i18n="chk_walk_first">可安全走位脱离时保留翻滚冷却</span></label>
      </div>

      <h3 data-i18n="sec_flask">2. 智能喝药（防回血中连喝 / 爆发掉血响应 / 城内禁喝）</h3>
      <div class="form-grid">
        <div class="field"><label>红瓶键位</label><input id="f_lifeKey"></div>
        <div class="field"><label>紧急血线 (%)</label><input type="number" id="f_lifeEmerg"></div>
        <div class="field"><label>战斗血线 (%)</label><input type="number" id="f_lifeCombat"></div>
        <div class="field"><label>突发掉血阈值 (%)</label><input type="number" id="f_burst"></div>
        <div class="field"><label>红瓶回血防重窗 (ms)</label><input type="number" id="f_lifeWin"></div>
        <div class="field"><label>蓝瓶键位 / 阈值(%)</label><div style="display:flex;gap:4px"><input id="f_manaKey" style="width:45%"><input type="number" id="f_manaPct" style="width:55%"></div></div>
      </div>
      <div class="checks">
        <label><input type="checkbox" id="f_enabled"> 启用智能喝药</label>
        <label><input type="checkbox" id="f_combatOnly"> 仅战斗中喝药（城镇/脱战不浪费药瓶充能）</label>
      </div>

      <h3 data-i18n="sec_prog">3. 自动配装技能、天赋树与装备升级评估</h3>
      <div class="checks">
        <label><input type="checkbox" id="pr_enabled"> 启用自动成长联动</label>
        <label><input type="checkbox" id="pr_skills"> 升级自动同步技能循环（零耗蓝兜底禁绑 LMB）</label>
        <label><input type="checkbox" id="pr_passives" onchange="syncProgAutoCheck('pr_passives','a_passives')"> 按构筑天赋树顺序自动加点引导</label>
        <label><input type="checkbox" id="pr_equip" onchange="syncProgAutoCheck('pr_equip','a_equip')"> 自动评估候选装备收益（检查属性需求与抗性安全）</label>
        <label><input type="checkbox" id="pr_demoMode"> <span data-i18n="chk_demo_mode">仅演示模式（Demo Mode：使用示例角色与示例背包装备预览）</span></label>
      </div>

      <h3 data-i18n="sec_auto">4. 战斗引擎可选自动化功能（勾选即刻生效）</h3>
      <div class="checks">
        <label><input type="checkbox" id="a_townFullBag" onchange="onAutoOptionChanged()"> <span data-i18n="chk_town_fullbag">满包自动开传送门回城</span></label>
        <label><input type="checkbox" id="a_sellTown" onchange="onAutoOptionChanged()"> <span data-i18n="chk_sell_town">回城自动前往商人卖装</span></label>
        <label><input type="checkbox" id="a_disenchantTown" onchange="onAutoOptionChanged()"> <span data-i18n="chk_disenchant_town">回城优先自动分解蓝/黄装</span></label>
        <label><input type="checkbox" id="a_openChests" onchange="onAutoOptionChanged()"> <span data-i18n="chk_open_chests">自动开启附近安全宝箱</span></label>
      </div>
      <div class="checks">
        <label><input type="checkbox" id="a_passives" onchange="syncProgAutoCheck('a_passives','pr_passives')"> <span data-i18n="chk_auto_passives">自动加天赋树技能点</span></label>
        <label><input type="checkbox" id="a_equip" onchange="syncProgAutoCheck('a_equip','pr_equip')"> <span data-i18n="chk_auto_equip">自动穿戴升级装备</span></label>
        <label><input type="checkbox" id="a_cutGems" onchange="onAutoOptionChanged()"> <span data-i18n="chk_cut_gems">自动切割技能/辅助/精魂宝石并装备绑定</span></label>
        <label><input type="checkbox" id="a_consumables" onchange="onAutoOptionChanged()"> <span data-i18n="chk_consumables">自动使用永久属性任务奖励（宝石花颅骨/专精之书/狼首等）</span></label>
      </div>
      <div class="checks">
        <label><input type="checkbox" id="a_lootEnabled" onchange="onAutoOptionChanged()"> <b data-i18n="chk_auto_loot">启用自动拾取</b></label>
        <label><input type="checkbox" id="a_lootQuest" onchange="onAutoOptionChanged()"> <span data-i18n="chk_loot_quest">任务物品</span></label>
        <label><input type="checkbox" id="a_lootCurrency" onchange="onAutoOptionChanged()"> <span data-i18n="chk_loot_currency">通货</span></label>
        <label><input type="checkbox" id="a_lootGems" onchange="onAutoOptionChanged()"> <span data-i18n="chk_loot_gems">宝石</span></label>
        <label><input type="checkbox" id="a_lootGold" onchange="onAutoOptionChanged()"> <span data-i18n="chk_loot_gold">金币</span></label>
        <label><input type="checkbox" id="a_lootEquip" onchange="onAutoOptionChanged()"> <span data-i18n="chk_loot_equip">装备</span></label>
        <label><input type="checkbox" id="a_lootFlasks" onchange="onAutoOptionChanged()"> <span data-i18n="chk_loot_flasks">药剂/护符</span></label>
      </div>
      <div class="form-grid" style="grid-template-columns:repeat(2,minmax(0,1fr));margin-bottom:6px">
        <div class="field">
          <label data-i18n="lbl_loot_wl">自定义拾取白名单（逗号或换行分隔，命中即强制拾取）</label>
          <textarea id="a_lootWhitelist" rows="2" placeholder="Exalted Orb, Divine Orb, 崇高石, 寶石花顱骨" onchange="onAutoOptionChanged()"></textarea>
        </div>
        <div class="field">
          <label data-i18n="lbl_loot_bl">自定义拾取黑名单（逗号或换行分隔，命中即跳过不捡）</label>
          <textarea id="a_lootBlacklist" rows="2" placeholder="Scroll of Wisdom, 知識卷軸, Iron Ring" onchange="onAutoOptionChanged()"></textarea>
        </div>
      </div>

      <div class="row">
        <button class="btn btn-ok" onclick="saveAndActivate()" data-i18n="btn_save_act">💾 保存并设为当前激活策略</button>
        <button class="btn btn-warn" onclick="runSimPreview()" data-i18n="btn_sim">🧪 离线模拟验证（防滚入怪堆 + 智能省药）</button>
        <button class="btn btn-primary" onclick="runProgressionPlan()" data-i18n="btn_prog">📋 预览技能 / 天赋 / 装备升级方案</button>
        <button class="btn btn-del" onclick="deleteCurrentProfile()" data-i18n="btn_del">删除自定义配置</button>
      </div>
      <div class="out" id="simOutput">点击上方按钮运行离线战术模拟或查看自动配装/天赋方案。</div>
    </div>

    <div class="card">
      <h2><span data-i18n="ops_hdr">⚡ 底层内存直读与原子操作（换装 / 切技能 / 宝石）</span><button class="btn" style="background:#26364d;color:#d6ebff" onclick="loadOpsState()" data-i18n="btn_ops_refresh">刷新内存</button></h2>
      <div class="out" id="opsSummary" style="max-height:70px;margin-bottom:8px">-</div>
      <div class="grid2" style="gap:8px">
        <div class="row" style="margin:0"><select id="op_key" style="width:68px;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px;border-radius:5px"><option>Q</option><option>W</option><option>E</option><option>R</option><option>T</option><option>RMB</option><option>MMB</option></select><input id="op_skill" placeholder="技能名 / EssenceDrainPlayer" style="flex:1;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px"><button class="btn btn-ok" onclick="execMemOp('swap-skill')" data-i18n="btn_op_skill">换技能</button></div>
        <div class="row" style="margin:0"><input id="op_item" placeholder="背包装备名 / 邊緣之盔" style="flex:1;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px"><select id="op_slot" style="width:96px;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px;border-radius:5px"><option value="">Auto</option><option>MainHand</option><option>OffHand</option><option>Helm</option><option>BodyArmour</option><option>Gloves</option><option>Boots</option><option>Belt</option><option>Amulet</option><option>Ring1</option><option>Ring2</option><option>LifeFlask</option><option>ManaFlask</option><option>Charm1</option></select><button class="btn btn-ok" onclick="execMemOp('equip-item')" data-i18n="btn_op_equip">换装备</button></div>
        <div class="row" style="margin:0"><input id="op_gem" placeholder="背包宝石名" style="flex:1;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px"><input id="op_gemTarget" placeholder="辅助目标技能(空=装技能)" style="flex:1;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px"><button class="btn btn-primary" onclick="execMemOp('gem')" data-i18n="btn_op_gem">装宝石</button></div>
        <div class="row" style="margin:0"><input id="op_engrave" placeholder="铭刻目标技能/辅助" style="flex:1;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px"><select id="op_engraveKind" style="width:88px;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px;border-radius:5px"><option value="">Auto</option><option value="Skill">Skill</option><option value="Support">Support</option><option value="Spirit">Spirit</option></select><button class="btn btn-warn" onclick="execMemOp('engrave-gem')" data-i18n="btn_op_engrave">铭刻</button></div>
      </div>
      <div class="out" id="opsOut" style="margin-top:6px;max-height:90px"></div>
    </div>

    <div class="card">
      <h2><span data-i18n="plugin_ed_hdr">自定义战斗插件编辑器 (JS 沙箱热重载)</span><span id="pluginFileLabel" style="font-size:12px;color:#ffd08a"></span></h2>
      <div class="row" style="margin-top:0;margin-bottom:6px">
        <input id="pl_fileName" placeholder="my_ranger.plugin.js" style="width:240px;background:#12131c;border:1px solid #39405a;color:#eef3ff;padding:5px 8px;border-radius:5px;font-size:12px">
        <button class="btn btn-ok" onclick="savePlugin()" data-i18n="btn_save_plugin">保存并校验插件</button>
        <button class="btn btn-warn" onclick="testPlugin()" data-i18n="btn_test_plugin">▶ 沙箱试运行插件</button>
        <button class="btn btn-del" onclick="deletePlugin()" data-i18n="btn_del_plugin">删除插件</button>
      </div>
      <textarea class="code" id="pl_code"></textarea>
      <div class="out" id="pluginOut">选择一个插件查看、编辑或沙箱测试 onDecide(ctx) / onFlask(ctx)。</div>
    </div>
  </div>
</div>

<script>
let lang = localStorage.getItem('poe2_lang') || 'zh';
let profiles = [];
let activeId = '';
let configMeta = { mode: 'AutoRecommend', source: 'DefaultFallback', activePluginName: '', pluginDisabled: false, configVersion: 1, loadDiagnostic: '', effectiveTiming: 'immediate_next_tick' };
let selectedProfile = null;
let plugins = [];
let currentPluginFile = '';

const I18N = {
  zh: {
    title: '⚔ 战斗模块 · 职业策略 / 自定义插件 / 智能喝药 / 自动配装加点',
    nav_home: '← 返回控制台', nav_tree: '🌳 天赋树模拟器', nav_modes: '🧭 模式与方案',
    profiles_hdr: '职业战斗策略配置', plugins_hdr: '自定义战斗插件 (.plugin.js)',
    editor_hdr: '策略参数编辑（防滚入怪堆 / 走位 / 智能喝药 / 自动构筑）',
    btn_new: '+ 新建', btn_new_plugin: '+ 新建插件', btn_save_act: '💾 保存并设为当前激活策略',
    btn_sim: '🧪 离线模拟验证（防滚入怪堆 + 智能省药）', btn_prog: '📋 预览技能 / 天赋 / 装备升级方案',
    btn_del: '删除自定义配置', plugin_ed_hdr: '自定义战斗插件编辑器 (JS 沙箱热重载)',
    btn_save_plugin: '保存并校验插件', btn_test_plugin: '▶ 沙箱试运行插件', btn_del_plugin: '删除插件',
    mode_manual: '🔒 手动锁定 (ManualLocked)', mode_auto: '🤖 构筑自动推荐 (AutoRecommend)',
    chk_demo_mode: '仅演示模式（Demo Mode：显式使用示例角色与背包预览，关闭则仅用真实/导入状态）',
    sec_auto: '4. 战斗引擎可选自动化功能（勾选即刻生效）',
    chk_town_fullbag: '满包自动开传送门回城', chk_sell_town: '回城自动前往商人卖装',
    chk_disenchant_town: '回城优先自动分解蓝/黄装', chk_open_chests: '自动开启附近安全宝箱',
    chk_auto_passives: '自动加天赋树技能点', chk_auto_equip: '自动穿戴升级装备',
    chk_cut_gems: '自动切割技能/辅助/精魂宝石并装备绑定',
    chk_consumables: '自动使用永久属性任务奖励（宝石花颅骨/专精之书/狼首等）',
    chk_auto_loot: '启用自动拾取', chk_loot_quest: '任务物品', chk_loot_currency: '通货',
    chk_loot_gems: '宝石', chk_loot_gold: '金币', chk_loot_equip: '装备', chk_loot_flasks: '药剂/护符',
    lbl_loot_wl: '自定义拾取白名单（逗号或换行分隔，命中即强制拾取）',
    lbl_loot_bl: '自定义拾取黑名单（逗号或换行分隔，命中即跳过不捡）',
    ops_hdr: '⚡ 底层内存直读与原子操作（换装 / 切技能 / 宝石）',
    btn_ops_refresh: '刷新内存', btn_op_skill: '换技能', btn_op_equip: '换装备', btn_op_gem: '装宝石', btn_op_engrave: '铭刻'
  },
  en: {
    title: '⚔ Combat Module · Class Strategies / Custom Plugins / Smart Flask / Auto-Progression',
    nav_home: '← Dashboard', nav_tree: '🌳 Passive Tree', nav_modes: '🧭 Modes & Runs',
    profiles_hdr: 'Class Combat Strategies', plugins_hdr: 'Custom Combat Plugins (.plugin.js)',
    editor_hdr: 'Strategy Editor (Anti-Pack Roll / Kiting / Smart Flask / Auto-Build)',
    btn_new: '+ New', btn_new_plugin: '+ New Plugin', btn_save_act: '💾 Save & Activate Strategy',
    btn_sim: '🧪 Run Offline Tactical & Flask Sim', btn_prog: '📋 Preview Skill / Passive / Gear Plan',
    btn_del: 'Delete Custom', plugin_ed_hdr: 'Custom Combat Plugin Editor (Sandboxed JS)',
    btn_save_plugin: 'Save & Validate', btn_test_plugin: '▶ Test Plugin in Sandbox', btn_del_plugin: 'Delete Plugin',
    mode_manual: '🔒 Manual Lock (ManualLocked)', mode_auto: '🤖 Build Auto-Recommend (AutoRecommend)',
    chk_demo_mode: 'Explicit Demo Mode (use sample gear preview; off = real/imported state only)',
    sec_auto: '4. Combat Engine Optional Automations (Live Next Tick)',
    chk_town_fullbag: 'Auto Town Portal on Full Bag', chk_sell_town: 'Auto Vendor Sell in Town',
    chk_disenchant_town: 'Auto Disenchant Magic/Rare in Town', chk_open_chests: 'Auto Open Nearby Safe Chests',
    chk_auto_passives: 'Auto Allocate Passive Points', chk_auto_equip: 'Auto Equip Gear Upgrades',
    chk_cut_gems: 'Auto Cut & Equip/Bind Skill/Support/Spirit Gems',
    chk_consumables: 'Auto Use Permanent Stat Quest Rewards (Gembloom Skull / Books / etc.)',
    chk_auto_loot: 'Enable Auto Loot', chk_loot_quest: 'Quest Items', chk_loot_currency: 'Currency',
    chk_loot_gems: 'Gems', chk_loot_gold: 'Gold', chk_loot_equip: 'Equipment', chk_loot_flasks: 'Flasks/Charms',
    lbl_loot_wl: 'Loot Whitelist (comma/newline separated, always pick up)',
    lbl_loot_bl: 'Loot Blacklist (comma/newline separated, always skip)',
    ops_hdr: '⚡ Memory-Verified Atomic Ops (Gear / Skills / Gems)',
    btn_ops_refresh: 'Refresh', btn_op_skill: 'Swap Skill', btn_op_equip: 'Equip Gear', btn_op_gem: 'Equip Gem', btn_op_engrave: 'Engrave'
  }
};

function applyLang() {
  const dict = I18N[lang] || I18N.zh;
  document.querySelectorAll('[data-i18n]').forEach(el => {
    const k = el.getAttribute('data-i18n');
    if (dict[k]) el.textContent = dict[k];
  });
}
function toggleLang() {
  lang = lang === 'zh' ? 'en' : 'zh';
  localStorage.setItem('poe2_lang', lang);
  applyLang();
  renderEffectiveBanner();
  renderProfileList();
}
function toast(msg) {
  const el = document.getElementById('statusToast');
  el.textContent = msg;
  setTimeout(() => { if (el.textContent === msg) el.textContent = ''; }, 3500);
}

async function api(url, body) {
  const opts = body !== undefined
    ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }
    : { method: 'GET' };
  const r = await fetch(url, opts);
  return await r.json();
}

async function loadAll() {
  const [pr, pl] = await Promise.all([api('/api/combat/profiles'), api('/api/combat/plugins')]);
  profiles = pr.profiles || [];
  activeId = pr.activeId || '';
  configMeta = {
    mode: pr.mode || 'AutoRecommend',
    source: pr.source || 'DefaultFallback',
    activePluginName: pr.activePluginName || '',
    pluginDisabled: !!pr.pluginDisabled,
    configVersion: pr.configVersion || 1,
    loadDiagnostic: pr.loadDiagnostic || '',
    effectiveTiming: pr.effectiveTiming || 'immediate_next_tick'
  };
  plugins = pl.plugins || [];
  renderEffectiveBanner();
  renderPluginSelect();
  renderPluginList();
  renderProfileList();
  const pick = profiles.find(p => p.id === (selectedProfile ? selectedProfile.id : activeId)) || profiles[0];
  if (pick) selectProfile(pick);
  if (!currentPluginFile && plugins.length > 0) loadPluginCode(plugins[0].fileName);
  await loadOpsState();
}

async function loadOpsState() {
  try {
    const d = await api('/api/ops/state');
    const el = document.getElementById('opsSummary');
    if (!el || !d) return;
    const eqCnt = d.equippedItems ? Object.keys(d.equippedItems).length : 0;
    const bar = (d.skillBarSlots || []).filter(s => s.isBound && s.key !== 'LMB').map(s => s.key + '=' + s.iconStem).join(', ');
    const gems = (d.bagGems || []).map(g => g.displayName + '(' + g.col + ',' + g.row + ')').join(', ') || '-';
    el.textContent = lang === 'zh'
      ? `背包 ${d.bagOccupiedCells}/${d.bagTotalCells} | 已装备 ${eqCnt} 件 | 技能宝石 ${(d.equippedSkillGems || []).length} | 背包宝石: ${gems}\n技能栏: ${bar || '-'} | 光标: ${d.cursorItem ? d.cursorItem.displayName : '空'}`
      : `Bag ${d.bagOccupiedCells}/${d.bagTotalCells} | Equipped ${eqCnt} | SkillGems ${(d.equippedSkillGems || []).length} | BagGems: ${gems}\nSkillBar: ${bar || '-'} | Cursor: ${d.cursorItem ? d.cursorItem.displayName : 'Empty'}`;
  } catch {}
}

async function execMemOp(kind) {
  let url = '', body = {};
  if (kind === 'swap-skill') {
    url = '/api/ops/swap-skill';
    body = { key: document.getElementById('op_key').value, skill: document.getElementById('op_skill').value.trim(), allowReplace: true };
  } else if (kind === 'equip-item') {
    url = '/api/ops/equip-item';
    body = { item: document.getElementById('op_item').value.trim(), slot: document.getElementById('op_slot').value };
  } else if (kind === 'gem') {
    const target = document.getElementById('op_gemTarget').value.trim();
    url = target ? '/api/ops/socket-support' : '/api/ops/equip-gem';
    body = target
      ? { support: document.getElementById('op_gem').value.trim(), targetSkill: target }
      : { gem: document.getElementById('op_gem').value.trim() };
  } else if (kind === 'engrave-gem') {
    url = '/api/ops/engrave-gem';
    body = { targetGem: document.getElementById('op_engrave').value.trim(), uncutKind: document.getElementById('op_engraveKind').value };
  }
  document.getElementById('opsOut').textContent = lang === 'zh' ? '执行中...' : 'Running...';
  const r = await api(url, body);
  document.getElementById('opsOut').textContent = JSON.stringify(r, null, 2);
  await loadOpsState();
}

function renderEffectiveBanner() {
  const el = document.getElementById('effectiveStatusText');
  if (!el) return;
  const zh = lang === 'zh';
  const modeTxt = configMeta.mode === 'ManualLocked'
    ? (zh ? '手动锁定 (ManualLocked · 升级/换图不覆盖)' : 'ManualLocked (persists across restart & level-up)')
    : (zh ? '构筑自动推荐 (AutoRecommend)' : 'AutoRecommend (build-driven)');
  const plugTxt = configMeta.activePluginName || (zh ? '无（内置策略）' : 'None (built-in)');
  const timingTxt = zh ? '下次决策立即生效' : 'Effective next tick';
  const diagHtml = configMeta.loadDiagnostic
    ? ` <span class="badge badge-warn">${zh ? '配置回退' : 'Fallback'}: ${configMeta.loadDiagnostic}</span>`
    : '';
  el.innerHTML = zh
    ? `<b>当前生效配置</b>: 策略 <code>${activeId}</code> · 模式 <b>${modeTxt}</b> · 来源 <code>${configMeta.source}</code> · 插件 <code>${plugTxt}</code> · 版本 <code>v${configMeta.configVersion}</code> · 时机 <b>${timingTxt}</b>${diagHtml}`
    : `<b>Active Effective Config</b>: Profile <code>${activeId}</code> · Mode <b>${modeTxt}</b> · Source <code>${configMeta.source}</code> · Plugin <code>${plugTxt}</code> · Ver <code>v${configMeta.configVersion}</code> · Timing <b>${timingTxt}</b>${diagHtml}`;
}

async function setConfigMode(mode) {
  const r = await api('/api/combat/mode', { mode });
  if (r.ok) {
    toast(lang === 'zh' ? ('已切换配置模式: ' + r.mode) : ('Switched config mode: ' + r.mode));
    await loadAll();
  } else {
    toast((lang === 'zh' ? '切换失败: ' : 'Switch failed: ') + (r.error || ''));
  }
}

function renderProfileList() {
  const box = document.getElementById('profileList');
  box.innerHTML = profiles.map(p => {
    const isAct = p.id === activeId;
    const isSel = selectedProfile && selectedProfile.id === p.id;
    const title = lang === 'zh' && p.nameZh ? p.nameZh : p.name;
    return `<div class="plist-item ${isSel ? 'active' : ''}" onclick="selectProfileById('${p.id}')">
      <div class="plist-name">${title}${isAct ? '<span class="badge">ACTIVE</span>' : ''}</div>
      <div class="plist-meta">${p.className} · ${p.archetype} · Range ${p.range.preferredMinRange}-${p.range.preferredMaxRange}${p.customPluginName ? ' · 🔌 ' + p.customPluginName : ''}</div>
    </div>`;
  }).join('');
}

function renderPluginSelect() {
  const sel = document.getElementById('p_plugin');
  sel.innerHTML = `<option value="">(无 — 使用内置策略引擎)</option>` +
    plugins.map(p => `<option value="${p.fileName}">${p.fileName} (${p.nameZh || p.name})</option>`).join('');
}

function renderPluginList() {
  const box = document.getElementById('pluginList');
  box.innerHTML = plugins.map(p => `<div class="plist-item ${currentPluginFile === p.fileName ? 'active' : ''}" onclick="loadPluginCode('${p.fileName}')">
    <div class="plist-name">${p.nameZh || p.name}<span class="badge ${p.valid ? '' : 'badge-warn'}">${p.valid ? 'OK' : 'ERR'}</span></div>
    <div class="plist-meta">${p.fileName} · ${p.archetype}</div>
  </div>`).join('');
}

function selectProfileById(id) {
  const p = profiles.find(x => x.id === id);
  if (p) selectProfile(p);
}

function selectProfile(p) {
  selectedProfile = JSON.parse(JSON.stringify(p));
  document.getElementById('p_id').value = p.id || '';
  document.getElementById('p_nameZh').value = p.nameZh || p.name || '';
  document.getElementById('p_archetype').value = p.archetype || 'RangedKite';
  document.getElementById('p_className').value = p.className || '';
  document.getElementById('p_buildId').value = p.buildProfileId || 'deadeye_leveling';
  document.getElementById('p_plugin').value = p.customPluginName || '';
  document.getElementById('r_min').value = p.range.preferredMinRange;
  document.getElementById('r_idealMin').value = p.range.idealBandMin;
  document.getElementById('r_idealMax').value = p.range.idealBandMax;
  document.getElementById('r_max').value = p.range.preferredMaxRange;
  document.getElementById('r_landClear').value = p.range.minLandingMonsterClearance;
  document.getElementById('r_maxMob').value = p.range.maxAcceptableLandingEnemies;
  document.getElementById('r_forbidRoll').checked = !!p.range.forbidRollIntoMonsters;
  document.getElementById('r_rollOnlyEmerg').checked = !!p.range.rollOnlyOnEmergencyOrHazard;
  document.getElementById('e_walkFirst').checked = !!p.evasion.preferWalkOutWhenSafe;
  document.getElementById('f_lifeKey').value = p.flasks.lifeFlaskKey || '1';
  document.getElementById('f_lifeEmerg').value = p.flasks.lifeEmergencyHpPct;
  document.getElementById('f_lifeCombat').value = p.flasks.lifeCombatHpPct;
  document.getElementById('f_burst').value = p.flasks.lifeBurstDropPct;
  document.getElementById('f_lifeWin').value = p.flasks.lifeRecoveryWindowMs;
  document.getElementById('f_manaKey').value = p.flasks.manaFlaskKey || '2';
  document.getElementById('f_manaPct').value = p.flasks.manaCombatPct;
  document.getElementById('f_enabled').checked = !!p.flasks.enabled;
  document.getElementById('f_combatOnly').checked = !!p.flasks.combatOnly;
  document.getElementById('pr_enabled').checked = !!p.progression.enabled;
  document.getElementById('pr_skills').checked = !!p.progression.autoSyncSkillsOnLevelUp;
  document.getElementById('pr_passives').checked = !!p.progression.autoAllocatePassives;
  document.getElementById('pr_equip').checked = !!p.progression.autoEquipUpgrades;
  const a = p.automation || {};
  document.getElementById('a_townFullBag').checked = a.autoTownOnFullBag !== false;
  document.getElementById('a_sellTown').checked = a.autoSellInTown !== false;
  document.getElementById('a_disenchantTown').checked = a.autoDisenchantInTown !== false;
  document.getElementById('a_openChests').checked = a.autoOpenChests !== false;
  document.getElementById('a_passives').checked = !!p.progression.autoAllocatePassives;
  document.getElementById('a_equip').checked = !!p.progression.autoEquipUpgrades;
  document.getElementById('a_cutGems').checked = a.autoCutAndEquipGems !== false;
  document.getElementById('a_consumables').checked = a.autoUseConsumableRewards !== false;
  document.getElementById('a_lootEnabled').checked = a.autoLootEnabled !== false;
  document.getElementById('a_lootQuest').checked = a.lootQuestItems !== false;
  document.getElementById('a_lootCurrency').checked = a.lootCurrency !== false;
  document.getElementById('a_lootGems').checked = a.lootGems !== false;
  document.getElementById('a_lootGold').checked = a.lootGold !== false;
  document.getElementById('a_lootEquip').checked = a.lootEquipment !== false;
  document.getElementById('a_lootFlasks').checked = a.lootFlasks !== false;
  document.getElementById('a_lootWhitelist').value = Array.isArray(a.lootWhitelist) ? a.lootWhitelist.join(', ') : '';
  document.getElementById('a_lootBlacklist').value = Array.isArray(a.lootBlacklist) ? a.lootBlacklist.join(', ') : '';
  renderProfileList();
}

function parseLootTokens(raw) {
  const seen = new Set();
  const out = [];
  for (const part of String(raw || '').split(/[\r\n,，;；]+/)) {
    const s = part.trim();
    if (!s) continue;
    const key = s.toLowerCase();
    if (!seen.has(key)) { seen.add(key); out.push(s); }
  }
  return out;
}

function syncProgAutoCheck(srcId, dstId) {
  const src = document.getElementById(srcId);
  const dst = document.getElementById(dstId);
  if (src && dst) dst.checked = src.checked;
  onAutoOptionChanged();
}

function collectAutomationPayload() {
  return {
    autoTownOnFullBag: document.getElementById('a_townFullBag').checked,
    autoSellInTown: document.getElementById('a_sellTown').checked,
    autoDisenchantInTown: document.getElementById('a_disenchantTown').checked,
    autoOpenChests: document.getElementById('a_openChests').checked,
    autoAllocatePassives: document.getElementById('a_passives').checked,
    autoEquipUpgrades: document.getElementById('a_equip').checked,
    autoCutAndEquipGems: document.getElementById('a_cutGems').checked,
    autoUseConsumableRewards: document.getElementById('a_consumables').checked,
    autoLootEnabled: document.getElementById('a_lootEnabled').checked,
    lootQuestItems: document.getElementById('a_lootQuest').checked,
    lootCurrency: document.getElementById('a_lootCurrency').checked,
    lootGems: document.getElementById('a_lootGems').checked,
    lootGold: document.getElementById('a_lootGold').checked,
    lootEquipment: document.getElementById('a_lootEquip').checked,
    lootFlasks: document.getElementById('a_lootFlasks').checked,
    lootWhitelist: parseLootTokens(document.getElementById('a_lootWhitelist').value),
    lootBlacklist: parseLootTokens(document.getElementById('a_lootBlacklist').value)
  };
}

async function onAutoOptionChanged() {
  if (!selectedProfile || selectedProfile.id !== activeId) return;
  const payload = collectAutomationPayload();
  const r = await api('/api/combat/automation', payload);
  if (r && r.ok) {
    configMeta.configVersion = r.configVersion || configMeta.configVersion;
    selectedProfile.automation = {
      autoTownOnFullBag: r.autoTownOnFullBag,
      autoSellInTown: r.autoSellInTown,
      autoDisenchantInTown: r.autoDisenchantInTown,
      autoOpenChests: r.autoOpenChests,
      autoCutAndEquipGems: r.autoCutAndEquipGems,
      autoUseConsumableRewards: r.autoUseConsumableRewards,
      autoLootEnabled: r.autoLootEnabled,
      lootQuestItems: r.lootQuestItems,
      lootCurrency: r.lootCurrency,
      lootGems: r.lootGems,
      lootGold: r.lootGold,
      lootEquipment: r.lootEquipment,
      lootFlasks: r.lootFlasks,
      lootWhitelist: r.lootWhitelist || [],
      lootBlacklist: r.lootBlacklist || []
    };
    selectedProfile.progression.autoAllocatePassives = r.autoAllocatePassives;
    selectedProfile.progression.autoEquipUpgrades = r.autoEquipUpgrades;
    const idx = profiles.findIndex(x => x.id === selectedProfile.id);
    if (idx >= 0) profiles[idx] = JSON.parse(JSON.stringify(selectedProfile));
    renderEffectiveBanner();
    toast(lang === 'zh' ? ('自动化选项已即刻生效 (v' + configMeta.configVersion + ')') : ('Automation updated live (v' + configMeta.configVersion + ')'));
  }
}

function collectProfile() {
  const base = selectedProfile ? JSON.parse(JSON.stringify(selectedProfile)) : { range: {}, evasion: {}, flasks: {}, progression: {}, automation: {}, rotation: [] };
  base.id = document.getElementById('p_id').value.trim() || 'custom_profile';
  base.name = base.name || base.id;
  base.nameZh = document.getElementById('p_nameZh').value.trim() || base.name;
  base.archetype = document.getElementById('p_archetype').value;
  base.className = document.getElementById('p_className').value.trim() || 'Custom';
  base.buildProfileId = document.getElementById('p_buildId').value.trim() || 'deadeye_leveling';
  base.customPluginName = document.getElementById('p_plugin').value;
  base.range.preferredMinRange = Number(document.getElementById('r_min').value);
  base.range.idealBandMin = Number(document.getElementById('r_idealMin').value);
  base.range.idealBandMax = Number(document.getElementById('r_idealMax').value);
  base.range.preferredMaxRange = Number(document.getElementById('r_max').value);
  base.range.minLandingMonsterClearance = Number(document.getElementById('r_landClear').value);
  base.range.maxAcceptableLandingEnemies = Number(document.getElementById('r_maxMob').value);
  base.range.forbidRollIntoMonsters = document.getElementById('r_forbidRoll').checked;
  base.range.rollOnlyOnEmergencyOrHazard = document.getElementById('r_rollOnlyEmerg').checked;
  base.evasion.preferWalkOutWhenSafe = document.getElementById('e_walkFirst').checked;
  base.flasks.lifeFlaskKey = document.getElementById('f_lifeKey').value.trim() || '1';
  base.flasks.lifeEmergencyHpPct = Number(document.getElementById('f_lifeEmerg').value);
  base.flasks.lifeCombatHpPct = Number(document.getElementById('f_lifeCombat').value);
  base.flasks.lifeBurstDropPct = Number(document.getElementById('f_burst').value);
  base.flasks.lifeRecoveryWindowMs = Number(document.getElementById('f_lifeWin').value);
  base.flasks.manaFlaskKey = document.getElementById('f_manaKey').value.trim() || '2';
  base.flasks.manaCombatPct = Number(document.getElementById('f_manaPct').value);
  base.flasks.enabled = document.getElementById('f_enabled').checked;
  base.flasks.combatOnly = document.getElementById('f_combatOnly').checked;
  base.progression.enabled = document.getElementById('pr_enabled').checked;
  base.progression.autoSyncSkillsOnLevelUp = document.getElementById('pr_skills').checked;
  base.progression.autoAllocatePassives = document.getElementById('a_passives').checked;
  base.progression.autoEquipUpgrades = document.getElementById('a_equip').checked;
  base.automation = {
    autoTownOnFullBag: document.getElementById('a_townFullBag').checked,
    autoSellInTown: document.getElementById('a_sellTown').checked,
    autoDisenchantInTown: document.getElementById('a_disenchantTown').checked,
    autoOpenChests: document.getElementById('a_openChests').checked,
    autoCutAndEquipGems: document.getElementById('a_cutGems').checked,
    autoUseConsumableRewards: document.getElementById('a_consumables').checked,
    autoLootEnabled: document.getElementById('a_lootEnabled').checked,
    lootQuestItems: document.getElementById('a_lootQuest').checked,
    lootCurrency: document.getElementById('a_lootCurrency').checked,
    lootGems: document.getElementById('a_lootGems').checked,
    lootGold: document.getElementById('a_lootGold').checked,
    lootEquipment: document.getElementById('a_lootEquip').checked,
    lootFlasks: document.getElementById('a_lootFlasks').checked,
    lootWhitelist: parseLootTokens(document.getElementById('a_lootWhitelist').value),
    lootBlacklist: parseLootTokens(document.getElementById('a_lootBlacklist').value)
  };
  return base;
}

function newProfile() {
  const clone = selectedProfile ? JSON.parse(JSON.stringify(selectedProfile)) : profiles[0];
  clone.id = 'custom_' + Math.floor(Date.now() % 10000);
  clone.name = 'Custom Strategy';
  clone.nameZh = '自定义职业策略';
  clone.isBuiltIn = false;
  selectProfile(clone);
}

async function saveAndActivate() {
  const p = collectProfile();
  const r = await api('/api/combat/profiles/save', p);
  if (r.ok) {
    await api('/api/combat/profiles/active', { id: r.profile.id });
    await api('/api/combat/plugins/active', { fileName: p.customPluginName || '' });
    toast((lang === 'zh' ? '已保存并锁定激活: ' : 'Saved & locked active: ') + (r.profile.nameZh || r.profile.id));
    selectedProfile = r.profile;
    await loadAll();
  } else {
    toast((lang === 'zh' ? '保存失败: ' : 'Save failed: ') + (r.error || 'unknown'));
  }
}

async function deleteCurrentProfile() {
  if (!selectedProfile || selectedProfile.isBuiltIn) { toast('内置预设不可删除'); return; }
  const r = await api('/api/combat/profiles/delete', { id: selectedProfile.id });
  toast(r.ok ? '已删除配置' : ('删除失败: ' + (r.error || '')));
  selectedProfile = null;
  await loadAll();
}

async function runSimPreview() {
  const p = collectProfile();
  const r = await api('/api/combat/simulate', { profile: p });
  document.getElementById('simOutput').textContent = JSON.stringify(r, null, 2);
}

async function runProgressionPlan() {
  const p = collectProfile();
  const demo = !!document.getElementById('pr_demoMode')?.checked;
  const r = await api('/api/combat/progression/plan', { buildProfileId: p.buildProfileId, demoMode: demo });
  document.getElementById('simOutput').textContent = JSON.stringify(r, null, 2);
}

async function loadPluginCode(fileName) {
  currentPluginFile = fileName;
  const r = await api('/api/combat/plugins/read?name=' + encodeURIComponent(fileName));
  document.getElementById('pl_fileName').value = fileName;
  document.getElementById('pl_code').value = r.code || '';
  document.getElementById('pluginFileLabel').textContent = fileName;
  renderPluginList();
}

function newPlugin() {
  currentPluginFile = 'my_custom_' + Math.floor(Date.now() % 1000) + '.plugin.js';
  document.getElementById('pl_fileName').value = currentPluginFile;
  document.getElementById('pl_code').value = `const PLUGIN_META = {\n  name: "My Custom Plugin",\n  nameZh: "我的自定义战斗插件",\n  author: "User",\n  archetype: "RangedKite",\n  description: "自定义技能/走位/喝药覆盖"\n};\n\nfunction onDecide(ctx) {\n  if (ctx.inHazard) return null;\n  if (ctx.primaryTarget && ctx.nearestMonsterDist >= 18) {\n    return { action: "attack", key: "RMB", targetId: ctx.primaryTarget.id, reason: "custom_shot" };\n  }\n  return null;\n}\n\nfunction onFlask(ctx) {\n  if (!ctx.isTown && ctx.hpPct <= 35) return { action: "flask", key: "1", reason: "custom_panic" };\n  return null;\n}\n`;
}

async function savePlugin() {
  const fileName = document.getElementById('pl_fileName').value.trim();
  const code = document.getElementById('pl_code').value;
  const r = await api('/api/combat/plugins/save', { fileName, code });
  document.getElementById('pluginOut').textContent = JSON.stringify(r, null, 2);
  if (r.info) currentPluginFile = r.info.fileName;
  await loadAll();
}

async function testPlugin() {
  const fileName = document.getElementById('pl_fileName').value.trim();
  const r = await api('/api/combat/plugins/test', { fileName });
  document.getElementById('pluginOut').textContent = JSON.stringify(r, null, 2);
}

async function deletePlugin() {
  const fileName = document.getElementById('pl_fileName').value.trim();
  const r = await api('/api/combat/plugins/delete', { fileName });
  document.getElementById('pluginOut').textContent = JSON.stringify(r, null, 2);
  currentPluginFile = '';
  await loadAll();
}

applyLang();
loadAll();
</script>
</body></html>
""";
}
