using POE2Radar.Core.Time;

namespace POE2Radar.Core.Combat;

public readonly record struct SmartFlaskTelemetry(
    float HpPct,
    float ManaPct,
    float EsPct,
    bool IsDead,
    bool IsTown,
    int NearbyEnemies,
    bool BossNearby,
    bool InHazard);

public sealed record SmartFlaskDecision(
    bool ShouldUse,
    string Key,
    string Kind, // life_emergency | life_burst | life_combat | mana_emergency | mana_combat | guard | utility | none
    string Reason);

/// <summary>
/// Intelligent, burst-aware and recovery-aware flask &amp; guard skill manager.
/// Eliminates flask waste in town, prevents double-chugging while HP/Mana is already recovering,
/// and triggers instant panic/burst reactions on sudden heavy hits.
/// </summary>
public sealed class SmartFlaskManager
{
    private readonly IClock _clock;
    private readonly Queue<(DateTime AtUtc, float HpPct)> _hpWindow = new();

    private DateTime _lastLifeFlaskUtc = DateTime.MinValue;
    private float _hpAtLastLifeFlask = 100f;
    private DateTime _lastManaFlaskUtc = DateTime.MinValue;
    private float _manaAtLastManaFlask = 100f;
    private DateTime _lastGuardUtc = DateTime.MinValue;
    private readonly Dictionary<string, DateTime> _utilityLastUsedUtc = new(StringComparer.OrdinalIgnoreCase);

    public int LifeFlasksUsed { get; private set; }
    public int ManaFlasksUsed { get; private set; }
    public int UtilityFlasksUsed { get; private set; }
    public int GuardSkillsUsed { get; private set; }

    public SmartFlaskManager(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    public void Reset()
    {
        _hpWindow.Clear();
        _lastLifeFlaskUtc = DateTime.MinValue;
        _lastManaFlaskUtc = DateTime.MinValue;
        _lastGuardUtc = DateTime.MinValue;
        _utilityLastUsedUtc.Clear();
        LifeFlasksUsed = 0;
        ManaFlasksUsed = 0;
        UtilityFlasksUsed = 0;
        GuardSkillsUsed = 0;
    }

    public SmartFlaskDecision Evaluate(SmartFlaskPolicy policy, in SmartFlaskTelemetry t)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (!policy.Enabled || t.IsDead)
            return new SmartFlaskDecision(false, "", "none", "disabled_or_dead");

        var now = _clock.UtcNow;
        RecordHpSample(now, t.HpPct);
        var burstDropPct = ComputeRecentHpDrop(t.HpPct);

        // Never waste flasks inside town!
        if (t.IsTown)
            return new SmartFlaskDecision(false, "", "none", "in_town_suppressed");

        var inCombat = t.NearbyEnemies > 0 || t.BossNearby || t.InHazard || burstDropPct >= 3f;

        // 1) Guard skill on sharp HP drop or low HP in combat (does not consume flask charges!)
        if (!string.IsNullOrWhiteSpace(policy.GuardSkillKey)
            && inCombat
            && (t.HpPct <= policy.GuardTriggerHpPct || burstDropPct >= policy.LifeBurstDropPct)
            && (now - _lastGuardUtc).TotalMilliseconds >= Math.Max(500, policy.GuardCooldownMs))
        {
            _lastGuardUtc = now;
            GuardSkillsUsed++;
            return new SmartFlaskDecision(true, policy.GuardSkillKey, "guard", $"guard_hp={t.HpPct:F0}%_drop={burstDropPct:F0}%");
        }

        // 2) Smart Life Flask evaluation
        if (!string.IsNullOrWhiteSpace(policy.LifeFlaskKey))
        {
            var sinceLifeMs = (now - _lastLifeFlaskUtc).TotalMilliseconds;
            var lifeCdReady = sinceLifeMs >= Math.Max(300, policy.LifeMinCooldownMs);
            var isActivelyRecoveringLife = sinceLifeMs < policy.LifeRecoveryWindowMs && t.HpPct > _hpAtLastLifeFlask + 1.5f;

            // Emergency low HP always fires as soon as min cooldown clears (even during recovery window!)
            if (t.HpPct <= policy.LifeEmergencyHpPct && lifeCdReady)
            {
                MarkLifeUsed(now, t.HpPct);
                return new SmartFlaskDecision(true, policy.LifeFlaskKey, "life_emergency", $"emergency_hp={t.HpPct:F0}%");
            }

            // Sudden burst hit (e.g. >= 16% HP dropped in <= 500ms) while below 82% HP -> proactive drink!
            if (burstDropPct >= policy.LifeBurstDropPct && t.HpPct < 82f && lifeCdReady && !isActivelyRecoveringLife)
            {
                MarkLifeUsed(now, t.HpPct);
                return new SmartFlaskDecision(true, policy.LifeFlaskKey, "life_burst", $"burst_drop={burstDropPct:F0}%_hp={t.HpPct:F0}%");
            }

            // Combat threshold: only drink if not already healing from the previous flask
            if (inCombat && t.HpPct <= policy.LifeCombatHpPct && lifeCdReady && !isActivelyRecoveringLife)
            {
                MarkLifeUsed(now, t.HpPct);
                return new SmartFlaskDecision(true, policy.LifeFlaskKey, "life_combat", $"combat_hp={t.HpPct:F0}%");
            }

            // Out-of-combat safety floor (only when critically low and CombatOnly allows emergency top-up)
            if (!inCombat && !policy.CombatOnly && t.HpPct <= policy.LifeOutOfCombatHpPct && lifeCdReady && !isActivelyRecoveringLife)
            {
                MarkLifeUsed(now, t.HpPct);
                return new SmartFlaskDecision(true, policy.LifeFlaskKey, "life_out_of_combat", $"ooc_hp={t.HpPct:F0}%");
            }
        }

        // 3) Smart Mana Flask evaluation (combat only, suppresses double-chug while mana is rising)
        if (!string.IsNullOrWhiteSpace(policy.ManaFlaskKey) && (inCombat || t.ManaPct <= policy.ManaEmergencyPct))
        {
            var sinceManaMs = (now - _lastManaFlaskUtc).TotalMilliseconds;
            var manaCdReady = sinceManaMs >= Math.Max(400, policy.ManaMinCooldownMs);
            var isRecoveringMana = sinceManaMs < policy.ManaRecoveryWindowMs && t.ManaPct > _manaAtLastManaFlask + 2.0f;

            if (t.ManaPct <= policy.ManaEmergencyPct && manaCdReady)
            {
                MarkManaUsed(now, t.ManaPct);
                return new SmartFlaskDecision(true, policy.ManaFlaskKey, "mana_emergency", $"emergency_mana={t.ManaPct:F0}%");
            }
            if (inCombat && t.ManaPct <= policy.ManaCombatPct && manaCdReady && !isRecoveringMana)
            {
                MarkManaUsed(now, t.ManaPct);
                return new SmartFlaskDecision(true, policy.ManaFlaskKey, "mana_combat", $"combat_mana={t.ManaPct:F0}%");
            }
        }

        // 4) Utility Flasks (Boss / dense pack / hazard speed boost)
        if (inCombat && policy.UtilityFlasks is { Count: > 0 } utils)
        {
            for (int i = 0; i < utils.Count; i++)
            {
                var u = utils[i];
                if (!u.Enabled || string.IsNullOrWhiteSpace(u.Key)) continue;
                if (_utilityLastUsedUtc.TryGetValue(u.Key, out var lastU)
                    && (now - lastU).TotalMilliseconds < Math.Max(1000, u.CooldownMs))
                    continue;

                var trigger = (u.OnBossOnly && t.BossNearby)
                    || (!u.OnBossOnly && u.MinNearbyEnemies > 0 && t.NearbyEnemies >= u.MinNearbyEnemies)
                    || (u.TriggerWhenInHazard && t.InHazard)
                    || (u.TriggerHpBelowPct.HasValue && t.HpPct <= u.TriggerHpBelowPct.Value);
                if (!trigger) continue;

                _utilityLastUsedUtc[u.Key] = now;
                UtilityFlasksUsed++;
                return new SmartFlaskDecision(true, u.Key, "utility", $"utility:{u.Name}");
            }
        }

        return new SmartFlaskDecision(false, "", "none", inCombat ? "thresholds_ok" : "out_of_combat_save_charges");
    }

    private void MarkLifeUsed(DateTime now, float hpPct)
    {
        _lastLifeFlaskUtc = now;
        _hpAtLastLifeFlask = hpPct;
        LifeFlasksUsed++;
    }

    private void MarkManaUsed(DateTime now, float manaPct)
    {
        _lastManaFlaskUtc = now;
        _manaAtLastManaFlask = manaPct;
        ManaFlasksUsed++;
    }

    private void RecordHpSample(DateTime now, float hpPct)
    {
        _hpWindow.Enqueue((now, hpPct));
        while (_hpWindow.Count > 0 && (now - _hpWindow.Peek().AtUtc).TotalMilliseconds > 550)
            _hpWindow.Dequeue();
    }

    private float ComputeRecentHpDrop(float currentHpPct)
    {
        float maxRecent = currentHpPct;
        foreach (var (_, hp) in _hpWindow)
            if (hp > maxRecent) maxRecent = hp;
        return MathF.Max(0f, maxRecent - currentHpPct);
    }
}
