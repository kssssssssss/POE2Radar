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

    /// <summary>
    /// Ensures the player is logged into the game world. If disconnected to LoginScreen/CharacterSelect
    /// or if PoE2 exited, automatically invokes the configured AutoLogin reconciler and waits until InGame.
    /// </summary>
    public object ensureLoggedIn(int timeoutMs = 150_000)
    {
        if (_ctx.Snap().InGame)
            return new { ok = true, alreadyInGame = true, triggered = false, reason = "already_in_game" };
        if (_ctx.DryRun)
            return new { ok = true, alreadyInGame = false, triggered = false, reason = "dry_run_preview" };
        if (!_ctx.AllowSideEffect("game.ensureLoggedIn", "auto-login forbidden in QA test mode"))
            return new { ok = false, alreadyInGame = false, triggered = false, reason = "blocked_by_qa_guard" };
        if (!_ctx.HasAutoLogin)
        {
            var entered = waitInGame(Math.Min(Math.Max(1000, timeoutMs), 15_000));
            return new { ok = entered, alreadyInGame = false, triggered = false, reason = entered ? "entered_game" : "autologin_unavailable" };
        }

        var deadline = _ctx.Clock.UtcNow.AddMilliseconds(Math.Max(5000, timeoutMs));
        var triggeredAny = false;
        var attempts = 0;
        var lastTriggerUtc = DateTime.MinValue;
        string? lastErr = null;

        while (_ctx.IsRunning() && _ctx.Clock.UtcNow <= deadline)
        {
            _ctx.CancellationToken.ThrowIfCancellationRequested();
            if (_ctx.Snap().InGame)
                return new { ok = true, alreadyInGame = false, triggered = triggeredAny, attempts, reason = "logged_in" };

            var running = _ctx.IsAutoLoginRunning;
            if (!running && attempts < 3 && (_ctx.Clock.UtcNow - lastTriggerUtc).TotalSeconds >= 5.0)
            {
                attempts++;
                lastTriggerUtc = _ctx.Clock.UtcNow;
                _ctx.SetStep($"[AutoLogin] 检测到未在游戏内，执行自动登录 (#{attempts})...");
                var (ok, err) = _ctx.TriggerAutoLogin(false);
                if (ok)
                {
                    triggeredAny = true;
                    _ctx.Log($"[AUTO-LOGIN] 已自动触发登录流程 (attempt={attempts}/3)");
                }
                else
                {
                    lastErr = err;
                    _ctx.Log($"[AUTO-LOGIN] 触发自动登录失败 (attempt={attempts}/3): {err ?? "unknown"}");
                }
            }

            _ctx.Sleep(250);
        }

        var finalInGame = _ctx.Snap().InGame;
        return new
        {
            ok = finalInGame,
            alreadyInGame = false,
            triggered = triggeredAny,
            attempts,
            reason = finalInGame ? "logged_in" : (lastErr ?? "autologin_timeout"),
        };
    }

    public object autoLogin(int timeoutMs = 150_000) => ensureLoggedIn(timeoutMs);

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

    public long experience()
    {
        var s = _ctx.Snap();
        if (s.Telemetry is { HasData: true } tel)
            return tel.CurrentXp;
        return s.CharacterMemory?.Experience ?? 0L;
    }

    public double xpPct()
    {
        var s = _ctx.Snap();
        if (s.Telemetry is { HasData: true } tel)
            return Math.Round(tel.LevelProgressPct, 2);
        if (s.CharacterMemory is { HasData: true } cm && cm.Level > 0)
            return Math.Round(POE2Radar.Core.Domain.ExperienceTable.ComputeProgress(cm.Level, cm.Experience).ProgressPct, 2);
        return 0.0;
    }

    public object telemetry()
    {
        var t = _ctx.Snap().Telemetry ?? POE2Radar.Core.Domain.SessionTelemetrySnapshot.Empty;
        return new
        {
            hasData = t.HasData,
            characterName = t.CharacterName,
            level = t.Level,
            currentXp = t.CurrentXp,
            levelStartXp = t.LevelStartXp,
            nextLevelXp = t.NextLevelXp,
            xpIntoLevel = t.XpIntoLevel,
            xpRequiredForLevel = t.XpRequiredForLevel,
            xpToNextLevel = t.XpToNextLevel,
            levelProgressPct = Math.Round(t.LevelProgressPct, 2),
            sessionStartXp = t.SessionStartXp,
            sessionXpGained = t.SessionXpGained,
            sessionXpLost = t.SessionXpLost,
            netSessionXp = t.NetSessionXp,
            totalXpGained = t.TotalXpGained,
            xpPerHour = Math.Round(t.XpPerHour, 1),
            recentXpPerHour = Math.Round(t.RecentXpPerHour, 1),
            etaNextLevelMinutes = t.EtaNextLevelMinutes.HasValue ? Math.Round(t.EtaNextLevelMinutes.Value, 1) : (double?)null,
            sessionDeaths = t.SessionDeaths,
            totalDeaths = t.TotalDeaths,
            lastDeathUtc = t.LastDeathUtc,
            lastDeathArea = t.LastDeathArea,
            recentDeaths = t.RecentDeaths.Select(d => (object)new
            {
                utc = d.Utc,
                areaCode = d.AreaCode,
                level = d.Level,
                xpAtDeath = d.XpAtDeath,
            }).ToArray(),
            sessionStartedUtc = t.SessionStartedUtc,
            sessionWallSeconds = Math.Round(t.SessionWallSeconds, 1),
            sessionOnlineSeconds = Math.Round(t.SessionOnlineSeconds, 1),
            totalOnlineSeconds = Math.Round(t.TotalOnlineSeconds, 1),
            currentAreaSeconds = Math.Round(t.CurrentAreaSeconds, 1),
            clientUptimeSeconds = Math.Round(t.ClientUptimeSeconds, 1),
            lifePhase = t.LifePhase.ToString(),
        };
    }

    public object sanctum()
    {
        var sh = _ctx.Snap().SanctumHud ?? POE2Radar.Core.Game.SanctumHudSnapshot.Empty;
        return new
        {
            hasData = sh.HasData,
            honourCur = sh.HonourCur,
            honourMax = sh.HonourMax,
            honourPct = sh.HonourPct,
            sacredWater = sh.SacredWater,
            bronzeKeys = sh.BronzeKeys,
            silverKeys = sh.SilverKeys,
            goldKeys = sh.GoldKeys,
            afflictions = sh.Afflictions.ToArray(),
        };
    }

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

    public object stats()
    {
        var cm = _ctx.Snap().CharacterMemory ?? POE2Radar.Core.Game.CharacterMemorySnapshot.Empty;
        var xpProg = cm.HasData && cm.Level > 0
            ? POE2Radar.Core.Domain.ExperienceTable.ComputeProgress(cm.Level, cm.Experience)
            : default;
        return new
        {
            hasData = cm.HasData,
            name = cm.Name,
            level = cm.Level,
            experience = cm.Experience,
            xpPct = Math.Round(xpProg.ProgressPct, 2),
            strength = cm.Strength,
            dexterity = cm.Dexterity,
            intelligence = cm.Intelligence,
            maxLife = cm.MaxLife,
            maxMana = cm.MaxMana,
            maxEnergyShield = cm.MaxEnergyShield,
            maxSpirit = cm.MaxSpirit,
            fireRes = cm.FireResistance,
            coldRes = cm.ColdResistance,
            lightningRes = cm.LightningResistance,
            chaosRes = cm.ChaosResistance,
            armour = cm.ArmourRating,
            physDrPct = cm.EstimatedPhysReductionPct,
            evasionPct = cm.EvasionPct,
            blockPct = cm.BlockChancePct,
            deployedObjects = cm.DeployedObjectCount,
            questFlagBits = cm.CompletedQuestFlagBitsCount,
            waypointBits = cm.UnlockedWaypointBitsCount,
        };
    }

    public object[] buffs()
    {
        var cm = _ctx.Snap().CharacterMemory;
        if (cm is not { HasData: true })
            return Array.Empty<object>();
        return cm.ActiveBuffs.Select(b => (object)new
        {
            name = b.Name,
            maxTime = Math.Round(b.MaxTime, 2),
            timeLeft = Math.Round(b.TimeLeft, 2),
            charges = b.Charges,
            isPermanent = b.IsPermanent,
        }).ToArray();
    }

    public bool hasBuff(string nameFragment)
        => _ctx.Snap().CharacterMemory is { HasData: true } cm && cm.HasActiveBuff(nameFragment);

    public bool isLifeFlaskActive()
        => _ctx.Snap().CharacterMemory is { HasData: true, IsLifeFlaskActive: true };

    public bool isManaFlaskActive()
        => _ctx.Snap().CharacterMemory is { HasData: true, IsManaFlaskActive: true };

    public bool hasDangerousAilment()
        => _ctx.Snap().CharacterMemory is { HasData: true, HasDangerousAilment: true };

    public int deployedObjects()
        => _ctx.Snap().CharacterMemory is { HasData: true } cm ? cm.DeployedObjectCount : 0;

    public object[] skills()
    {
        var list = _ctx.Snap().CharacterMemory?.ActorSkills;
        if (list is not { Count: > 0 })
            return Array.Empty<object>();
        return list.Select(s => (object)new
        {
            skillId = s.SkillId,
            grantedEffectId = s.GrantedEffectId,
            actionType = s.ActionType,
            level = s.Level,
            castTimeMs = s.CastTimeMs,
        }).ToArray();
    }

    public object[] deployedMinions()
    {
        var list = _ctx.Snap().CharacterMemory?.DeployedObjects;
        if (list is not { Count: > 0 })
            return Array.Empty<object>();
        return list.Select(d => (object)new
        {
            skillId = d.SkillId,
            skillName = d.SkillName,
            objectId = d.ObjectId,
            instanceIndex = d.InstanceIndex,
        }).ToArray();
    }

    public object flasks()
    {
        var pinv = _ctx.Snap().PersistentInventory ?? POE2Radar.Core.Game.PersistentInventorySnapshot.Empty;
        return new
        {
            hasData = pinv.HasData,
            lifeUses = pinv.LifeFlaskUsesRemaining,
            manaUses = pinv.ManaFlaskUsesRemaining,
            hasUsableLife = pinv.HasUsableLifeFlask,
            hasUsableMana = pinv.HasUsableManaFlask,
            items = pinv.FlaskItems.Select(f => new
            {
                name = f.DisplayName,
                metadata = f.Metadata,
                currentCharges = f.CurrentCharges,
                maxCharges = f.MaxCharges,
                chargesPerUse = f.ChargesPerUse,
                usesRemaining = f.UsesRemaining,
                canUse = f.CanUseFlask,
            }).ToArray(),
        };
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
