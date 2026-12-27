using System.Collections;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Combat;
using POE2Radar.Overlay.Input;
using POE2Radar.Overlay.Modules;
using POE2Radar.Overlay.Simulation;

#pragma warning disable IDE1006 // camelCase method names are intentional for JavaScript API ergonomics

namespace POE2Radar.Overlay.Scripting;

/// <summary>
/// JavaScript-facing <c>combat</c> API. All decision logic, hazard evasion, ranged kiting,
/// plugin hooks (<c>onDecide</c> / <c>onFlask</c>), skill-bar verification, lead aiming,
/// atomic execution feedback, and decision tracing delegate directly to the shared
/// <see cref="UnifiedCombatService"/> and <see cref="CombatConfigHub"/>.
/// </summary>
public sealed class CombatApi
{
    private readonly ScriptHostContext _ctx;
    private readonly PlayerApi _player;
    private readonly WorldApi _world;
    private readonly InputApi _input;
    private readonly UiApi _ui;
    private Func<IDictionary<string, object?>?, object>? _pickupNearby;
    private CombatEncounterReport? _lastReport;

    internal CombatApi(ScriptHostContext ctx, PlayerApi player, WorldApi world, InputApi input, UiApi ui)
    {
        _ctx = ctx;
        _player = player;
        _world = world;
        _input = input;
        _ui = ui;
    }

    internal void BindStepToward(Func<double, double, IDictionary<string, object?>?, object> _) { }

    internal void BindLoot(Func<IDictionary<string, object?>?, object> pickupNearby)
        => _pickupNearby = pickupNearby;

    internal CombatEncounterReport? LastReport => _lastReport;

    public object[] listStrategies()
    {
        return _ctx.CombatHub.Profiles.List().Select(p => new
        {
            id = p.Id,
            name = p.Name,
            nameZh = p.NameZh,
            archetype = p.Archetype.ToString(),
            className = p.ClassName,
            buildProfileId = p.BuildProfileId,
            customPluginName = p.CustomPluginName,
            forbidRollIntoMonsters = p.Range.ForbidRollIntoMonsters,
        }).ToArray();
    }

    public object getConfigStatus()
    {
        var p = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out var ver, out var src, out var plug);
        return new
        {
            profileId = p.Id,
            profileNameZh = p.NameZh,
            archetype = p.Archetype.ToString(),
            configVersion = ver,
            mode = _ctx.CombatHub.Mode.ToString(),
            source = src.ToString(),
            pluginName = plug,
            pluginDisabled = _ctx.CombatHub.PluginDisabled,
            loadDiagnostic = _ctx.CombatHub.LoadDiagnostic,
            effectiveTiming = "immediate_next_tick",
            preferredMinRange = p.Range.PreferredMinRange,
            preferredMaxRange = p.Range.PreferredMaxRange,
        };
    }

    public object useStrategy(string profileId)
    {
        var found = _ctx.CombatHub.Profiles.Get(profileId);
        if (found is null)
            return new { ok = false, reason = "strategy_not_found", id = profileId };

        _ctx.CombatHub.SetManualProfile(found.Id);
        _ctx.CombatSession.SessionOverrideProfile = found;
        _ctx.CombatSession.SessionOverrideSource = CombatConfigSource.ManualOverride;
        _ctx.CombatSession.LiveSkillBarRotation = null;
        _ctx.Log($"[COMBAT] 已切换职业战斗策略 [{found.NameZh}] ({found.Archetype}, 射程={found.Range.PreferredMinRange:F0}-{found.Range.PreferredMaxRange:F0}, 防滚入怪堆={found.Range.ForbidRollIntoMonsters})");
        return new { ok = true, id = found.Id, nameZh = found.NameZh, archetype = found.Archetype.ToString(), configVersion = _ctx.CombatHub.ConfigVersion };
    }

    public object usePlugin(string? pluginFileName)
    {
        var (ok, err, file) = _ctx.CombatHub.SetManualPlugin(pluginFileName);
        if (!ok)
            return new { ok = false, plugin = pluginFileName ?? "", error = err };

        _ctx.CombatSession.SessionPluginOverride = file;
        _ctx.CombatSession.SessionPluginExplicitlyCleared = string.IsNullOrEmpty(file);
        if (string.IsNullOrEmpty(file))
            return new { ok = true, plugin = "", cleared = true, configVersion = _ctx.CombatHub.ConfigVersion };

        var info = _ctx.CombatHub.Plugins.List().FirstOrDefault(p => string.Equals(p.FileName, file, StringComparison.OrdinalIgnoreCase));
        _ctx.Log($"[COMBAT] 已挂载自定义战斗插件: {info?.NameZh ?? file} ({file})");
        return new { ok = true, plugin = file, nameZh = info?.NameZh ?? file, configVersion = _ctx.CombatHub.ConfigVersion };
    }

    public object tickSmartFlask()
    {
        var s = _ctx.Snap();
        if (!s.InGame || (s.Vitals?.IsDead ?? false))
            return new { used = false, kind = "none", key = "", reason = "not_alive" };

        var profile = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out _);
        var monsters = _world.findMonsters(50);
        var hasBoss = monsters.Any(m => m.isBoss || m.rarity == "Unique");
        var isTown = (s.AreaCode ?? "").Contains("_town", StringComparison.OrdinalIgnoreCase);
        var inHaz = _world.inHazard(profile.Evasion.BaseHazardMargin);
        var dec = _ctx.CombatSession.Flasks.Evaluate(profile.Flasks, new SmartFlaskTelemetry(
            HpPct: (float)_player.hpPct(),
            ManaPct: (float)_player.manaPct(),
            EsPct: s.Vitals?.EsPct ?? 0f,
            IsDead: false,
            IsTown: isTown,
            NearbyEnemies: monsters.Length,
            BossNearby: hasBoss,
            InHazard: inHaz));

        if (!dec.ShouldUse)
            return new { used = false, kind = dec.Kind, key = "", reason = dec.Reason };

        if (!SendInputNative.TryParseKey(dec.Key, out var vk, out _))
            return new { used = false, kind = dec.Kind, key = dec.Key, reason = "invalid_key" };

        if (!_ctx.EnsureInputReady($"smartFlask:{dec.Kind}({dec.Key})", needsMouse: false))
            return new { used = false, kind = dec.Kind, key = dec.Key, reason = "not_focused" };

        var dRes = _ctx.Arbiter.ExecuteDetailed(InputPriority.Survival, inp => inp.Tap(vk, 35, _ctx.CancellationToken), _ctx.CancellationToken, requiresMouse: false);
        return new { used = dRes.Accepted, kind = dec.Kind, key = dec.Key, reason = dRes.Accepted ? dec.Reason : dRes.Reason };
    }

    internal void ApplyRotationProfile(
        string profileName,
        IReadOnlyList<CombatSkillSpec> rotation,
        float preferredMinRange,
        float preferredMaxRange,
        float kiteHpPct = 38f,
        int kiteCooldownMs = 1500,
        CombatConfigSource source = CombatConfigSource.BuildRecommendation)
    {
        // Respect manual lock priority when triggered by automatic build progression
        if (source == CombatConfigSource.BuildRecommendation
            && (_ctx.CombatHub.Mode == CombatConfigMode.ManualLocked
                || _ctx.CombatHub.ActiveSource == CombatConfigSource.ManualOverride
                || _ctx.CombatSession.SessionOverrideSource == CombatConfigSource.ManualOverride))
        {
            // Keep manual profile/plugin; only fill missing rotation if empty
            var manual = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out _);
            if (manual.Rotation.Count > 0)
                return;
        }

        var baseProfile = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out var activePlugin);
        var clone = new CombatStrategyProfile
        {
            Id = string.IsNullOrWhiteSpace(profileName) ? baseProfile.Id : profileName,
            Name = string.IsNullOrWhiteSpace(profileName) ? baseProfile.Name : profileName,
            NameZh = baseProfile.NameZh,
            Archetype = baseProfile.Archetype,
            ClassName = baseProfile.ClassName,
            BuildProfileId = baseProfile.BuildProfileId,
            CustomPluginName = activePlugin,
            Range = new CombatRangePolicy
            {
                EngageRadius = baseProfile.Range.EngageRadius,
                PreferredMinRange = Math.Clamp(preferredMinRange, 0f, 35f),
                PreferredMaxRange = Math.Clamp(preferredMaxRange, 12f, 65f),
                IdealBandMin = Math.Clamp(preferredMinRange, 0f, 35f),
                IdealBandMax = Math.Clamp(preferredMaxRange, 12f, 65f),
                KiteHpPct = Math.Clamp(kiteHpPct, 0f, 95f),
                KiteCooldownMs = Math.Clamp(kiteCooldownMs, 400, 10000),
                ForbidRollIntoMonsters = baseProfile.Range.ForbidRollIntoMonsters,
                MinLandingMonsterClearance = baseProfile.Range.MinLandingMonsterClearance,
                MaxAcceptableLandingEnemies = baseProfile.Range.MaxAcceptableLandingEnemies,
            },
            Evasion = baseProfile.Evasion,
            Flasks = baseProfile.Flasks,
            Progression = baseProfile.Progression,
            Rotation = rotation.Select(r => new CombatSkillRule
            {
                Name = r.Name,
                Key = r.Key,
                Role = r.Role,
                CooldownMs = r.CooldownMs,
                MinManaPct = r.MinManaPct,
                MinTargets = r.MinTargets,
                MaxRange = r.MaxRange,
                HoldMs = r.HoldMs,
                Priority = r.Priority,
                BossOrRareOnly = r.BossOrRareOnly,
                DeliveryKind = r.DeliveryKind,
                ProjectileSpeed = r.ProjectileSpeed,
                Enabled = true,
            }).ToList(),
        };

        _ctx.CombatSession.SessionOverrideProfile = clone;
        _ctx.CombatSession.SessionOverrideSource = source;
    }

    internal void ApplySkillRules(
        string profileName,
        IReadOnlyList<CombatSkillRule> rotation,
        float preferredMinRange,
        float preferredMaxRange,
        float kiteHpPct = 38f,
        int kiteCooldownMs = 1500,
        CombatConfigSource source = CombatConfigSource.BuildRecommendation)
    {
        if (source == CombatConfigSource.BuildRecommendation
            && (_ctx.CombatHub.Mode == CombatConfigMode.ManualLocked
                || _ctx.CombatHub.ActiveSource == CombatConfigSource.ManualOverride
                || _ctx.CombatSession.SessionOverrideSource == CombatConfigSource.ManualOverride))
        {
            var manual = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out _);
            if (manual.Rotation.Count > 0)
                return;
        }

        var baseProfile = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out var activePlugin);
        var clone = new CombatStrategyProfile
        {
            Id = string.IsNullOrWhiteSpace(profileName) ? baseProfile.Id : profileName,
            Name = string.IsNullOrWhiteSpace(profileName) ? baseProfile.Name : profileName,
            NameZh = baseProfile.NameZh,
            Archetype = baseProfile.Archetype,
            ClassName = baseProfile.ClassName,
            BuildProfileId = baseProfile.BuildProfileId,
            CustomPluginName = activePlugin,
            Range = new CombatRangePolicy
            {
                EngageRadius = baseProfile.Range.EngageRadius,
                PreferredMinRange = Math.Clamp(preferredMinRange, 0f, 35f),
                PreferredMaxRange = Math.Clamp(preferredMaxRange, 12f, 65f),
                IdealBandMin = Math.Clamp(preferredMinRange, 0f, 35f),
                IdealBandMax = Math.Clamp(preferredMaxRange, 12f, 65f),
                KiteHpPct = Math.Clamp(kiteHpPct, 0f, 95f),
                KiteCooldownMs = Math.Clamp(kiteCooldownMs, 400, 10000),
                ForbidRollIntoMonsters = baseProfile.Range.ForbidRollIntoMonsters,
                MinLandingMonsterClearance = baseProfile.Range.MinLandingMonsterClearance,
                MaxAcceptableLandingEnemies = baseProfile.Range.MaxAcceptableLandingEnemies,
            },
            Evasion = baseProfile.Evasion,
            Flasks = baseProfile.Flasks,
            Progression = baseProfile.Progression,
            Rotation = rotation.Select(r => new CombatSkillRule
            {
                Name = r.Name,
                Key = r.Key,
                Role = r.Role,
                CooldownMs = r.CooldownMs,
                MinManaPct = r.MinManaPct,
                MinTargets = r.MinTargets,
                MaxRange = r.MaxRange,
                HoldMs = r.HoldMs,
                Priority = r.Priority,
                BossOrRareOnly = r.BossOrRareOnly,
                CastWhileMoving = r.CastWhileMoving,
                Enabled = r.Enabled,
                DeliveryKind = r.DeliveryKind,
                ProjectileSpeed = r.ProjectileSpeed,
                SynergyGroup = r.SynergyGroup,
                SynergyRole = r.SynergyRole,
                SynergyMinSetups = r.SynergyMinSetups,
                SynergyMaxSetups = r.SynergyMaxSetups,
                SynergyExpiryMs = r.SynergyExpiryMs,
                SynergyMinDist = r.SynergyMinDist,
                SynergyMaxDist = r.SynergyMaxDist,
                RequiresTargetFrozen = r.RequiresTargetFrozen,
                SynergyFallbackKey = r.SynergyFallbackKey,
            }).ToList(),
        };

        _ctx.CombatSession.SessionOverrideProfile = clone;
        _ctx.CombatSession.SessionOverrideSource = source;
    }

    public object configure(IDictionary<string, object?>? cfg)
    {
        if (cfg is null) return getProfile();
        var cur = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out _);
        var name = ScriptHostContext.OptString(cfg, "profileName", cur.Id);
        var minR = (float)ScriptHostContext.OptDouble(cfg, "preferredMinRange", cur.Range.PreferredMinRange);
        var maxR = (float)ScriptHostContext.OptDouble(cfg, "preferredMaxRange", cur.Range.PreferredMaxRange);
        var kiteHp = (float)ScriptHostContext.OptDouble(cfg, "kiteHpPct", cur.Range.KiteHpPct);
        var kiteCd = ScriptHostContext.OptInt(cfg, "kiteCooldownMs", cur.Range.KiteCooldownMs);

        List<CombatSkillSpec> rot;
        if (cfg.TryGetValue("rotation", out var rotObj) && rotObj is not null)
        {
            rot = ParseRotationSpecs(rotObj);
        }
        else if (cfg.TryGetValue("skills", out var skillsObj) && skillsObj is not null)
        {
            var keys = ScriptHostContext.OptStringArray(cfg, "skills", ["Q", "RMB"]);
            rot = BuildRotationFromKeys(keys, ScriptHostContext.OptInt(cfg, "attackHoldMs", 90));
        }
        else
        {
            rot = cur.Rotation.Select(r => new CombatSkillSpec(r.Name, r.Key, r.Role, r.CooldownMs, r.MinManaPct, r.MinTargets, r.MaxRange, r.HoldMs, r.Priority, r.BossOrRareOnly, r.DeliveryKind, r.ProjectileSpeed)).ToList();
        }

        _ctx.CombatSession.LiveSkillBarRotation = null;
        ApplyRotationProfile(name, rot, minR, maxR, kiteHp, kiteCd, CombatConfigSource.ManualOverride);
        _ctx.Log($"[COMBAT] 已加载战斗配置 [{name}]: 技能数={rot.Count}, 射程={minR:F0}-{maxR:F0}, 风筝血线={kiteHp:F0}%");
        return getProfile();
    }

    public object getProfile()
    {
        var p = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out var ver, out var src, out var plug);
        return new
        {
            profileName = p.Id,
            configVersion = ver,
            source = src.ToString(),
            pluginName = plug,
            preferredMinRange = p.Range.PreferredMinRange,
            preferredMaxRange = p.Range.PreferredMaxRange,
            kiteHpPct = p.Range.KiteHpPct,
            kiteCooldownMs = p.Range.KiteCooldownMs,
            rotation = p.Rotation.Select(s => new
            {
                name = s.Name,
                key = s.Key,
                role = s.Role,
                cooldownMs = s.CooldownMs,
                minManaPct = s.MinManaPct,
                minTargets = s.MinTargets,
                maxRange = s.MaxRange,
                holdMs = s.HoldMs,
                priority = s.Priority,
                bossOrRareOnly = s.BossOrRareOnly,
            }).ToArray(),
        };
    }

    // Exact metadata + area. Always return copies: scripts must not mutate the shared catalog.
    public object[] getBossMoves(string metadata, string? areaCode = null)
    {
        var form = BossMoveCatalog.Find(areaCode ?? _ctx.Snap().AreaCode, metadata);
        if (form == null) return [];
        return form.Skills.Select(s => new
        {
            id = s.Id, kind = s.Kind, estimatedShape = s.EstimatedShape,
            types = s.Types.ToArray(), flags = s.Flags?.ToArray() ?? [],
            attackMs = s.AttackMs, castMs = s.CastMs, cooldownMs = s.CooldownMs, attackDamagePct = s.AttackDamagePct,
        }).ToArray();
    }

    public object[] getLastTraces(int maxCount = 30)
    {
        var all = _ctx.CombatSession.SnapshotTraces();
        return all.Skip(Math.Max(0, all.Count - Math.Clamp(maxCount, 1, 200))).Select(t => new
        {
            tickSeq = t.TickSeq,
            virtualMs = t.VirtualMs,
            caller = t.Caller,
            profileId = t.ProfileId,
            configVersion = t.ConfigVersion,
            routineName = t.RoutineName,
            pluginName = t.PluginName,
            source = t.BindingSource.ToString(),
            targetId = t.PrimaryTargetId,
            targetDist = t.PrimaryTargetDist,
            kind = t.ChosenKind.ToString(),
            key = t.ChosenKey,
            reason = t.ChosenReason,
            movementInitiator = t.MovementInitiator,
            dispatchAccepted = t.Dispatch?.Accepted ?? false,
            dispatchOutcome = t.Dispatch?.Outcome.ToString() ?? "None",
            hazardState = t.HazardState,
            snapshotAgeMs = t.SnapshotAgeMs,
            subsequentEvidence = t.SubsequentEvidence,
        }).ToArray();
    }

    public object dodgeHazard(IDictionary<string, object?>? opts = null)
    {
        var safetyMargin = (float)ScriptHostContext.OptDouble(opts, "safetyMargin", 3.5);
        var s = _ctx.Snap();
        if (!s.InGame || (s.Vitals?.IsDead ?? false))
            return new { dodged = false, reason = "not_alive", hazard = "", targetX = 0.0, targetY = 0.0 };

        var wm = new WorldModel(_ctx.Clock);
        wm.Update(new WorldFrameInput(true, new AreaIdentity(s.AreaCode ?? "", s.AreaHash), s.AreaLevel,
            s.PlayerGrid, s.Vitals, s.Entities, s.Landmarks, s.Terrain, s.NpcDialog, s.Quests, s.ResurrectDialog));
        if (!wm.IsStandingInHazard(safetyMargin, out var trigger))
            return new { dodged = false, reason = "safe", hazard = "", targetX = 0.0, targetY = 0.0 };

        var spec = new CombatEngagementSpec(
            Caller: "combat.dodgeHazard",
            IsBossEncounter: false,
            EngageRadius: 0f,
            AllowChase: false,
            DodgeHazards: true,
            AutoResurrect: false,
            OverrideHazardMargin: safetyMargin);

        var tick = _ctx.CombatService.EvaluateSingleTick(
            s, wm, _ctx.Arbiter, spec, _ctx.CombatSession, _ctx.Runtime,
            _ctx.DryRun, disableAutoFlask: true, _ctx.CancellationToken,
            ensureFocused: EnsureCombatInputReady, log: _ctx.Log);

        return new
        {
            dodged = tick.DodgedHazard,
            reason = tick.DodgedHazard ? tick.Trace.MovementInitiator : tick.Summary,
            hazard = trigger.ShortName,
            targetX = 0.0,
            targetY = 0.0,
            dispatchOutcome = tick.Dispatch?.Outcome.ToString() ?? "None",
        };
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
        if (!_ctx.EnsureInputReady($"attack key={skillKey} @ screen({sp.screenX},{sp.screenY})", needsMouse: true))
            return false;

        uint? targetId = entity is ScriptEntity se ? se.id : null;
        var intentSink = _ctx.Runtime as ISimActionIntentSink;
        var actionId = ++_ctx.CombatSession.ActionSeq;
        var intent = new StrictActionIntent(actionId, targetId, skillKey, null, "combat.attack");

        var dRes = _ctx.Arbiter.ExecuteDetailed(InputPriority.Combat, inp =>
        {
            intentSink?.SetPendingIntent(intent);
            try
            {
                if (mb is { } btn)
                    inp.MouseClick(sp.screenX, sp.screenY, btn, holdMs, _ctx.CancellationToken);
                else
                {
                    inp.MouseMove(sp.screenX, sp.screenY);
                    inp.Tap(vk, holdMs, _ctx.CancellationToken);
                }
            }
            finally
            {
                intentSink?.ClearPendingIntent();
            }
        }, _ctx.CancellationToken, actionId);

        if (dRes.Accepted)
            _ctx.CombatSession.SkillLastUsedUtc[skillKey] = _ctx.Clock.UtcNow;
        return dRes.Accepted;
    }

    public bool castSkill(string roleOrKey, object? entity = null)
    {
        var profile = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out _, out _, out _);
        var spec = profile.Rotation.FirstOrDefault(r =>
            string.Equals(r.Role, roleOrKey, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.Name, roleOrKey, StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.Key, roleOrKey, StringComparison.OrdinalIgnoreCase));

        var key = spec?.Key ?? roleOrKey;
        var holdMs = spec?.HoldMs ?? 85;
        if (spec is { Role: "buff" } || entity is null)
        {
            if (!SendInputNative.TryParseKey(key, out var vk, out var mb)) return false;
            var needsMouse = mb is not null;
            if (!_ctx.EnsureInputReady($"castSkill {roleOrKey} key={key}", needsMouse: needsMouse)) return false;
            var dRes = _ctx.Arbiter.ExecuteDetailed(InputPriority.Combat, inp =>
            {
                if (mb is { } btn)
                {
                    var s = _ctx.Snap();
                    inp.MouseClick(s.WindowX + s.WindowWidth / 2, s.WindowY + s.WindowHeight / 2, btn, holdMs, _ctx.CancellationToken);
                }
                else
                {
                    inp.Tap(vk, holdMs, _ctx.CancellationToken);
                }
            }, _ctx.CancellationToken, requiresMouse: needsMouse);
            if (dRes.Accepted) _ctx.CombatSession.SkillLastUsedUtc[key] = _ctx.Clock.UtcNow;
            return dRes.Accepted;
        }

        return attack(entity, key, holdMs);
    }

    public object clearNearby(IDictionary<string, object?>? opts = null)
    {
        var radius = (float)ScriptHostContext.OptDouble(opts, "radius", ScriptHostContext.OptDouble(opts, "combatRadius", 45));
        var timeoutMs = ScriptHostContext.OptInt(opts, "combatTimeoutMs", ScriptHostContext.OptInt(opts, "timeoutMs", 15000));
        var holdMs = opts is not null && opts.ContainsKey("attackHoldMs") ? ScriptHostContext.OptInt(opts, "attackHoldMs", 85) : (int?)null;
        var kiteHp = opts is not null && opts.ContainsKey("kiteHpPct") ? (float)ScriptHostContext.OptDouble(opts, "kiteHpPct", 38) : (float?)null;
        var minR = opts is not null && opts.ContainsKey("preferredMinRange") ? (float)ScriptHostContext.OptDouble(opts, "preferredMinRange", 12) : (float?)null;
        var maxR = opts is not null && opts.ContainsKey("preferredMaxRange") ? (float)ScriptHostContext.OptDouble(opts, "preferredMaxRange", 42) : (float?)null;
        var autoRes = ScriptHostContext.OptBool(opts, "autoResurrect", true);
        var dodgeHaz = ScriptHostContext.OptBool(opts, "dodgeHazards", true);
        var caller = ScriptHostContext.OptString(opts, "caller", "combat.clearNearby");

        var spec = new CombatEngagementSpec(
            Caller: caller,
            IsBossEncounter: false,
            EngageRadius: radius,
            AllowChase: true,
            DodgeHazards: dodgeHaz,
            AutoResurrect: autoRes,
            TimeoutMs: timeoutMs,
            OverrideMinRange: minR,
            OverrideMaxRange: maxR,
            OverrideKiteHpPct: kiteHp,
            OverrideHoldMs: holdMs);

        var res = _ctx.CombatService.RunEncounterLoop(
            _ctx.Runtime, _ctx.Arbiter, spec, _ctx.CombatSession,
            _ctx.DryRun, disableAutoFlask: _ctx.TestGuard is not null, _ctx.CancellationToken,
            ensureFocused: EnsureCombatInputReady,
            log: _ctx.Log,
            onAutoResurrect: () => _ui.clickResurrect());

        var remaining = _world.findMonsters(radius).Length;
        var cfg = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out var cfgVer, out _, out var plug);

        return new
        {
            cleared = res.Outcome == CombatEncounterOutcome.AreaCleared || remaining == 0,
            killed = res.ConfirmedKills, // Honest confirmed observed deaths (NEVER seenIds.Count!)
            remaining,
            swings = res.AttacksDispatched,
            attacksRejected = res.AttacksRejected,
            kites = res.KitesExecuted,
            dodged = res.HazardsDodgedConfirmed,
            hazardsDodgeRequested = res.HazardsDodgeRequested,
            hazardsDodgeDispatched = res.HazardsDodgeDispatched,
            hazardsDodgeDisplaced = res.HazardsDodgeDisplaced,
            hazardsDodgedConfirmed = res.HazardsDodgedConfirmed,
            hazardsDodgeFailedHit = res.HazardsDodgeFailedHit,
            hazardsDodgeUnconfirmed = res.HazardsDodgeUnconfirmed,
            lastSkill = res.LastSkillUsed,
            reason = res.Reason,
            outcome = res.Outcome.ToString(),
            noSkillReason = res.LastNoSkillReason ?? "",
            profileId = cfg.Id,
            configVersion = cfgVer,
            pluginName = plug,
        };
    }

    public void setAutoRules(bool enabled)
    {
        if (enabled && !_ctx.AllowSideEffect("combat.setAutoRules", "enable independent AutoRuleEngine"))
            return;
        _ctx.Runtime.AutoRulesEnabled = enabled;
    }

    public bool isAutoRulesEnabled() => _ctx.Runtime.AutoRulesEnabled;

    public object getBossStrategy(object? patternOrEntity = null)
    {
        var s = _ctx.Snap();
        string key = "";
        if (patternOrEntity is ScriptEntity se) key = se.metadata;
        else if (patternOrEntity is string str) key = str;
        else
        {
            var nearestBoss = _world.findBosses(240).FirstOrDefault();
            if (nearestBoss is not null) key = nearestBoss.metadata;
        }
        var p = BossStrategyRegistry.Match(key, s.AreaCode);
        return FormatBossProfile(p);
    }

    public object? getLastAnalysis() => _lastReport is null ? null : FormatEncounterReport(_lastReport);

    public object fightBoss(object? patternOrEntity = null, IDictionary<string, object?>? opts = null)
    {
        var searchRadius = (float)ScriptHostContext.OptDouble(opts, "searchRadius", 220);
        var timeoutMs = ScriptHostContext.OptInt(opts, "timeoutMs", ScriptHostContext.OptInt(opts, "combatTimeoutMs", 30000));
        var autoRes = ScriptHostContext.OptBool(opts, "autoResurrect", true);
        var dodgeHaz = ScriptHostContext.OptBool(opts, "dodgeHazards", true);
        var holdMs = opts is not null && opts.ContainsKey("attackHoldMs") ? ScriptHostContext.OptInt(opts, "attackHoldMs", 85) : (int?)null;
        var caller = ScriptHostContext.OptString(opts, "caller", "combat.fightBoss");

        uint? lockedId = patternOrEntity is ScriptEntity se ? se.id : null;
        string? pattern = patternOrEntity is string pat && !string.IsNullOrWhiteSpace(pat) ? pat : null;

        var spec = new CombatEngagementSpec(
            Caller: caller,
            IsBossEncounter: true,
            LockedTargetId: lockedId,
            TargetPattern: pattern,
            EngageRadius: 60f,
            AllowChase: true,
            DodgeHazards: dodgeHaz,
            AutoResurrect: autoRes,
            TimeoutMs: timeoutMs,
            OverrideHoldMs: holdMs,
            SearchRadius: searchRadius);

        var s0 = _ctx.Snap();
        var res = _ctx.CombatService.RunEncounterLoop(
            _ctx.Runtime, _ctx.Arbiter, spec, _ctx.CombatSession,
            _ctx.DryRun, disableAutoFlask: _ctx.TestGuard is not null, _ctx.CancellationToken,
            ensureFocused: EnsureCombatInputReady,
            log: _ctx.Log,
            onAutoResurrect: () => _ui.clickResurrect());

        if (res.BossProfile is null)
            return new { defeated = false, confirmedKilled = false, reason = res.Reason, outcome = res.Outcome.ToString(), report = (object?)null };

        var durationSec = Math.Max(0.1, res.ElapsedSec);
        var hpDelta = Math.Max(0.0, res.StartBossHpPct - res.EndBossHpPct);
        var hpPerSec = Math.Round(hpDelta / durationSec, 2);
        var playerDied = res.Outcome == CombatEncounterOutcome.PlayerDied;

        var (diagnosis, gearTips) = DiagnoseEncounter(
            res.BossProfile, durationSec, hpPerSec, res.MinPlayerHpPct,
            res.BurstHitsTaken, res.HazardsDodgedConfirmed, res.HazardsDodgeFailedHit, res.AttacksDispatched,
            res.BasicFallbackSwings, playerDied, res.ConfirmedKilled);

        var report = new CombatEncounterReport(
            TimestampUtc: _ctx.Clock.UtcNow,
            AreaCode: s0.AreaCode ?? "",
            TargetName: res.BossShortName,
            BossProfileId: res.BossProfile.Id,
            BossNameZh: res.BossProfile.NameZh,
            DurationSec: Math.Round(durationSec, 1),
            StartBossHpPct: res.StartBossHpPct,
            EndBossHpPct: res.EndBossHpPct,
            BossHpPerSec: hpPerSec,
            MinPlayerHpPct: res.MinPlayerHpPct,
            BurstHitsTaken: res.BurstHitsTaken,
            HazardsDodged: res.HazardsDodged,
            KitesPerformed: res.KitesExecuted,
            OrbitMoves: res.OrbitMovesExecuted,
            TotalSwings: res.AttacksDispatched,
            BasicFallbackSwings: res.BasicFallbackSwings,
            PlayerDied: playerDied,
            TargetDefeated: res.ConfirmedKilled,
            OutcomeReason: res.Reason,
            DiagnosisZh: diagnosis,
            GearRecommendationsZh: gearTips);

        _lastReport = report;
        _ctx.Storage.SetState("combat_last_boss_report",
            $"{report.BossNameZh} | {report.OutcomeReason} | {report.DurationSec}s | DPS={report.BossHpPerSec}%/s | minHP={report.MinPlayerHpPct}% | dodged={report.HazardsDodged} | {string.Join("；", report.DiagnosisZh)}");

        _ctx.Log($"[BOSS-ANALYSIS] {report.BossNameZh} 战报: 结果={report.OutcomeReason}, 耗时={report.DurationSec}s, Boss血量={report.StartBossHpPct}%->{report.EndBossHpPct}% ({report.BossHpPerSec}%/s), 最低血线={report.MinPlayerHpPct}%, 躲技能={report.HazardsDodged}次, 环绕={report.OrbitMoves}次");
        var emptyFlaskNote = res.FirstEmptyLifeFlaskSec.HasValue ? $", 首次空血瓶={res.FirstEmptyLifeFlaskSec.Value:F1}s" : "";
        _ctx.Log($"[BOSS-UNDODGED] 未躲掉技能统计 (受击={res.TotalUndodgedHits}次, 累计掉血=-{res.TotalDamageTaken}HP, 喝血瓶={res.LifeFlasksUsed}次{emptyFlaskNote}): {res.UndodgedHitsSummary}");
        if (diagnosis.Length > 0) _ctx.Log($"[BOSS-DIAG] 战斗诊断: {string.Join(" | ", diagnosis)}");
        if (gearTips.Length > 0) _ctx.Log($"[BOSS-GEAR] 装备/构筑建议: {string.Join(" | ", gearTips)}");

        var cfg = _ctx.CombatService.ResolveEffectiveProfile(_ctx.CombatSession, out var cfgVer, out _, out var plug);

        // Post-Boss auto-loot sweep: wait on live PoE2 for Boss death animation + loot fountain + QuestItem drops
        // (e.g. Rust King 3rd Rune takes ~2.5-3.5s after kill!), aborting immediately if a hazard appears.
        object? postKillLoot = null;
        var autoLootAfterKill = ScriptHostContext.OptBool(opts, "autoLootAfterKill", true);
        if (res.ConfirmedKilled && autoLootAfterKill && !_ctx.DryRun && _pickupNearby is not null)
        {
            if (_ctx.IsLiveNativeInput)
            {
                var settleDeadline = _ctx.Clock.UtcNow.AddMilliseconds(3800);
                var sawFirstDrop = false;
                while (_ctx.Clock.UtcNow < settleDeadline)
                {
                    _ctx.CancellationToken.ThrowIfCancellationRequested();
                    var cur = _ctx.Snap();
                    if (!cur.InGame || cur.AreaHash != s0.AreaHash || _player.isDead() || _world.inHazard())
                        break;
                    var hasDrop = (cur.GroundLabels is { Count: > 0 })
                        || cur.Entities.Any(e => e.Category == Poe2Live.EntityCategory.Loot && e.IsTargetable
                            && (e.Grid - cur.PlayerGrid).Length() <= 75f);
                    if (hasDrop)
                    {
                        sawFirstDrop = true;
                        // Give remaining fountain & QuestItem drops 650ms to finish landing after first label appears
                        _ctx.Sleep(650);
                        break;
                    }
                    _ctx.Sleep(180);
                }
                if (!sawFirstDrop && !_player.isDead() && !_world.inHazard())
                    _ctx.Sleep(350);
            }

            if (!_player.isDead() && !_world.inHazard() && _ctx.Snap().AreaHash == s0.AreaHash)
            {
                postKillLoot = _pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["maxDist"] = 72.0,
                    ["maxItems"] = 14,
                    ["dangerRadius"] = 22.0,
                    ["timeoutMs"] = 11_000,
                });

                // Second quick sweep if delayed QuestItem/fountain drops landed while picking up the first batch
                if (_ctx.IsLiveNativeInput && !_player.isDead() && !_world.inHazard() && _ctx.Snap().AreaHash == s0.AreaHash)
                {
                    _ctx.Sleep(450);
                    var postSnap = _ctx.Snap();
                    var stillHasDrop = (postSnap.GroundLabels is { Count: > 0 })
                        || postSnap.Entities.Any(e => e.Category == Poe2Live.EntityCategory.Loot && e.IsTargetable
                            && (e.Grid - postSnap.PlayerGrid).Length() <= 72f);
                    if (stillHasDrop)
                    {
                        _pickupNearby(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["maxDist"] = 72.0,
                            ["maxItems"] = 10,
                            ["dangerRadius"] = 22.0,
                            ["timeoutMs"] = 8_000,
                        });
                    }
                }
            }
        }

        return new
        {
            defeated = res.ConfirmedKilled,
            confirmedKilled = res.ConfirmedKilled,
            reason = res.Reason,
            outcome = res.Outcome.ToString(),
            attacksDispatched = res.AttacksDispatched,
            attacksRejected = res.AttacksRejected,
            hazardsDodgeRequested = res.HazardsDodgeRequested,
            hazardsDodgeDispatched = res.HazardsDodgeDispatched,
            hazardsDodgeDisplaced = res.HazardsDodgeDisplaced,
            hazardsDodgedConfirmed = res.HazardsDodgedConfirmed,
            hazardsDodgeFailedHit = res.HazardsDodgeFailedHit,
            hazardsDodgeUnconfirmed = res.HazardsDodgeUnconfirmed,
            totalUndodgedHits = res.TotalUndodgedHits,
            totalDamageTaken = res.TotalDamageTaken,
            lifeFlasksUsed = res.LifeFlasksUsed,
            firstEmptyLifeFlaskSec = res.FirstEmptyLifeFlaskSec,
            undodgedHitsSummary = res.UndodgedHitsSummary,
            profileId = cfg.Id,
            configVersion = cfgVer,
            pluginName = plug,
            strategy = FormatBossProfile(res.BossProfile),
            report = FormatEncounterReport(report),
            loot = postKillLoot,
        };
    }

    private bool EnsureCombatInputReady(string desc)
    {
        var keyboardOnly = desc.StartsWith("smart_flask:", StringComparison.Ordinal)
            || desc.StartsWith("plugin_flask:", StringComparison.Ordinal)
            || desc.StartsWith("buff:", StringComparison.Ordinal);
        return _ctx.EnsureInputReady(desc, needsMouse: !keyboardOnly);
    }

    private static (string[] Diagnosis, string[] GearTips) DiagnoseEncounter(
        BossTacticalProfile profile, double durationSec, double bossHpPerSec, double minPlayerHpPct,
        int burstHits, int hazardsDodgedConfirmed, int hazardsDodgeFailedHit, int totalSwings, int basicFallbackSwings, bool playerDied, bool defeated)
    {
        var diag = new List<string>();
        var gear = new List<string>();
        if (playerDied || burstHits >= 2 || minPlayerHpPct < 30.0)
        {
            var elemZh = profile.PrimaryElement switch { "Cold" => "冰霜抗性", "Fire" => "火焰抗性", "Lightning" => "闪电抗性", "Chaos" => "混沌抗性", _ => "护甲/闪避与最大生命" };
            diag.Add(playerDied ? $"角色阵亡（受重击 {burstHits} 次，最低血线 {minPlayerHpPct:F0}%），主要伤害属性为 {profile.PrimaryElement}" : $"生存压力偏高（最低血线 {minPlayerHpPct:F0}%，吃重击 {burstHits} 次）");
            gear.Add($"优先补足 {elemZh} 与最大生命值；{profile.GearTipZh}");
        }
        if (!defeated && durationSec >= 8.0 && bossHpPerSec < 1.8)
        {
            diag.Add($"对 Boss 输出偏低（仅 {bossHpPerSec:F2}% 血量/秒），战线拉长导致容错降低");
            gear.Add("优先更换当前等级高点伤/高攻速主武器，并确认主力技能已连接辅助宝石");
        }
        if (totalSwings >= 4 && basicFallbackSwings * 100.0 / totalSwings >= 35.0)
        {
            diag.Add($"魔力不足比例偏高（{basicFallbackSwings}/{totalSwings} 次被迫降级为普攻兜底）");
            gear.Add("建议升级魔力药剂、补充回蓝/击杀回蓝词缀或降低连招技能蓝耗");
        }
        if (hazardsDodgeFailedHit > 0)
            diag.Add($"有 {hazardsDodgeFailedHit} 次危险躲避仍被命中（地形受限或位移不足）");
        else if (hazardsDodgedConfirmed >= 3)
            diag.Add($"成功躲避 {hazardsDodgedConfirmed} 次地面危险技能，保持高机动移速鞋可进一步降低吃技能概率");
        if (diag.Count == 0 && defeated)
            diag.Add($"战斗节奏健康（耗时 {durationSec:F1}s，最低血线 {minPlayerHpPct:F0}%，输出 {bossHpPerSec:F2}%/s）");
        return (diag.ToArray(), gear.ToArray());
    }

    private static object FormatBossProfile(BossTacticalProfile p) => new
    {
        id = p.Id, name = p.Name, nameZh = p.NameZh, act = p.Act,
        preferredMinRange = p.PreferredMinRange, preferredMaxRange = p.PreferredMaxRange,
        kiteHpPct = p.KiteHpPct, hazardMarginBonus = p.HazardMarginBonus,
        orbitStrafe = p.OrbitStrafe, prioritizeAdds = p.PrioritizeAdds,
        orbitIntervalMs = p.OrbitIntervalMs, primaryElement = p.PrimaryElement,
        tacticalNoteZh = p.TacticalNoteZh, gearTipZh = p.GearTipZh,
    };

    private static object FormatEncounterReport(CombatEncounterReport r) => new
    {
        timestampUtc = r.TimestampUtc.ToString("O"), areaCode = r.AreaCode, targetName = r.TargetName,
        bossProfileId = r.BossProfileId, bossNameZh = r.BossNameZh, durationSec = r.DurationSec,
        startBossHpPct = r.StartBossHpPct, endBossHpPct = r.EndBossHpPct, bossHpPerSec = r.BossHpPerSec,
        minPlayerHpPct = r.MinPlayerHpPct, burstHitsTaken = r.BurstHitsTaken, hazardsDodged = r.HazardsDodged,
        kitesPerformed = r.KitesPerformed, orbitMoves = r.OrbitMoves, totalSwings = r.TotalSwings,
        basicFallbackSwings = r.BasicFallbackSwings, playerDied = r.PlayerDied, targetDefeated = r.TargetDefeated,
        outcomeReason = r.OutcomeReason, diagnosisZh = r.DiagnosisZh, gearRecommendationsZh = r.GearRecommendationsZh,
    };

    private static List<CombatSkillSpec> BuildRotationFromKeys(string[] keys, int holdMs)
    {
        var list = new List<CombatSkillSpec>();
        for (int i = 0; i < keys.Length; i++)
        {
            var k = keys[i];
            if (string.IsNullOrWhiteSpace(k)) continue;
            var role = i == 0 && keys.Length > 1 ? "combo" : "clear";
            var cd = role == "combo" ? 2400 : 0;
            list.Add(new CombatSkillSpec($"Skill_{k}", k, role, CooldownMs: cd, MinManaPct: role == "combo" ? 10f : 6f, HoldMs: holdMs, Priority: role == "combo" ? 75 : 60));
        }
        return list;
    }

    private static List<CombatSkillSpec> ParseRotationSpecs(object rotObj)
    {
        var list = new List<CombatSkillSpec>();
        if (rotObj is not IEnumerable seq || rotObj is string) return list;
        foreach (var item in seq)
        {
            if (item is IDictionary<string, object?> map)
            {
                var key = ScriptHostContext.OptString(map, "key", "");
                if (string.IsNullOrWhiteSpace(key)) continue;
                var name = ScriptHostContext.OptString(map, "name", key);
                var role = ScriptHostContext.OptString(map, "role", "clear");
                var cd = ScriptHostContext.OptInt(map, "cooldownMs", 0);
                var minMana = (float)ScriptHostContext.OptDouble(map, "minManaPct", 0);
                var minTargets = ScriptHostContext.OptInt(map, "minTargets", 1);
                var maxRange = (float)ScriptHostContext.OptDouble(map, "maxRange", 46);
                var holdMs = ScriptHostContext.OptInt(map, "holdMs", 85);
                var priority = ScriptHostContext.OptInt(map, "priority", 50);
                var bossOnly = ScriptHostContext.OptBool(map, "bossOrRareOnly", false);
                var delivRaw = ScriptHostContext.OptString(map, "deliveryKind", "");
                var deliv = Enum.TryParse<SkillDeliveryKind>(delivRaw, ignoreCase: true, out var parsedDeliv)
                    ? parsedDeliv
                    : SkillDeliveryKind.Unknown;
                var projSpd = (float)ScriptHostContext.OptDouble(map, "projectileSpeed", 0);
                list.Add(new CombatSkillSpec(name, key, role, cd, minMana, minTargets, maxRange, holdMs, priority, bossOnly, deliv, projSpd));
            }
            else if (item is string s && !string.IsNullOrWhiteSpace(s))
            {
                list.Add(new CombatSkillSpec(s, s, "clear"));
            }
        }
        return list;
    }
}
