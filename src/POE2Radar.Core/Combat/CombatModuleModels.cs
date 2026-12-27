using System.Text.Json.Serialization;

namespace POE2Radar.Core.Combat;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CombatArchetype
{
    RangedKite,
    SpellCaster,
    MeleeBruiser,
    MinionSummoner,
    DotMobility,
    Custom,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkillAimMode
{
    Auto = 0,
    HoverEntityLock = 1,
    BallisticLead = 2,
    GroundAoE = 3,
}

public sealed class CombatSkillRule
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "RMB";
    public string Role { get; set; } = "clear"; // clear | single | combo | burst | buff | movement | basic
    public int CooldownMs { get; set; }
    public float MinManaPct { get; set; }
    public int MinTargets { get; set; } = 1;
    public float MaxRange { get; set; } = 44f;
    public int HoldMs { get; set; } = 85;
    public int Priority { get; set; } = 50;
    public bool BossOrRareOnly { get; set; }
    public bool CastWhileMoving { get; set; }
    public bool Enabled { get; set; } = true;
    public SkillDeliveryKind DeliveryKind { get; set; } = SkillDeliveryKind.Unknown;
    public SkillAimMode AimMode { get; set; } = SkillAimMode.Auto;
    public float ProjectileSpeed { get; set; }
    public string SynergyGroup { get; set; } = "";
    public string SynergyRole { get; set; } = "None"; // None | Setup | Trigger | Payoff | Consume | Maintain
    public int SynergyMinSetups { get; set; }
    public int SynergyMaxSetups { get; set; }
    public int SynergyExpiryMs { get; set; } = 6000;
    public float SynergyMinDist { get; set; }
    public float SynergyMaxDist { get; set; }
    public bool RequiresTargetFrozen { get; set; }
    public string SynergyFallbackKey { get; set; } = "";
    /// <summary>Optional minion/summoner skill category: DirectDamage | PersistentSummon | TemporarySummon | MinionCommand | Curse | Offering.</summary>
    public string SkillCategory { get; set; } = "";
    public bool RequiresMinionSacrifice { get; set; }
    public bool RequiresCorpse { get; set; }
    public int MinAliveMinions { get; set; }
    public bool DoNotRecastWhilePersistentActive { get; set; }
}

public sealed class CombatRangePolicy
{
    public float EngageRadius { get; set; } = 48f;
    public float PreferredMinRange { get; set; } = 18f;
    public float IdealBandMin { get; set; } = 22f;
    public float IdealBandMax { get; set; } = 36f;
    public float PreferredMaxRange { get; set; } = 42f;
    public bool ForbidRollIntoMonsters { get; set; } = true;
    public float MinLandingMonsterClearance { get; set; } = 11f;
    public int MaxAcceptableLandingEnemies { get; set; } = 0;
    public bool RollOnlyOnEmergencyOrHazard { get; set; } = true;
    public float KiteHpPct { get; set; } = 42f;
    public int KiteCooldownMs { get; set; } = 900;
}

public sealed class CombatEvasionPolicy
{
    public bool Enabled { get; set; } = true;
    public float BaseHazardMargin { get; set; } = 3.2f;
    public float MaxHazardMargin { get; set; } = 5.2f;
    public bool PreferWalkOutWhenSafe { get; set; } = true;
    public int DodgeRollCooldownMs { get; set; } = 600;
    public float DodgeRollDistance { get; set; } = 8.0f;
    public bool OrbitStrafeEnabled { get; set; } = true;
    public int OrbitIntervalMs { get; set; } = 2200;
    public float MonsterDensityPenaltyWeight { get; set; } = 180f;
    public float WallClearanceWeight { get; set; } = 12f;
}

public sealed class UtilityFlaskRule
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "3";
    public bool Enabled { get; set; } = true;
    public int CooldownMs { get; set; } = 4500;
    public int MinNearbyEnemies { get; set; } = 4;
    public bool OnBossOnly { get; set; }
    public float? TriggerHpBelowPct { get; set; }
    public bool TriggerWhenInHazard { get; set; }
}

public sealed class SmartFlaskPolicy
{
    public bool Enabled { get; set; } = true;
    public bool CombatOnly { get; set; } = true;
    public string LifeFlaskKey { get; set; } = "1";
    public float LifeEmergencyHpPct { get; set; } = 35f;
    public float LifeCombatHpPct { get; set; } = 62f;
    public float LifeOutOfCombatHpPct { get; set; } = 30f;
    public float LifeBurstDropPct { get; set; } = 16f;
    public int LifeRecoveryWindowMs { get; set; } = 2400;
    public int LifeMinCooldownMs { get; set; } = 900;
    public string ManaFlaskKey { get; set; } = "2";
    public float ManaCombatPct { get; set; } = 22f;
    public float ManaEmergencyPct { get; set; } = 10f;
    public int ManaRecoveryWindowMs { get; set; } = 2000;
    public int ManaMinCooldownMs { get; set; } = 1200;
    public string GuardSkillKey { get; set; } = "";
    public float GuardTriggerHpPct { get; set; } = 55f;
    public int GuardCooldownMs { get; set; } = 4000;
    public List<UtilityFlaskRule> UtilityFlasks { get; set; } = new();
}

public sealed class AutoProgressionPolicy
{
    public bool Enabled { get; set; } = true;
    public bool AutoSyncSkillsOnLevelUp { get; set; } = true;
    public bool AutoAllocatePassives { get; set; } = true;
    public bool AutoEquipUpgrades { get; set; } = true;
    public bool TownOrSafeOnly { get; set; } = true;
    public float SafeMonsterRadius { get; set; } = 55f;
    public double MinEquipmentScoreGain { get; set; } = 8.0;
    public bool RequireZeroBrokenRequirements { get; set; } = true;
    public bool RequireResistanceSafe { get; set; } = true;
}

public sealed class CombatAutomationPolicy
{
    public bool AutoTownOnFullBag { get; set; } = true;
    public bool AutoSellInTown { get; set; } = true;
    public bool AutoDisenchantInTown { get; set; } = true;
    public bool AutoOpenChests { get; set; } = true;
    public bool AutoCutAndEquipGems { get; set; } = true;
    public bool AutoUseConsumableRewards { get; set; } = true;
    public bool AutoLootEnabled { get; set; } = true;
    public bool LootQuestItems { get; set; } = true;
    public bool LootCurrency { get; set; } = true;
    public bool LootGems { get; set; } = true;
    public bool LootGold { get; set; } = true;
    public bool LootEquipment { get; set; } = true;
    public bool LootFlasks { get; set; } = true;
    public List<string> LootWhitelist { get; set; } = new();
    public List<string> LootBlacklist { get; set; } = new();
}

public sealed class CombatStrategyProfile
{
    public string Id { get; set; } = "deadeye_ranged_kite";
    public string Name { get; set; } = "Deadeye Ranged Kite";
    public string NameZh { get; set; } = "锐眼远程风筝";
    public string Description { get; set; } = "";
    public string DescriptionZh { get; set; } = "";
    public CombatArchetype Archetype { get; set; } = CombatArchetype.RangedKite;
    public string ClassName { get; set; } = "Ranger";
    public string BuildProfileId { get; set; } = "deadeye_leveling";
    public bool IsBuiltIn { get; set; }
    public string CustomPluginName { get; set; } = "";
    public CombatRangePolicy Range { get; set; } = new();
    public CombatEvasionPolicy Evasion { get; set; } = new();
    public SmartFlaskPolicy Flasks { get; set; } = new();
    public AutoProgressionPolicy Progression { get; set; } = new();
    public CombatAutomationPolicy Automation { get; set; } = new();
    public List<CombatSkillRule> Rotation { get; set; } = new();

    public static List<CombatStrategyProfile> CreateBuiltInPresets() =>
    [
        new CombatStrategyProfile
        {
            Id = "deadeye_ranged_kite",
            Name = "Deadeye Ranged Kite",
            NameZh = "锐眼远程风筝（防贴脸/防滚入怪堆）",
            Description = "Maintains 22-36 grid ranged band, forbids rolling into monster packs, walk-kites melee pressure, and uses burst-aware smart flasks.",
            DescriptionZh = "保持 22-36 格安全远程区间，严禁向怪堆翻滚，优先走位拉扯并保留翻滚给地面致命预警，联动智能喝药与锐眼构筑自动配装加点。",
            Archetype = CombatArchetype.RangedKite,
            ClassName = "Ranger",
            BuildProfileId = "deadeye_leveling",
            IsBuiltIn = true,
            Range = new CombatRangePolicy
            {
                EngageRadius = 48f,
                PreferredMinRange = 18f,
                IdealBandMin = 22f,
                IdealBandMax = 36f,
                PreferredMaxRange = 42f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 12f,
                MaxAcceptableLandingEnemies = 0,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 42f,
                KiteCooldownMs = 850,
            },
            Evasion = new CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 3.2f,
                MaxHazardMargin = 5.0f,
                PreferWalkOutWhenSafe = true,
                DodgeRollCooldownMs = 600,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 2400,
                MonsterDensityPenaltyWeight = 220f,
            },
            Flasks = new SmartFlaskPolicy
            {
                Enabled = true,
                CombatOnly = true,
                LifeFlaskKey = "1",
                LifeEmergencyHpPct = 35f,
                LifeCombatHpPct = 60f,
                LifeBurstDropPct = 15f,
                LifeRecoveryWindowMs = 2400,
                ManaFlaskKey = "2",
                ManaCombatPct = 20f,
                UtilityFlasks =
                [
                    new UtilityFlaskRule { Name = "Defensive / Quicksilver", Key = "3", CooldownMs = 4500, MinNearbyEnemies = 4, TriggerWhenInHazard = true },
                ],
            },
            Progression = new AutoProgressionPolicy { Enabled = true },
            Rotation =
            [
                new CombatSkillRule { Name = "Lightning Rod", Key = "Q", Role = "combo", CooldownMs = 2600, MinManaPct = 12f, MaxRange = 44f, HoldMs = 85, Priority = 84 },
                new CombatSkillRule { Name = "Frost Bomb", Key = "W", Role = "combo", CooldownMs = 4000, MinManaPct = 12f, MaxRange = 42f, HoldMs = 80, Priority = 78 },
                new CombatSkillRule { Name = "Lightning Arrow", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 8f, MaxRange = 46f, HoldMs = 90, Priority = 68 },
                new CombatSkillRule { Name = "Bow Shot (Basic)", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0f, MaxRange = 44f, HoldMs = 80, Priority = 15 },
            ],
        },
        new CombatStrategyProfile
        {
            Id = "sorceress_spell_kite",
            Name = "Sorceress Elemental Caster",
            NameZh = "女巫/元素法师远程施法",
            Description = "Long-range spell casting with strict monster-pack avoidance, mana-first flasking, and high-margin hazard dodging.",
            DescriptionZh = "远距离元素施法，强约束远离怪堆，优先保障蓝瓶与能量护盾安全窗口。",
            Archetype = CombatArchetype.SpellCaster,
            ClassName = "Sorceress",
            BuildProfileId = "witch_infernalist_sample",
            IsBuiltIn = true,
            Range = new CombatRangePolicy
            {
                EngageRadius = 50f,
                PreferredMinRange = 20f,
                IdealBandMin = 24f,
                IdealBandMax = 38f,
                PreferredMaxRange = 44f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 13f,
                MaxAcceptableLandingEnemies = 0,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 45f,
                KiteCooldownMs = 900,
            },
            Flasks = new SmartFlaskPolicy
            {
                Enabled = true,
                CombatOnly = true,
                LifeEmergencyHpPct = 38f,
                LifeCombatHpPct = 62f,
                ManaCombatPct = 28f,
                ManaEmergencyPct = 14f,
            },
            Rotation =
            [
                new CombatSkillRule { Name = "Flame Wall / Curse", Key = "Q", Role = "combo", CooldownMs = 3000, MinManaPct = 14f, MaxRange = 44f, HoldMs = 80, Priority = 84 },
                new CombatSkillRule { Name = "Primary Spell", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 8f, MaxRange = 46f, HoldMs = 90, Priority = 68 },
                new CombatSkillRule { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0f, MaxRange = 44f, HoldMs = 80, Priority = 15 },
            ],
        },
        new CombatStrategyProfile
        {
            Id = "warrior_melee_slam",
            Name = "Warrior Melee Slam",
            NameZh = "战士近战重击（规避地面技能）",
            Description = "Close-range melee engagement that still dodges lethal telegraphed ground hazards and uses burst-aware life flasks.",
            DescriptionZh = "近身输出与战吼爆发，但对地面致命预警保持高优先级翻滚规避，配合爆发掉血喝药。",
            Archetype = CombatArchetype.MeleeBruiser,
            ClassName = "Warrior",
            BuildProfileId = "deadeye_leveling",
            IsBuiltIn = true,
            Range = new CombatRangePolicy
            {
                EngageRadius = 42f,
                PreferredMinRange = 0f,
                IdealBandMin = 4f,
                IdealBandMax = 14f,
                PreferredMaxRange = 16f,
                ForbidRollIntoMonsters = false,
                MinLandingMonsterClearance = 4f,
                MaxAcceptableLandingEnemies = 3,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 30f,
                KiteCooldownMs = 1500,
            },
            Evasion = new CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 3.5f,
                MaxHazardMargin = 5.5f,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 2800,
                MonsterDensityPenaltyWeight = 45f,
            },
            Flasks = new SmartFlaskPolicy
            {
                Enabled = true,
                CombatOnly = true,
                LifeEmergencyHpPct = 40f,
                LifeCombatHpPct = 68f,
                LifeBurstDropPct = 18f,
            },
            Rotation =
            [
                new CombatSkillRule { Name = "Warcry / Buff", Key = "R", Role = "buff", CooldownMs = 6000, MinManaPct = 10f, MaxRange = 20f, HoldMs = 70, Priority = 92 },
                new CombatSkillRule { Name = "Heavy Slam", Key = "Q", Role = "burst", CooldownMs = 2400, MinManaPct = 12f, MaxRange = 18f, HoldMs = 95, Priority = 86, BossOrRareOnly = true },
                new CombatSkillRule { Name = "Melee Strike", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 6f, MaxRange = 16f, HoldMs = 90, Priority = 65 },
                new CombatSkillRule { Name = "Mace Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0f, MaxRange = 15f, HoldMs = 80, Priority = 15 },
            ],
        },
        new CombatStrategyProfile
        {
            Id = "witch_minion_safe",
            Name = "Witch Minion Commander",
            NameZh = "召唤师安全指挥（高生存风筝）",
            Description = "Keeps maximum distance behind minions, prioritizes curses/offerings, avoids all close contact.",
            DescriptionZh = "躲在召唤物后方保持远距离，自动补诅咒与祭献，严禁滚入怪堆。",
            Archetype = CombatArchetype.MinionSummoner,
            ClassName = "Witch",
            BuildProfileId = "witch_minion_leveling",
            IsBuiltIn = true,
            Range = new CombatRangePolicy
            {
                EngageRadius = 56f,
                PreferredMinRange = 26f,
                IdealBandMin = 34f,
                IdealBandMax = 50f,
                PreferredMaxRange = 54f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 15f,
                MaxAcceptableLandingEnemies = 0,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 52f,
                KiteCooldownMs = 480,
            },
            Evasion = new CombatEvasionPolicy
            {
                Enabled = true,
                BaseHazardMargin = 4.5f,
                MaxHazardMargin = 7.0f,
                PreferWalkOutWhenSafe = true,
                DodgeRollCooldownMs = 380,
                DodgeRollDistance = 9f,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 3400,
                MonsterDensityPenaltyWeight = 180f,
                WallClearanceWeight = 12f,
            },
            Rotation =
            [
                new CombatSkillRule { Name = "Offering / Buff", Key = "R", Role = "buff", CooldownMs = 6000, MinManaPct = 12f, MaxRange = 56f, HoldMs = 70, Priority = 92 },
                new CombatSkillRule { Name = "Curse / Debuff", Key = "Q", Role = "combo", CooldownMs = 3500, MinManaPct = 12f, MaxRange = 56f, HoldMs = 80, Priority = 84 },
                new CombatSkillRule { Name = "Minion Command / Dot", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 8f, MaxRange = 56f, HoldMs = 85, Priority = 66 },
                new CombatSkillRule { Name = "Wand Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0f, MaxRange = 54f, HoldMs = 80, Priority = 15 },
            ],
        },
        new CombatStrategyProfile
        {
            Id = "monk_agile_striker",
            Name = "Monk Agile Striker",
            NameZh = "武僧灵动游击（侧翼绕背）",
            Description = "Mid-close agile flanking with fast hazard reaction and short-CD burst rotation.",
            DescriptionZh = "中近距离灵活侧翼游击，高频侧移绕背规避正面重击。",
            Archetype = CombatArchetype.DotMobility,
            ClassName = "Monk",
            BuildProfileId = "deadeye_leveling",
            IsBuiltIn = true,
            Range = new CombatRangePolicy
            {
                EngageRadius = 46f,
                PreferredMinRange = 10f,
                IdealBandMin = 12f,
                IdealBandMax = 24f,
                PreferredMaxRange = 28f,
                ForbidRollIntoMonsters = true,
                MinLandingMonsterClearance = 8f,
                MaxAcceptableLandingEnemies = 1,
                RollOnlyOnEmergencyOrHazard = true,
                KiteHpPct = 42f,
                KiteCooldownMs = 950,
            },
            Evasion = new CombatEvasionPolicy
            {
                Enabled = true,
                OrbitStrafeEnabled = true,
                OrbitIntervalMs = 1700,
                MonsterDensityPenaltyWeight = 140f,
            },
            Rotation =
            [
                new CombatSkillRule { Name = "Tempest Bell / Burst", Key = "Q", Role = "burst", CooldownMs = 2600, MinManaPct = 12f, MaxRange = 26f, HoldMs = 85, Priority = 86 },
                new CombatSkillRule { Name = "Primary Strike", Key = "RMB", Role = "clear", CooldownMs = 0, MinManaPct = 7f, MaxRange = 28f, HoldMs = 85, Priority = 68 },
                new CombatSkillRule { Name = "Staff Basic", Key = "T", Role = "basic", CooldownMs = 0, MinManaPct = 0f, MaxRange = 24f, HoldMs = 80, Priority = 15 },
            ],
        },
    ];
}
