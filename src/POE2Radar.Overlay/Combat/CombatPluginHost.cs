using System.Text;
using Jint;
using Jint.Native;
using Jint.Native.Object;

namespace POE2Radar.Overlay.Combat;

public sealed record CombatPluginInfo(
    string FileName,
    string Name,
    string NameZh,
    string Author,
    string Archetype,
    string Description,
    bool IsBuiltIn,
    bool Valid,
    string? LastError,
    bool HasPassiveHook = false,
    bool HasEquipHook = false,
    bool HasSkillHook = false);

public sealed record CombatPluginDecision(
    string Action, // dodge | kite | attack | cast | flask | approach | wait
    string Key,
    double TargetX,
    double TargetY,
    uint TargetId,
    int HoldMs,
    string Reason);

/// <summary>
/// Sandboxed JavaScript custom combat &amp; progression plugin host (<c>config/combat_plugins/*.plugin.js</c>).
/// Lets users author custom routines per character/build with <c>onDecide(ctx)</c>, <c>onFlask(ctx)</c>,
/// <c>onPassivePlan(ctx)</c>, <c>onEquipCheck(ctx)</c>, and <c>onSkillSetup(ctx)</c> hooks,
/// bounded by strict Jint timeout (80ms) and memory (16MB) limits.
/// </summary>
public sealed class CombatPluginHost
{
    private readonly object _lock = new();
    private readonly string _dir;
    private readonly Dictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CombatPluginInfo> _catalog = new(StringComparer.OrdinalIgnoreCase);

    public string DirectoryPath => _dir;

    public CombatPluginHost(string directoryPath)
    {
        _dir = directoryPath;
        Directory.CreateDirectory(_dir);
        SeedBuiltInPlugins();
        Reload();
    }

    public IReadOnlyList<CombatPluginInfo> List()
    {
        lock (_lock)
            return _catalog.Values.OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public CombatPluginInfo? GetInfo(string fileName)
    {
        var safe = SanitizeFileName(fileName);
        if (string.IsNullOrEmpty(safe)) return null;
        lock (_lock)
            return _catalog.TryGetValue(safe, out var info) ? info : null;
    }

    public string? ReadCode(string fileName)
    {
        var safe = SanitizeFileName(fileName);
        if (string.IsNullOrEmpty(safe)) return null;
        lock (_lock)
            return _sources.TryGetValue(safe, out var code) ? code : null;
    }

    public (bool Ok, string? Error, CombatPluginInfo? Info) Save(string fileName, string code)
    {
        var safe = SanitizeFileName(fileName);
        if (string.IsNullOrEmpty(safe))
            return (false, "Invalid plugin filename (must end with .plugin.js)", null);

        var (valid, err, info) = ValidateAndInspect(safe, code ?? "", isBuiltIn: IsBuiltInFile(safe));
        var path = Path.Combine(_dir, safe);
        File.WriteAllText(path, code ?? "", Encoding.UTF8);

        lock (_lock)
        {
            _sources[safe] = code ?? "";
            _catalog[safe] = info;
        }
        return (valid, err, info);
    }

    public bool Delete(string fileName)
    {
        var safe = SanitizeFileName(fileName);
        if (string.IsNullOrEmpty(safe) || IsBuiltInFile(safe)) return false;
        lock (_lock)
        {
            _sources.Remove(safe);
            _catalog.Remove(safe);
            var path = Path.Combine(_dir, safe);
            if (File.Exists(path)) File.Delete(path);
            return true;
        }
    }

    public void Reload()
    {
        lock (_lock)
        {
            _sources.Clear();
            _catalog.Clear();
            if (!Directory.Exists(_dir)) return;
            foreach (var file in Directory.GetFiles(_dir, "*.js"))
            {
                var name = Path.GetFileName(file);
                var code = File.ReadAllText(file, Encoding.UTF8);
                var (_, _, info) = ValidateAndInspect(name, code, isBuiltIn: IsBuiltInFile(name));
                _sources[name] = code;
                _catalog[name] = info;
            }
        }
    }

    public (CombatPluginDecision? Decision, string? Error) InvokeOnDecide(string fileName, object contextDto)
        => InvokeHook(fileName, "onDecide", contextDto);

    public (CombatPluginDecision? Decision, string? Error) InvokeOnFlask(string fileName, object contextDto)
        => InvokeHook(fileName, "onFlask", contextDto);

    public (IReadOnlyList<string>? PreferredNodeIds, string? Reason, string? Error) InvokeOnPassivePlan(string fileName, object contextDto)
    {
        var safe = SanitizeFileName(fileName);
        string? code;
        lock (_lock)
            _sources.TryGetValue(safe, out code);
        if (string.IsNullOrWhiteSpace(code))
            return (null, null, $"Plugin not found: {fileName}");

        try
        {
            var engine = CreateSandboxedEngine();
            engine.Execute(code);
            var hook = engine.GetValue("onPassivePlan");
            if (!hook.IsCallable())
                return (null, null, null);

            var res = engine.Invoke("onPassivePlan", contextDto);
            if (res.IsNull() || res.IsUndefined())
                return (null, null, null);

            if (res.IsArray())
            {
                var arr = ReadStringArray(res);
                return (arr.Count > 0 ? arr : null, null, null);
            }

            if (!res.IsObject())
                return (null, null, null);

            var obj = res.AsObject();
            var nodes = ReadStringListProp(obj, "preferredNodeIds")
                ?? ReadStringListProp(obj, "nodeIds")
                ?? ReadStringListProp(obj, "nodes");
            var reason = ReadNullableStr(obj, "reason");
            if (nodes is null && reason is null)
                return (null, null, null);

            return (nodes, reason, null);
        }
        catch (Exception ex)
        {
            return (null, null, $"Plugin '{safe}' onPassivePlan error: {ex.Message}");
        }
    }

    public (bool? Approve, string? PrioritySlot, string? Reason, string? Error) InvokeOnEquipCheck(string fileName, object contextDto)
    {
        var safe = SanitizeFileName(fileName);
        string? code;
        lock (_lock)
            _sources.TryGetValue(safe, out code);
        if (string.IsNullOrWhiteSpace(code))
            return (null, null, null, $"Plugin not found: {fileName}");

        try
        {
            var engine = CreateSandboxedEngine();
            engine.Execute(code);
            var hook = engine.GetValue("onEquipCheck");
            if (!hook.IsCallable())
                return (null, null, null, null);

            var res = engine.Invoke("onEquipCheck", contextDto);
            if (res.IsNull() || res.IsUndefined())
                return (null, null, null, null);

            if (res.IsBoolean())
                return (res.AsBoolean(), null, null, null);

            if (!res.IsObject())
                return (null, null, null, null);

            var obj = res.AsObject();
            var approve = ReadNullableBool(obj, "approve")
                ?? ReadNullableBool(obj, "approved")
                ?? ReadNullableBool(obj, "shouldEquip");
            var prioritySlot = ReadNullableStr(obj, "prioritySlot");
            var reason = ReadNullableStr(obj, "reason");
            if (approve is null && prioritySlot is null && reason is null)
                return (null, null, null, null);

            return (approve, prioritySlot, reason, null);
        }
        catch (Exception ex)
        {
            return (null, null, null, $"Plugin '{safe}' onEquipCheck error: {ex.Message}");
        }
    }

    public (IReadOnlyList<string>? PreferredSkills, int? SpiritReserveCap, string? Reason, string? Error) InvokeOnSkillSetup(string fileName, object contextDto)
    {
        var safe = SanitizeFileName(fileName);
        string? code;
        lock (_lock)
            _sources.TryGetValue(safe, out code);
        if (string.IsNullOrWhiteSpace(code))
            return (null, null, null, $"Plugin not found: {fileName}");

        try
        {
            var engine = CreateSandboxedEngine();
            engine.Execute(code);
            var hook = engine.GetValue("onSkillSetup");
            if (!hook.IsCallable())
                return (null, null, null, null);

            var res = engine.Invoke("onSkillSetup", contextDto);
            if (res.IsNull() || res.IsUndefined())
                return (null, null, null, null);

            if (res.IsArray())
            {
                var arr = ReadStringArray(res);
                return (arr.Count > 0 ? arr : null, null, null, null);
            }

            if (!res.IsObject())
                return (null, null, null, null);

            var obj = res.AsObject();
            var preferredSkills = ReadStringListProp(obj, "preferredSkills")
                ?? ReadStringListProp(obj, "skills");
            var spiritReserveCap = ReadNullableInt(obj, "spiritReserveCap");
            var reason = ReadNullableStr(obj, "reason");
            if (preferredSkills is null && spiritReserveCap is null && reason is null)
                return (null, null, null, null);

            return (preferredSkills, spiritReserveCap, reason, null);
        }
        catch (Exception ex)
        {
            return (null, null, null, $"Plugin '{safe}' onSkillSetup error: {ex.Message}");
        }
    }

    private (CombatPluginDecision? Decision, string? Error) InvokeHook(string fileName, string hookName, object contextDto)
    {
        var safe = SanitizeFileName(fileName);
        string? code;
        lock (_lock)
            _sources.TryGetValue(safe, out code);
        if (string.IsNullOrWhiteSpace(code))
            return (null, $"Plugin not found: {fileName}");

        try
        {
            var engine = CreateSandboxedEngine();
            engine.Execute(code);
            var hook = engine.GetValue(hookName);
            if (!hook.IsObject() && !hook.IsCallable())
                return (null, null);

            var res = engine.Invoke(hookName, contextDto);
            if (res.IsNull() || res.IsUndefined() || !res.IsObject())
                return (null, null);

            var obj = res.AsObject();
            var action = ReadStr(obj, "action", "");
            if (string.IsNullOrWhiteSpace(action))
                return (null, null);

            var decision = new CombatPluginDecision(
                Action: action.Trim().ToLowerInvariant(),
                Key: ReadStr(obj, "key", ""),
                TargetX: ReadDouble(obj, "x", 0),
                TargetY: ReadDouble(obj, "y", 0),
                TargetId: (uint)Math.Max(0, (long)ReadDouble(obj, "targetId", 0)),
                HoldMs: Math.Clamp((int)ReadDouble(obj, "holdMs", 85), 25, 400),
                Reason: ReadStr(obj, "reason", "plugin"));
            return (decision, null);
        }
        catch (Exception ex)
        {
            return (null, $"Plugin '{safe}' {hookName} error: {ex.Message}");
        }
    }

    public static (bool Valid, string? Error, CombatPluginInfo Info) ValidateAndInspect(string fileName, string code, bool isBuiltIn)
    {
        try
        {
            var engine = CreateSandboxedEngine();
            engine.Execute(code);
            var metaVal = engine.GetValue("PLUGIN_META");
            var name = Path.GetFileNameWithoutExtension(fileName);
            var nameZh = name;
            var author = "User";
            var archetype = "Custom";
            var desc = "";

            if (metaVal.IsObject())
            {
                var m = metaVal.AsObject();
                name = ReadStr(m, "name", name);
                nameZh = ReadStr(m, "nameZh", name);
                author = ReadStr(m, "author", author);
                archetype = ReadStr(m, "archetype", archetype);
                desc = ReadStr(m, "description", desc);
            }

            var hasDecide = engine.GetValue("onDecide").IsCallable();
            var hasFlask = engine.GetValue("onFlask").IsCallable();
            var hasPassive = engine.GetValue("onPassivePlan").IsCallable();
            var hasEquip = engine.GetValue("onEquipCheck").IsCallable();
            var hasSkill = engine.GetValue("onSkillSetup").IsCallable();
            if (!hasDecide && !hasFlask && !hasPassive && !hasEquip && !hasSkill)
            {
                const string err = "Plugin must define at least one function: onDecide(ctx), onFlask(ctx), onPassivePlan(ctx), onEquipCheck(ctx), or onSkillSetup(ctx)";
                return (false, err, new CombatPluginInfo(fileName, name, nameZh, author, archetype, desc, isBuiltIn, false, err, hasPassive, hasEquip, hasSkill));
            }

            return (true, null, new CombatPluginInfo(fileName, name, nameZh, author, archetype, desc, isBuiltIn, true, null, hasPassive, hasEquip, hasSkill));
        }
        catch (Exception ex)
        {
            return (false, ex.Message, new CombatPluginInfo(fileName, fileName, fileName, "User", "Custom", "", isBuiltIn, false, ex.Message));
        }
    }

    private static Engine CreateSandboxedEngine() => new(opts =>
    {
        opts.TimeoutInterval(TimeSpan.FromMilliseconds(80));
        opts.LimitMemory(16 * 1024 * 1024);
        opts.MaxStatements(4000);
        opts.Strict(false);
    });

    private static string? ReadNullableStr(ObjectInstance obj, string prop)
    {
        var v = obj.Get(prop);
        if (v.IsUndefined() || v.IsNull()) return null;
        var s = v.ToString().Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    private static bool? ReadNullableBool(ObjectInstance obj, string prop)
    {
        var v = obj.Get(prop);
        if (v.IsUndefined() || v.IsNull()) return null;
        if (v.IsBoolean()) return v.AsBoolean();
        return bool.TryParse(v.ToString(), out var b) ? b : null;
    }

    private static int? ReadNullableInt(ObjectInstance obj, string prop)
    {
        var v = obj.Get(prop);
        if (v.IsUndefined() || v.IsNull()) return null;
        if (v.IsNumber()) return (int)Math.Round(v.AsNumber());
        return int.TryParse(v.ToString(), out var i) ? i : null;
    }

    private static List<string>? ReadStringListProp(ObjectInstance obj, string prop)
    {
        var v = obj.Get(prop);
        if (v.IsUndefined() || v.IsNull() || !v.IsArray()) return null;
        var list = ReadStringArray(v);
        return list.Count > 0 ? list : null;
    }

    private static List<string> ReadStringArray(JsValue val)
    {
        var list = new List<string>();
        if (!val.IsArray()) return list;
        var arr = val.AsArray();
        var len = (int)Math.Min(arr.Length, 128);
        for (var i = 0; i < len; i++)
        {
            var item = arr[i];
            if (item.IsUndefined() || item.IsNull()) continue;
            var s = item.ToString().Trim();
            if (!string.IsNullOrEmpty(s))
                list.Add(s);
        }
        return list;
    }

    private static string ReadStr(ObjectInstance obj, string prop, string fallback)
    {
        var v = obj.Get(prop);
        return v.IsUndefined() || v.IsNull() ? fallback : v.ToString();
    }

    private static double ReadDouble(ObjectInstance obj, string prop, double fallback)
    {
        var v = obj.Get(prop);
        if (v.IsNumber()) return v.AsNumber();
        return double.TryParse(v.ToString(), out var d) ? d : fallback;
    }

    private static bool IsBuiltInFile(string fileName)
        => string.Equals(fileName, "deadeye_safe_kite.plugin.js", StringComparison.OrdinalIgnoreCase)
        || string.Equals(fileName, "custom_template.plugin.js", StringComparison.OrdinalIgnoreCase);

    private static string SanitizeFileName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var name = Path.GetFileName(raw.Trim());
        if (name.Contains("..") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
        if (!name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) name += ".plugin.js";
        return name;
    }

    private void SeedBuiltInPlugins()
    {
        var deadeyePath = Path.Combine(_dir, "deadeye_safe_kite.plugin.js");
        if (!File.Exists(deadeyePath))
            File.WriteAllText(deadeyePath, DeadeyeSafeKitePluginCode, Encoding.UTF8);

        var tplPath = Path.Combine(_dir, "custom_template.plugin.js");
        if (!File.Exists(tplPath))
            File.WriteAllText(tplPath, CustomTemplatePluginCode, Encoding.UTF8);
    }

    private const string DeadeyeSafeKitePluginCode = """
// Built-in example custom combat plugin: Deadeye Safe Ranged Kite
// 返回 null 表示交由默认 C# 战斗策略处理；返回动作对象即可覆盖当前帧决策。
const PLUGIN_META = {
  name: "Deadeye Safe Kite Plugin",
  nameZh: "锐眼安全风筝示例插件",
  author: "POE2Radar",
  archetype: "RangedKite",
  description: "优先保持远程输出距离，Boss/稀有怪先手闪电箭杆 (Q) 再连发闪电箭 (RMB)，绝不主动滚入怪堆。"
};

function onDecide(ctx) {
  // 1) 若正在地面危险预警中，交由核心防怪堆寻路引擎处理安全脱险
  if (ctx.inHazard) return null;

  // 2) 若安全远程目标在理想射程 [20..42] 且无贴身威胁，Boss/稀有优先放连招 Q
  const target = ctx.primaryTarget;
  if (!target) return null;

  if (ctx.nearestMonsterDist >= 18 && target.dist <= 42) {
    if ((target.isBoss || target.rarity === "Rare" || target.rarity === "Unique") && ctx.manaPct >= 14 && ctx.canCastQ) {
      return { action: "attack", key: "Q", targetId: target.id, x: target.x, y: target.y, holdMs: 85, reason: "plugin_boss_rod" };
    }
    if (ctx.manaPct >= 8) {
      return { action: "attack", key: "RMB", targetId: target.id, x: target.x, y: target.y, holdMs: 90, reason: "plugin_ranged_la" };
    }
    // 低蓝使用非移动键 T 普攻，绝不用 LMB 走近怪物！
    return { action: "attack", key: "T", targetId: target.id, x: target.x, y: target.y, holdMs: 80, reason: "plugin_oom_basic" };
  }

  // 3) 距离过近 (< 18) 时返回 null，交由 TacticalPositioningEngine 走位拉扯（不会滚入怪堆）
  return null;
}

function onFlask(ctx) {
  // 示例：血量低于 32% 时立刻强制喝 1 号救命血瓶
  if (!ctx.isTown && ctx.hpPct <= 32) {
    return { action: "flask", key: "1", reason: "plugin_panic_life" };
  }
  return null;
}
""";

    private const string CustomTemplatePluginCode = """
// 自定义战斗与自动配装插件模板 — 复制并修改本文件即可为任意职业定制战斗、喝药、天赋、装备与技能方案
const PLUGIN_META = {
  name: "Custom Combat & Progression Plugin Template",
  nameZh: "自定义战斗与配装插件模板",
  author: "User",
  archetype: "Custom",
  description: "支持 onDecide(ctx)、onFlask(ctx)、onPassivePlan(ctx)、onEquipCheck(ctx)、onSkillSetup(ctx) 五大可选钩子；返回 null 则沿用默认策略。"
};

// ctx 字段：
//   hpPct, manaPct, esPct, isTown, inHazard, nearestMonsterDist, monsterCount,
//   playerX, playerY, primaryTarget { id, shortName, x, y, dist, isBoss, rarity, hpPct },
//   safeKitePoint { valid, x, y, kind }, canCastQ, canCastW, canCastE, canCastR
function onDecide(ctx) {
  // 返回示例：
  // return { action: "attack", key: "RMB", targetId: ctx.primaryTarget.id, x: ctx.primaryTarget.x, y: ctx.primaryTarget.y, holdMs: 85, reason: "my_skill" };
  // return { action: "kite", x: ctx.safeKitePoint.x, y: ctx.safeKitePoint.y, reason: "my_kite" };
  return null;
}

function onFlask(ctx) {
  // 返回示例：
  // if (!ctx.isTown && ctx.hpPct < 50 && ctx.monsterCount > 0) return { action: "flask", key: "1", reason: "my_life_flask" };
  return null;
}

// 自动配装天赋树钩子 (可选)
// ctx 字段：profileId, stageId, level, act, unspentPassivePoints, plannedNodeIds
function onPassivePlan(ctx) {
  // 返回示例：优先调整当前阶段推荐天赋顺序（仍受核心树连通性与预算校验约束）
  // return { preferredNodeIds: ["node_life_1", "node_minion_1"], reason: "prioritize_defense" };
  return null;
}

// 自动装备评估钩子 (可选)
// ctx 字段：profileId, stageId, level, slot, itemId, itemName, currentItemName, shouldEquip, scoreDelta, dpsDeltaPct, ehpDeltaPct, newlyBrokenRequirements, resistanceCapBreached
function onEquipCheck(ctx) {
  // 返回示例：自定义否决某次换装，或指定优先部位（仍受核心防陷阱/需求合法性保护）
  // if (ctx.slot === "Boots" && ctx.ehpDeltaPct < -10) return { approve: false, prioritySlot: "Boots", reason: "keep_movespeed_and_ehp" };
  return null;
}

// 自动技能与辅助宝石配置钩子 (可选)
// ctx 字段：profileId, stageId, level, act, spiritMax, skills, spiritGems, rotation
function onSkillSetup(ctx) {
  // 返回示例：调整技能优先级或限制精魂保留上限
  // return { preferredSkills: ["skeletal_arsonist", "pain_offering"], spiritReserveCap: 60, reason: "reserve_for_minions" };
  return null;
}
""";
}
