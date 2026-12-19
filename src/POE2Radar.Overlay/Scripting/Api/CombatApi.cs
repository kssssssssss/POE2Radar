using POE2Radar.Overlay.Input;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class CombatApi
{
    private readonly ScriptHostContext _ctx;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly InputApi _input;

    internal CombatApi(ScriptHostContext ctx, PlayerApi player, WorldApi world, InputApi input)
    {
        _ctx = ctx;
        _player = player;
        _world = world;
        _input = input;
    }

    public bool aimAt(object? entity)
    {
        var sp = _world.entityToScreen(entity);
        if (!sp.onScreen) return false;
        _input.moveMouse(sp.screenX, sp.screenY);
        return true;
    }

    public bool attack(object? entity, string skillKey = "RMB", int holdMs = 80)
    {
        var sp = _world.entityToScreen(entity);
        if (!sp.onScreen) return false;

        if (!SendInputNative.TryParseKey(skillKey, out var vk, out var mb)) return false;
        if (!_ctx.EnsureForegroundOrDryRun($"attack key={skillKey} @ screen({sp.screenX},{sp.screenY})"))
            return false;

        if (mb is { } btn)
        {
            _ctx.EffectiveInput.MouseClick(sp.screenX, sp.screenY, btn, holdMs, _ctx.CancellationToken);
        }
        else
        {
            _ctx.EffectiveInput.MouseMove(sp.screenX, sp.screenY);
            if (!_ctx.DryRun) _ctx.Sleep(12);
            _ctx.EffectiveInput.Tap(vk, holdMs, _ctx.CancellationToken);
        }
        return true;
    }

    public object clearNearby(IDictionary<string, object?>? opts = null)
    {
        var radius = ScriptHostContext.OptDouble(opts, "radius", ScriptHostContext.OptDouble(opts, "combatRadius", 45));
        var timeoutMs = ScriptHostContext.OptInt(opts, "combatTimeoutMs", ScriptHostContext.OptInt(opts, "timeoutMs", 15000));
        var skills = ScriptHostContext.OptStringArray(opts, "skills", ["Q", "RMB"]);
        var holdMs = ScriptHostContext.OptInt(opts, "attackHoldMs", 90);
        var kiteHpPct = ScriptHostContext.OptDouble(opts, "kiteHpPct", 35);

        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(timeoutMs);
        var startHash = _ctx.Snap().AreaHash;
        var seenIds = new HashSet<uint>();
        int skillIdx = 0;
        int swings = 0;

        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (!s.InGame || s.AreaHash != startHash)
                return new { cleared = false, killed = seenIds.Count, remaining = 0, reason = "zone_changed" };

            var monsters = _world.findMonsters(radius);
            if (monsters.Length == 0)
                return new { cleared = true, killed = seenIds.Count, remaining = 0, reason = "cleared" };

            // Prioritize Boss / Unique / Rare, then nearest
            var target = monsters
                .OrderByDescending(m => m.isBoss ? 3 : m.rarity == "Unique" ? 2 : m.rarity == "Rare" ? 1 : 0)
                .ThenBy(m => m.dist)
                .First();
            seenIds.Add(target.id);

            if (kiteHpPct > 0 && _player.hpPct() < kiteHpPct)
            {
                _input.tap("Space", 40);
                _ctx.Sleep(150);
            }

            var skill = skills[skillIdx++ % skills.Length];
            attack(target, skill, holdMs);
            swings++;

            if (_ctx.DryRun && swings >= 2)
                return new { cleared = false, killed = 0, remaining = monsters.Length, reason = "dry_run_preview" };

            _ctx.Sleep(140);
        }

        var left = _world.findMonsters(radius).Length;
        return new { cleared = left == 0, killed = seenIds.Count, remaining = left, reason = "timeout" };
    }

    public void setAutoRules(bool enabled) => _ctx.Runtime.AutoRulesEnabled = enabled;
    public bool isAutoRulesEnabled() => _ctx.Runtime.AutoRulesEnabled;
}
