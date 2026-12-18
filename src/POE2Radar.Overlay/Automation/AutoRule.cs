using System.Text.Json;
using System.Text.Json.Serialization;

namespace POE2Radar.Overlay.Automation;

public sealed class AutoRule
{
    public string Name { get; set; } = "";
    public int Key { get; set; }
    public bool Enabled { get; set; } = true;
    public float CooldownSec { get; set; } = 1.0f;

    // Conditions (all non-null conditions must be true)
    public float? HpBelow { get; set; }
    public float? HpAbove { get; set; }
    public float? ManaBelow { get; set; }
    public float? ManaAbove { get; set; }
    public float? EsBelow { get; set; }
    public float? EsAbove { get; set; }
    public int? EnemiesNearby { get; set; }
    public int? EnemiesNearbyRadius { get; set; }
    public bool? BossNearby { get; set; }
    public float? WaitSec { get; set; }
    public int? RequireKeyHeld { get; set; }
    public bool? PlayerMoving { get; set; }

    // Runtime state (not persisted as active cooldowns across restarts)
    [JsonIgnore]
    public DateTime LastFired { get; set; } = DateTime.MinValue;

    [JsonIgnore]
    public DateTime? ConditionMetSince { get; set; }
}

public readonly record struct AutoRuleContext(
    float HpPct,
    float ManaPct,
    float EsPct,
    bool HasEs,
    bool PlayerMoving,
    Func<float, int> CountHostileMonsters,
    Func<float, bool> HasBossWithin,
    Func<int, bool> IsKeyHeld);

public sealed class AutoRuleEngine
{
    private readonly string _filePath;
    private readonly object _lock = new();
    private List<AutoRule> _rules = new();
    private volatile bool _enabled = true;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public bool Enabled { get => _enabled; set => _enabled = value; }

    public IReadOnlyList<AutoRule> Rules
    {
        get { lock (_lock) return _rules.ToList(); }
    }

    public AutoRuleEngine(string filePath)
    {
        _filePath = filePath;
        Load();
        if (_rules.Count == 0) LoadDefaults();
    }

    public bool Evaluate(AutoRule rule, float hpPct, float manaPct, int nearbyEnemies)
        => Evaluate(rule, new AutoRuleContext(
            HpPct: hpPct,
            ManaPct: manaPct,
            EsPct: 0f,
            HasEs: false,
            PlayerMoving: false,
            CountHostileMonsters: _ => nearbyEnemies,
            HasBossWithin: _ => false,
            IsKeyHeld: _ => false), DateTime.UtcNow);

    public bool Evaluate(AutoRule rule, in AutoRuleContext ctx, DateTime? utcNow = null)
    {
        if (!_enabled || !rule.Enabled || rule.Key <= 0)
        {
            rule.ConditionMetSince = null;
            return false;
        }

        var now = utcNow ?? DateTime.UtcNow;
        if ((now - rule.LastFired).TotalSeconds < rule.CooldownSec)
            return false;

        var met = CheckConditions(rule, in ctx);
        if (!met)
        {
            rule.ConditionMetSince = null;
            return false;
        }

        if (rule.WaitSec is > 0f)
        {
            rule.ConditionMetSince ??= now;
            if ((now - rule.ConditionMetSince.Value).TotalSeconds < rule.WaitSec.Value)
                return false;
        }

        return true;
    }

    private static bool CheckConditions(AutoRule rule, in AutoRuleContext ctx)
    {
        if (rule.HpBelow.HasValue && ctx.HpPct >= rule.HpBelow.Value) return false;
        if (rule.HpAbove.HasValue && ctx.HpPct <= rule.HpAbove.Value) return false;
        if (rule.ManaBelow.HasValue && ctx.ManaPct >= rule.ManaBelow.Value) return false;
        if (rule.ManaAbove.HasValue && ctx.ManaPct <= rule.ManaAbove.Value) return false;

        if (rule.EsBelow.HasValue)
        {
            if (!ctx.HasEs || ctx.EsPct >= rule.EsBelow.Value) return false;
        }
        if (rule.EsAbove.HasValue)
        {
            if (!ctx.HasEs || ctx.EsPct <= rule.EsAbove.Value) return false;
        }

        if (rule.EnemiesNearby.HasValue)
        {
            var radius = rule.EnemiesNearbyRadius is > 0 ? rule.EnemiesNearbyRadius.Value : 60f;
            if (ctx.CountHostileMonsters(radius) < rule.EnemiesNearby.Value) return false;
        }

        if (rule.BossNearby.HasValue)
        {
            var radius = rule.EnemiesNearbyRadius is > 0 ? rule.EnemiesNearbyRadius.Value : 80f;
            if (ctx.HasBossWithin(radius) != rule.BossNearby.Value) return false;
        }

        if (rule.RequireKeyHeld is > 0 && !ctx.IsKeyHeld(rule.RequireKeyHeld.Value))
            return false;

        if (rule.PlayerMoving.HasValue && ctx.PlayerMoving != rule.PlayerMoving.Value)
            return false;

        return true;
    }

    public void MarkFired(AutoRule rule, DateTime? utcNow = null)
    {
        rule.LastFired = utcNow ?? DateTime.UtcNow;
        rule.ConditionMetSince = null;
    }

    public void Add(AutoRule rule)
    {
        lock (_lock) _rules.Add(rule);
        Save();
    }

    public void Remove(int index)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _rules.Count) return;
            _rules.RemoveAt(index);
        }
        Save();
    }

    public void Update(int index, AutoRule rule)
    {
        lock (_lock)
        {
            if (index < 0 || index >= _rules.Count) return;
            rule.LastFired = _rules[index].LastFired;
            _rules[index] = rule;
        }
        Save();
    }

    public void Save()
    {
        try
        {
            List<AutoRule> snapshot;
            lock (_lock) snapshot = _rules.ToList();
            var dir = Path.GetDirectoryName(_filePath);
            if (dir != null) Directory.CreateDirectory(dir);
            File.WriteAllText(_filePath, JsonSerializer.Serialize(snapshot, Json));
        }
        catch { }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var loaded = JsonSerializer.Deserialize<List<AutoRule>>(File.ReadAllText(_filePath), Json);
            lock (_lock) _rules = loaded ?? new();
        }
        catch { lock (_lock) _rules = new(); }
    }

    private void LoadDefaults()
    {
        lock (_lock)
        {
            _rules =
            [
                new() { Name = "Life Flask", Key = 0x31, HpBelow = 50f, CooldownSec = 2.5f },
                new() { Name = "Mana Flask", Key = 0x32, ManaBelow = 30f, CooldownSec = 2.0f },
                new() { Name = "Guard Skill", Key = 0x52, HpBelow = 60f, EnemiesNearby = 3, CooldownSec = 4.0f, Enabled = false },
            ];
        }
        Save();
        Console.WriteLine($"  Loaded {_rules.Count} default auto-skill rules");
    }
}
