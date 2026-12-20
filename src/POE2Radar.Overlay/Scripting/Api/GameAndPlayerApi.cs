using NumVec2 = System.Numerics.Vector2;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

public sealed class GameApi
{
    private readonly ScriptHostContext _ctx;

    internal GameApi(ScriptHostContext ctx) => _ctx = ctx;

    public bool inGame() => _ctx.Snap().InGame;
    public bool isFocused() => _ctx.Snap().IsFocused;
    public string areaCode() => _ctx.Snap().AreaCode;
    public int areaLevel() => _ctx.Snap().AreaLevel;
    public uint areaHash() => _ctx.Snap().AreaHash;
    public bool isMapOpen() => _ctx.Snap().MapVisible;

    public object windowRect()
    {
        var s = _ctx.Snap();
        return new { x = s.WindowX, y = s.WindowY, width = s.WindowWidth, height = s.WindowHeight };
    }

    public bool waitInGame(int timeoutMs = 30000)
    {
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (_ctx.Snap().InGame) return true;
            _ctx.Sleep(150);
        }
        return false;
    }

    public bool waitForZoneChange(long fromAreaHash, int timeoutMs = 20000)
    {
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (s.InGame && s.AreaHash != 0 && s.AreaHash != (uint)fromAreaHash)
                return true;
            _ctx.Sleep(150);
        }
        return false;
    }

    public bool waitForArea(string areaPattern, int timeoutMs = 20000)
    {
        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(0, timeoutMs));
        while (_ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            var s = _ctx.Snap();
            if (s.InGame && ScriptHostContext.MatchesPattern(s.AreaCode, areaPattern))
                return true;
            _ctx.Sleep(150);
        }
        return false;
    }
}

public sealed class PlayerApi
{
    private readonly ScriptHostContext _ctx;

    internal PlayerApi(ScriptHostContext ctx) => _ctx = ctx;

    public object grid()
    {
        var g = _ctx.Snap().PlayerGrid;
        return new { x = Math.Round(g.X, 1), y = Math.Round(g.Y, 1) };
    }

    public object world()
    {
        var w = _ctx.Snap().PlayerWorld;
        return new { x = Math.Round(w.X, 1), y = Math.Round(w.Y, 1), z = Math.Round(w.Z, 1) };
    }

    public double hpPct() => Math.Round(_ctx.Snap().Vitals?.HpPct ?? 100.0, 1);
    public double manaPct() => Math.Round(_ctx.Snap().Vitals?.ManaPct ?? 100.0, 1);
    public double esPct() => Math.Round(_ctx.Snap().Vitals?.EsPct ?? 0.0, 1);
    public bool isDead() => _ctx.Snap().Vitals?.IsDead ?? false;
    public string name() => _ctx.Snap().PlayerName;
    public int level() => _ctx.Snap().PlayerLevel;

    public object vitals()
    {
        var v = _ctx.Snap().Vitals;
        if (v is not { } vit)
            return new { hpCur = 0, hpMax = 0, hpPct = 100.0, manaCur = 0, manaMax = 0, manaPct = 100.0, esCur = 0, esMax = 0, esPct = 0.0 };
        return new
        {
            hpCur = vit.HpCur,
            hpMax = vit.HpUnreserved,
            hpPct = Math.Round(vit.HpPct, 1),
            manaCur = vit.ManaCur,
            manaMax = vit.ManaUnreserved,
            manaPct = Math.Round(vit.ManaPct, 1),
            esCur = vit.EsCur,
            esMax = vit.EsUnreserved,
            esPct = Math.Round(vit.EsPct, 1),
        };
    }

    public double distanceTo(double x, double y)
    {
        var g = _ctx.Snap().PlayerGrid;
        return Math.Round((new NumVec2((float)x, (float)y) - g).Length(), 1);
    }
}

public sealed class ScriptMetaApi
{
    private readonly ScriptHostContext _ctx;

    internal ScriptMetaApi(ScriptHostContext ctx) => _ctx = ctx;

    public void setStep(string step) => _ctx.SetStep(step ?? "");
    public string characterScope() => _ctx.CombatHub.ActiveCharacterScopeKey;
    public object? get(string key, object? defaultValue = null)
        => _ctx.Storage.GetScopedState(_ctx.CombatHub.ActiveCharacterScopeKey, key, defaultValue);
    public void set(string key, object? value)
        => _ctx.Storage.SetScopedState(_ctx.CombatHub.ActiveCharacterScopeKey, key, value);
    public void clearState() => _ctx.Storage.ClearScopedState(_ctx.CombatHub.ActiveCharacterScopeKey);
    public bool isDryRun() => _ctx.DryRun;
}
