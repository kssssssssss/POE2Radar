using System.Text.Json.Serialization;

namespace POE2Radar.Core.BuildEngine;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuildGoal
{
    Clear,
    Boss,
    Survival
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GemKind
{
    Active,
    Support,
    Spirit
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GemRole
{
    Clear,
    Boss,
    Utility,
    Defense,
    Offense
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AttributeKind
{
    Strength,
    Dexterity,
    Intelligence
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PassiveNodeKind
{
    Start,
    Small,
    AttributeChoice,
    Notable,
    Keystone,
    AscendancyStart,
    AscendancySmall,
    AscendancyNotable
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EquipmentSlot
{
    MainHand,
    OffHand,
    Helm,
    BodyArmour,
    Gloves,
    Boots,
    Amulet,
    Ring1,
    Ring2,
    Belt,
    LifeFlask,
    ManaFlask,
    Charm1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SwapVerdict
{
    Upgrade,
    Sidegrade,
    Downgrade,
    BlockedByRequirements
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequirementStatus
{
    AvailableNow,
    NextToAcquire,
    Deferred
}

public sealed record BilingualText(string En = "", string Zh = "");

public sealed record AttributeSet(int Strength = 0, int Dexterity = 0, int Intelligence = 0)
{
    public static AttributeSet Zero { get; } = new(0, 0, 0);

    [JsonIgnore]
    public bool IsZero => Strength == 0 && Dexterity == 0 && Intelligence == 0;

    [JsonIgnore]
    public int Total => Strength + Dexterity + Intelligence;

    public static AttributeSet operator +(AttributeSet a, AttributeSet b) =>
        new(a.Strength + b.Strength, a.Dexterity + b.Dexterity, a.Intelligence + b.Intelligence);

    public static AttributeSet operator -(AttributeSet a, AttributeSet b) =>
        new(a.Strength - b.Strength, a.Dexterity - b.Dexterity, a.Intelligence - b.Intelligence);

    public AttributeSet Add(AttributeSet other) => this + other;

    public AttributeSet Subtract(AttributeSet other) => this - other;

    public bool Meets(AttributeSet required) =>
        Strength >= required.Strength
        && Dexterity >= required.Dexterity
        && Intelligence >= required.Intelligence;

    public AttributeSet Shortfall(AttributeSet required) =>
        new(
            Math.Max(0, required.Strength - Strength),
            Math.Max(0, required.Dexterity - Dexterity),
            Math.Max(0, required.Intelligence - Intelligence));

    public static AttributeSet FromKind(AttributeKind kind, int amount) => kind switch
    {
        AttributeKind.Strength => new AttributeSet(Strength: amount),
        AttributeKind.Dexterity => new AttributeSet(Dexterity: amount),
        AttributeKind.Intelligence => new AttributeSet(Intelligence: amount),
        _ => Zero
    };
}

public sealed record StatBlock
{
    public static StatBlock Empty { get; } = new();

    public int Strength { get; init; }
    public int Dexterity { get; init; }
    public int Intelligence { get; init; }

    public double Life { get; init; }
    public double LifePct { get; init; }
    public double Mana { get; init; }
    public double ManaPct { get; init; }
    public double EnergyShield { get; init; }
    public double EnergyShieldPct { get; init; }

    public double Evasion { get; init; }
    public double EvasionPct { get; init; }
    public double Armour { get; init; }
    public double ArmourPct { get; init; }

    public double FireRes { get; init; }
    public double ColdRes { get; init; }
    public double LightningRes { get; init; }
    public double ChaosRes { get; init; }

    public double MovementSpeedPct { get; init; }
    public int Spirit { get; init; }

    public double AttackSpeedPct { get; init; }
    public double CastSpeedPct { get; init; }
    public double ProjectileSpeedPct { get; init; }

    public double FlatAddedAttackDamage { get; init; }
    public double FlatAddedSpellDamage { get; init; }

    public double IncreasedDamagePct { get; init; }
    public double PhysicalDamagePct { get; init; }
    public double ElementalDamagePct { get; init; }
    public double LightningDamagePct { get; init; }
    public double FireDamagePct { get; init; }
    public double ColdDamagePct { get; init; }
    public double ChaosDamagePct { get; init; }
    public double ProjectileDamagePct { get; init; }
    public double SpellDamagePct { get; init; }
    public double MinionDamagePct { get; init; }
    public double MoreDamagePct { get; init; }

    public double CritChancePct { get; init; }
    public double CritDamageBonusPct { get; init; }

    public int ProjectileSkillLevels { get; init; }
    public int SpellSkillLevels { get; init; }
    public int MinionSkillLevels { get; init; }
    public int AllSkillLevels { get; init; }

    public int ExtraProjectiles { get; init; }
    public double LifeRegenPerSec { get; init; }
    public double ManaRegenPct { get; init; }

    public AttributeSet ToAttributeSet() => new(Strength, Dexterity, Intelligence);

    public StatBlock Add(StatBlock? other)
    {
        if (other is null)
            return this;

        return new StatBlock
        {
            Strength = Strength + other.Strength,
            Dexterity = Dexterity + other.Dexterity,
            Intelligence = Intelligence + other.Intelligence,
            Life = Life + other.Life,
            LifePct = LifePct + other.LifePct,
            Mana = Mana + other.Mana,
            ManaPct = ManaPct + other.ManaPct,
            EnergyShield = EnergyShield + other.EnergyShield,
            EnergyShieldPct = EnergyShieldPct + other.EnergyShieldPct,
            Evasion = Evasion + other.Evasion,
            EvasionPct = EvasionPct + other.EvasionPct,
            Armour = Armour + other.Armour,
            ArmourPct = ArmourPct + other.ArmourPct,
            FireRes = FireRes + other.FireRes,
            ColdRes = ColdRes + other.ColdRes,
            LightningRes = LightningRes + other.LightningRes,
            ChaosRes = ChaosRes + other.ChaosRes,
            MovementSpeedPct = MovementSpeedPct + other.MovementSpeedPct,
            Spirit = Spirit + other.Spirit,
            AttackSpeedPct = AttackSpeedPct + other.AttackSpeedPct,
            CastSpeedPct = CastSpeedPct + other.CastSpeedPct,
            ProjectileSpeedPct = ProjectileSpeedPct + other.ProjectileSpeedPct,
            FlatAddedAttackDamage = FlatAddedAttackDamage + other.FlatAddedAttackDamage,
            FlatAddedSpellDamage = FlatAddedSpellDamage + other.FlatAddedSpellDamage,
            IncreasedDamagePct = IncreasedDamagePct + other.IncreasedDamagePct,
            PhysicalDamagePct = PhysicalDamagePct + other.PhysicalDamagePct,
            ElementalDamagePct = ElementalDamagePct + other.ElementalDamagePct,
            LightningDamagePct = LightningDamagePct + other.LightningDamagePct,
            FireDamagePct = FireDamagePct + other.FireDamagePct,
            ColdDamagePct = ColdDamagePct + other.ColdDamagePct,
            ChaosDamagePct = ChaosDamagePct + other.ChaosDamagePct,
            ProjectileDamagePct = ProjectileDamagePct + other.ProjectileDamagePct,
            SpellDamagePct = SpellDamagePct + other.SpellDamagePct,
            MinionDamagePct = MinionDamagePct + other.MinionDamagePct,
            MoreDamagePct = MoreDamagePct + other.MoreDamagePct,
            CritChancePct = CritChancePct + other.CritChancePct,
            CritDamageBonusPct = CritDamageBonusPct + other.CritDamageBonusPct,
            ProjectileSkillLevels = ProjectileSkillLevels + other.ProjectileSkillLevels,
            SpellSkillLevels = SpellSkillLevels + other.SpellSkillLevels,
            MinionSkillLevels = MinionSkillLevels + other.MinionSkillLevels,
            AllSkillLevels = AllSkillLevels + other.AllSkillLevels,
            ExtraProjectiles = ExtraProjectiles + other.ExtraProjectiles,
            LifeRegenPerSec = LifeRegenPerSec + other.LifeRegenPerSec,
            ManaRegenPct = ManaRegenPct + other.ManaRegenPct
        };
    }

    public StatBlock Subtract(StatBlock? other)
    {
        if (other is null)
            return this;

        return new StatBlock
        {
            Strength = Strength - other.Strength,
            Dexterity = Dexterity - other.Dexterity,
            Intelligence = Intelligence - other.Intelligence,
            Life = Life - other.Life,
            LifePct = LifePct - other.LifePct,
            Mana = Mana - other.Mana,
            ManaPct = ManaPct - other.ManaPct,
            EnergyShield = EnergyShield - other.EnergyShield,
            EnergyShieldPct = EnergyShieldPct - other.EnergyShieldPct,
            Evasion = Evasion - other.Evasion,
            EvasionPct = EvasionPct - other.EvasionPct,
            Armour = Armour - other.Armour,
            ArmourPct = ArmourPct - other.ArmourPct,
            FireRes = FireRes - other.FireRes,
            ColdRes = ColdRes - other.ColdRes,
            LightningRes = LightningRes - other.LightningRes,
            ChaosRes = ChaosRes - other.ChaosRes,
            MovementSpeedPct = MovementSpeedPct - other.MovementSpeedPct,
            Spirit = Spirit - other.Spirit,
            AttackSpeedPct = AttackSpeedPct - other.AttackSpeedPct,
            CastSpeedPct = CastSpeedPct - other.CastSpeedPct,
            ProjectileSpeedPct = ProjectileSpeedPct - other.ProjectileSpeedPct,
            FlatAddedAttackDamage = FlatAddedAttackDamage - other.FlatAddedAttackDamage,
            FlatAddedSpellDamage = FlatAddedSpellDamage - other.FlatAddedSpellDamage,
            IncreasedDamagePct = IncreasedDamagePct - other.IncreasedDamagePct,
            PhysicalDamagePct = PhysicalDamagePct - other.PhysicalDamagePct,
            ElementalDamagePct = ElementalDamagePct - other.ElementalDamagePct,
            LightningDamagePct = LightningDamagePct - other.LightningDamagePct,
            FireDamagePct = FireDamagePct - other.FireDamagePct,
            ColdDamagePct = ColdDamagePct - other.ColdDamagePct,
            ChaosDamagePct = ChaosDamagePct - other.ChaosDamagePct,
            ProjectileDamagePct = ProjectileDamagePct - other.ProjectileDamagePct,
            SpellDamagePct = SpellDamagePct - other.SpellDamagePct,
            MinionDamagePct = MinionDamagePct - other.MinionDamagePct,
            MoreDamagePct = MoreDamagePct - other.MoreDamagePct,
            CritChancePct = CritChancePct - other.CritChancePct,
            CritDamageBonusPct = CritDamageBonusPct - other.CritDamageBonusPct,
            ProjectileSkillLevels = ProjectileSkillLevels - other.ProjectileSkillLevels,
            SpellSkillLevels = SpellSkillLevels - other.SpellSkillLevels,
            MinionSkillLevels = MinionSkillLevels - other.MinionSkillLevels,
            AllSkillLevels = AllSkillLevels - other.AllSkillLevels,
            ExtraProjectiles = ExtraProjectiles - other.ExtraProjectiles,
            LifeRegenPerSec = LifeRegenPerSec - other.LifeRegenPerSec,
            ManaRegenPct = ManaRegenPct - other.ManaRegenPct
        };
    }

    public static StatBlock operator +(StatBlock a, StatBlock b) => a.Add(b);
    public static StatBlock operator -(StatBlock a, StatBlock b) => a.Subtract(b);
}

public sealed class StatScalingRules
{
    public string PrimaryOffenseMode { get; set; } = "Attack";
    public string PrimaryElement { get; set; } = "Physical";
    public bool UseProjectileScaling { get; set; }
    public double ProjectileSpeedToDamageFactor { get; set; }
    public Dictionary<string, double> ConditionalScalingBonuses { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public double BaseOffensePower { get; set; } = 20.0;
    public double SkillLevelDpsMultiplierPct { get; set; } = 12.0;
    public double ExtraProjectileDpsMultiplierPct { get; set; } = 18.0;
    public double LifePerStrength { get; set; } = 2.0;
    public double ManaPerIntelligence { get; set; } = 2.0;
    public double BaseLifePerLevel { get; set; } = 12.0;
    public double BaseManaPerLevel { get; set; } = 4.0;
    public int TargetFireRes { get; set; } = 75;
    public int TargetColdRes { get; set; } = 75;
    public int TargetLightningRes { get; set; } = 75;
    public int TargetChaosRes { get; set; }
    public int RespecGoldBasePerPoint { get; set; } = 150;
    public int RespecGoldPerLevel { get; set; } = 60;
    public string? UnarmedKeystoneNodeId { get; set; }
    public double UnarmedBaseDamagePerSkillLevel { get; set; } = 6.5;
    public double UnarmedEvasionPerMoreAttackSpeedPct { get; set; } = 75.0;
    public double UnarmedEsPerFlatCritPct { get; set; } = 10.0;
}

public sealed class CampaignRewardSpec
{
    public string Id { get; set; } = "";
    public int Act { get; set; } = 1;
    public string AreaCode { get; set; } = "";
    public string MilestoneKey { get; set; } = "";
    public string Title { get; set; } = "";
    public string TitleZh { get; set; } = "";
    public string Category { get; set; } = "Stat"; // ColdRes | Spirit | PassivePoints | MaxLife | Quest
    public StatBlock RewardStats { get; set; } = StatBlock.Empty;
    public int GrantedPassivePoints { get; set; }
    public int GrantedSpirit { get; set; }
    public string Source { get; set; } = "";
    public string SkipWhenZh { get; set; } = "";
}

public sealed class StageTransitionGate
{
    public int MinLevel { get; set; }
    public List<int> RequiredActs { get; set; } = [];
    public List<string> RequiredMilestones { get; set; } = [];
    public List<string> RequiredGemIds { get; set; } = [];
    public int RequiredMinSockets { get; set; }
    public AttributeSet RequiredAttributes { get; set; } = AttributeSet.Zero;
    public int RequiredSpirit { get; set; }
    public List<string> RequiredPassiveIds { get; set; } = [];
    public bool RequireUnarmed { get; set; }
    public bool RequireUnarmedViabilityCheck { get; set; }
    public string FallbackStageId { get; set; } = "";
}

public sealed class BuildProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string GameVersion { get; set; } = "POE2 1.0";
    public string OfficialTreeVersion { get; set; } = "1.0.0";
    public int OfficialClassIndex { get; set; } = -1;
    public string ClassName { get; set; } = "";
    public string ClassNameZh { get; set; } = "";
    public string Ascendancy { get; set; } = "";
    public string AscendancyZh { get; set; } = "";
    public List<string> ArchetypeTags { get; set; } = [];
    public List<string> PrimaryWeaponTypes { get; set; } = [];
    public AttributeSet BaseAttributes { get; set; } = AttributeSet.Zero;
    public StatScalingRules Scaling { get; set; } = new();
    public List<GemSpec> Gems { get; set; } = [];
    public List<BuildStage> Stages { get; set; } = [];
    public PassiveTreeGraph PassiveTree { get; set; } = new();
    public List<CampaignRewardSpec> CampaignRewards { get; set; } = [];
    public List<string> Sources { get; set; } = [];

    public GemSpec? FindGem(string gemId) =>
        Gems.FirstOrDefault(g => string.Equals(g.Id, gemId, StringComparison.OrdinalIgnoreCase));

    public PassiveNode? FindNode(string nodeId) =>
        PassiveTree.Nodes.FirstOrDefault(n => string.Equals(n.Id, nodeId, StringComparison.OrdinalIgnoreCase));
}

public sealed class GemSpec
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public GemKind Kind { get; set; } = GemKind.Active;
    public GemRole Role { get; set; } = GemRole.Offense;
    public int UnlockLevel { get; set; } = 1;
    public int SpiritCost { get; set; }
    public AttributeSet BaseRequirements { get; set; } = AttributeSet.Zero;
    public AttributeSet PerFiveLevelsRequirements { get; set; } = AttributeSet.Zero;
    public List<string> RequiredWeaponTypes { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public List<string> SupportedTags { get; set; } = [];
    public int UpgradePriority { get; set; } = 10;
    public int? MaxRecommendedLevel { get; set; }
    public string StopLevelingNote { get; set; } = "";
    public string StopLevelingNoteZh { get; set; } = "";
    public string Notes { get; set; } = "";
    public string NotesZh { get; set; } = "";

    public AttributeSet GetRequirementsForGemLevel(int gemLevel)
    {
        if (gemLevel <= 1 || PerFiveLevelsRequirements.IsZero)
            return BaseRequirements;

        double steps = (gemLevel - 1) / 5.0;
        return new AttributeSet(
            BaseRequirements.Strength + (int)Math.Round(PerFiveLevelsRequirements.Strength * steps, MidpointRounding.AwayFromZero),
            BaseRequirements.Dexterity + (int)Math.Round(PerFiveLevelsRequirements.Dexterity * steps, MidpointRounding.AwayFromZero),
            BaseRequirements.Intelligence + (int)Math.Round(PerFiveLevelsRequirements.Intelligence * steps, MidpointRounding.AwayFromZero));
    }
}

public sealed class BuildStage
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public int MinLevel { get; set; } = 1;
    public int MaxLevel { get; set; } = 100;
    public List<int> Acts { get; set; } = [];
    public List<string> AreaPrefixes { get; set; } = [];
    public List<StageSkillSetup> SkillSetups { get; set; } = [];
    public List<string> SpiritOrderDefault { get; set; } = [];
    public List<string> SpiritOrderSurvival { get; set; } = [];
    public List<string> PassiveTargets { get; set; } = [];
    public List<string> SurvivalPriorityPassives { get; set; } = [];
    public List<string> AscendancyTargets { get; set; } = [];
    public int TargetFireRes { get; set; }
    public int TargetColdRes { get; set; }
    public int TargetLightningRes { get; set; }
    public int TargetLife { get; set; }
    public bool RequireUnarmed { get; set; }
    public StageTransitionGate? TransitionGate { get; set; }
    public List<GearCheckpoint> GearCheckpoints { get; set; } = [];
    public List<BilingualText> PlaystyleTips { get; set; } = [];
    public List<BilingualText> SkipRules { get; set; } = [];
}

public sealed class StageSkillSetup
{
    public string SkillId { get; set; } = "";
    public GemRole Purpose { get; set; } = GemRole.Clear;
    public int Priority { get; set; } = 1;
    public bool Required { get; set; } = true;
    public bool BossOnly { get; set; }
    public List<string> SupportOrder { get; set; } = [];
    public int MinSockets { get; set; } = 2;
    public int JewellerPriority { get; set; }
    public string SkipWhen { get; set; } = "";
    public string SkipWhenZh { get; set; } = "";
}

public sealed class GearCheckpoint
{
    public string Id { get; set; } = "";
    public int MinLevel { get; set; } = 1;
    public int ItemLevelTarget { get; set; } = 1;
    public EquipmentSlot Slot { get; set; } = EquipmentSlot.MainHand;
    public List<string> PriorityStats { get; set; } = [];
    public string Notes { get; set; } = "";
    public string NotesZh { get; set; } = "";
}

public sealed class PassiveTreeGraph
{
    public string TreeVersion { get; set; } = "POE2 1.0";
    public bool TreeVerified { get; set; }
    public string ClassStartNodeId { get; set; } = "";
    public string AscendancyStartNodeId { get; set; } = "";
    public List<PassiveNode> Nodes { get; set; } = [];
    public List<string[]> Edges { get; set; } = [];
}

public sealed class PassiveNode
{
    public string Id { get; set; } = "";
    public string? OfficialTreeNodeId { get; set; }
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public PassiveNodeKind Kind { get; set; } = PassiveNodeKind.Small;
    public bool IsAscendancy { get; set; }
    public int PointCost { get; set; } = 1;
    public StatBlock Stats { get; set; } = StatBlock.Empty;
    public List<string> Prerequisites { get; set; } = [];
    public string? ExclusiveGroup { get; set; }
    public AttributeKind? DefaultAttributeChoice { get; set; }
    public int AttributeChoiceAmount { get; set; } = 5;
    public List<string> Tags { get; set; } = [];
    public string Notes { get; set; } = "";
    public string NotesZh { get; set; } = "";
}

public sealed record WeaponDamageProfile(
    double PhysMin = 0,
    double PhysMax = 0,
    double ElemMin = 0,
    double ElemMax = 0,
    double AttacksPerSecond = 1.2,
    double CritChancePct = 5.0)
{
    [JsonIgnore]
    public double AverageHit => ((PhysMin + PhysMax) * 0.5) + ((ElemMin + ElemMax) * 0.5);

    [JsonIgnore]
    public double BaseDps => AverageHit * AttacksPerSecond;
}

public sealed class EquipmentItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public EquipmentSlot Slot { get; set; } = EquipmentSlot.MainHand;
    public string ItemType { get; set; } = "";
    public int ItemLevel { get; set; } = 1;
    public int RequiredLevel { get; set; } = 1;
    public AttributeSet RequiredAttributes { get; set; } = AttributeSet.Zero;
    public StatBlock Stats { get; set; } = StatBlock.Empty;
    public WeaponDamageProfile? Weapon { get; set; }
    public bool IsTwoHanded { get; set; }
    public List<string> Runes { get; set; } = [];
    public List<string> UnknownAffixes { get; set; } = [];
    /// <summary>Skill IDs inherently granted by this item (e.g. Rattling Sceptre -> skeletal_warrior).</summary>
    public List<string> GrantedSkillIds { get; set; } = [];
    public int GrantedSkillLevel { get; set; } = 1;
    /// <summary>Number of free persistent minions granted at 0 Spirit cost by this item (e.g. 2 Skeletal Warriors).</summary>
    public int GrantedFreeMinionCount { get; set; }

    public EquipmentItem Clone() => new()
    {
        Id = Id,
        Name = Name,
        NameZh = NameZh,
        Slot = Slot,
        ItemType = ItemType,
        ItemLevel = ItemLevel,
        RequiredLevel = RequiredLevel,
        RequiredAttributes = RequiredAttributes with { },
        Stats = Stats with { },
        Weapon = Weapon is null ? null : Weapon with { },
        IsTwoHanded = IsTwoHanded,
        Runes = [.. Runes],
        UnknownAffixes = [.. UnknownAffixes],
        GrantedSkillIds = [.. GrantedSkillIds],
        GrantedSkillLevel = GrantedSkillLevel,
        GrantedFreeMinionCount = GrantedFreeMinionCount
    };
}

public sealed class OwnedGemState
{
    public string GemId { get; set; } = "";
    public int Level { get; set; } = 1;
    public int Sockets { get; set; } = 2;
    public List<string> LinkedSupportIds { get; set; } = [];
    public bool Enabled { get; set; } = true;

    public OwnedGemState Clone() => new()
    {
        GemId = GemId,
        Level = Level,
        Sockets = Sockets,
        LinkedSupportIds = [.. LinkedSupportIds],
        Enabled = Enabled
    };
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MinionAvailabilityState
{
    Unknown,
    NotUnlocked,
    UnlockedDisabled,
    Active,
    AllDeadRespawning,
    ZeroConfirmed,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MinionOriginKind
{
    Unknown,
    SkillGem,
    ItemGranted,
    TemporaryTrigger,
    PersistentSpirit,
}

public sealed class MinionUnitStatus
{
    public string SkillId { get; set; } = "";
    public string Name { get; set; } = "";
    public string NameZh { get; set; } = "";
    public string OwnerCharacterId { get; set; } = "";
    public MinionOriginKind Origin { get; set; } = MinionOriginKind.Unknown;
    public bool IsPersistent { get; set; } = true;
    public MinionAvailabilityState State { get; set; } = MinionAvailabilityState.Unknown;
    public int MaxCap { get; set; }
    public int PlannedCount { get; set; }
    public int AliveCount { get; set; }
    public int SpiritPerUnit { get; set; }
    public int TotalSpiritReserved { get; set; }
    public double? DurationSec { get; set; }
    public double? ReviveRemainingSec { get; set; }
    public string SourceItemId { get; set; } = "";
    public double EstimatedUnitDps { get; set; }

    public MinionUnitStatus Clone() => new()
    {
        SkillId = SkillId,
        Name = Name,
        NameZh = NameZh,
        OwnerCharacterId = OwnerCharacterId,
        Origin = Origin,
        IsPersistent = IsPersistent,
        State = State,
        MaxCap = MaxCap,
        PlannedCount = PlannedCount,
        AliveCount = AliveCount,
        SpiritPerUnit = SpiritPerUnit,
        TotalSpiritReserved = TotalSpiritReserved,
        DurationSec = DurationSec,
        ReviveRemainingSec = ReviveRemainingSec,
        SourceItemId = SourceItemId,
        EstimatedUnitDps = EstimatedUnitDps,
    };
}

public sealed class CharacterState
{
    /// <summary>Stable unique character identifier (never merge solely by ClassName or display Name).</summary>
    public string CharacterId { get; set; } = "";
    public string League { get; set; } = "";
    public string Mode { get; set; } = "";
    public bool IsSynthetic { get; set; }
    public string Name { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Ascendancy { get; set; } = "";
    public int Level { get; set; } = 1;
    public int Act { get; set; } = 1;
    public string AreaCode { get; set; } = "";
    public BuildGoal Goal { get; set; } = BuildGoal.Clear;
    public AttributeSet BaseAttributes { get; set; } = AttributeSet.Zero;
    public int AvailablePassivePoints { get; set; }
    public int AvailableAscendancyPoints { get; set; }
    public int SpiritMax { get; set; }
    public int Gold { get; set; }
    public List<OwnedGemState> OwnedGems { get; set; } = [];
    public List<string> AllocatedPassiveIds { get; set; } = [];
    public Dictionary<string, AttributeKind> AttributeChoices { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> AllocatedAscendancyIds { get; set; } = [];
    public Dictionary<EquipmentSlot, EquipmentItem> EquippedItems { get; set; } = new();
    public int LifeFlaskLevel { get; set; } = 1;
    public int ManaFlaskLevel { get; set; } = 1;
    public int StateVersion { get; set; } = 1;
    public string DataSource { get; set; } = "unknown";
    public DateTimeOffset? ObservedAtUtc { get; set; }
    public HashSet<string> CompletedMilestones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> KnownMissingFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<EquipmentItem> BagCandidates { get; set; } = [];
    public string LastExecutableStageId { get; set; } = "";
    /// <summary>Observed or simulated minion roster owned strictly by this character.</summary>
    public List<MinionUnitStatus> MinionRoster { get; set; } = [];
    public string MinionObservationState { get; set; } = "Unknown"; // Unknown | Verified | Simulated

    /// <summary>
    /// Computes a canonical character isolation scope key from stable identity + league + mode.
    /// Returns empty string if no stable identity exists (callers must NOT merge by ClassName/display Name).
    /// </summary>
    public string ResolveCharacterScopeKey()
    {
        if (string.IsNullOrWhiteSpace(CharacterId)) return "";
        var parts = new List<string>(3) { SanitizeScopePart(CharacterId) };
        if (!string.IsNullOrWhiteSpace(League)) parts.Add(SanitizeScopePart(League));
        if (!string.IsNullOrWhiteSpace(Mode)) parts.Add(SanitizeScopePart(Mode));
        return string.Join("__", parts);
    }

    private static string SanitizeScopePart(string raw)
    {
        var chars = raw.Trim().Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? char.ToLowerInvariant(c) : '_').ToArray();
        return new string(chars);
    }

    public CharacterState Clone()
    {
        var clone = new CharacterState
        {
            CharacterId = CharacterId,
            League = League,
            Mode = Mode,
            IsSynthetic = IsSynthetic,
            Name = Name,
            ProfileId = ProfileId,
            ClassName = ClassName,
            Ascendancy = Ascendancy,
            Level = Level,
            Act = Act,
            AreaCode = AreaCode,
            Goal = Goal,
            BaseAttributes = BaseAttributes with { },
            AvailablePassivePoints = AvailablePassivePoints,
            AvailableAscendancyPoints = AvailableAscendancyPoints,
            SpiritMax = SpiritMax,
            Gold = Gold,
            OwnedGems = OwnedGems.Select(g => g.Clone()).ToList(),
            AllocatedPassiveIds = [.. AllocatedPassiveIds],
            AttributeChoices = new Dictionary<string, AttributeKind>(AttributeChoices, StringComparer.OrdinalIgnoreCase),
            AllocatedAscendancyIds = [.. AllocatedAscendancyIds],
            EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>(),
            LifeFlaskLevel = LifeFlaskLevel,
            ManaFlaskLevel = ManaFlaskLevel,
            StateVersion = StateVersion,
            DataSource = DataSource,
            ObservedAtUtc = ObservedAtUtc,
            CompletedMilestones = new HashSet<string>(CompletedMilestones, StringComparer.OrdinalIgnoreCase),
            KnownMissingFields = new HashSet<string>(KnownMissingFields, StringComparer.OrdinalIgnoreCase),
            BagCandidates = BagCandidates.Select(b => b.Clone()).ToList(),
            LastExecutableStageId = LastExecutableStageId,
            MinionRoster = MinionRoster.Select(m => m.Clone()).ToList(),
            MinionObservationState = MinionObservationState
        };

        foreach (var (slot, item) in EquippedItems)
            clone.EquippedItems[slot] = item.Clone();

        return clone;
    }
}

public sealed record ComputedCharacterStats
{
    public AttributeSet Attributes { get; init; } = AttributeSet.Zero;
    public double MaxLife { get; init; }
    public double MaxMana { get; init; }
    public double MaxEnergyShield { get; init; }
    public double Evasion { get; init; }
    public double Armour { get; init; }
    public double FireRes { get; init; }
    public double ColdRes { get; init; }
    public double LightningRes { get; init; }
    public double ChaosRes { get; init; }
    public double MovementSpeedPct { get; init; }
    public int SpiritMax { get; init; }
    public int SpiritUsed { get; init; }
    public int SpiritRemaining { get; init; }
    public double EstimatedDps { get; init; }
    public double DirectDps { get; init; }
    public double MinionDps { get; init; }
    public int ActivePersistentMinionCap { get; init; }
    public int ItemGrantedFreeMinions { get; init; }
    public double EstimatedEhp { get; init; }
    public int NormalPassivesSpent { get; init; }
    public int AscendancyPassivesSpent { get; init; }
    public StatBlock TotalStats { get; init; } = StatBlock.Empty;
}

public sealed record GemRequirementReport
{
    public string GemId { get; init; } = "";
    public string Name { get; init; } = "";
    public string NameZh { get; init; } = "";
    public GemKind Kind { get; init; }
    public RequirementStatus Status { get; init; }
    public bool MeetsAll { get; init; }
    public List<BilingualText> MissingReasons { get; init; } = [];
    public AttributeSet AttributeShortfall { get; init; } = AttributeSet.Zero;
    public int LevelShortfall { get; init; }
    public int SpiritShortfall { get; init; }
    public List<string> RecommendedSupports { get; init; } = [];
    public List<string> UsableSupports { get; init; } = [];
    public List<GemRequirementReport> BlockedSupports { get; init; } = [];
}

public sealed record PassivePathPlan
{
    public string TargetNodeId { get; init; } = "";
    public string TargetName { get; init; } = "";
    public string TargetNameZh { get; init; } = "";
    public bool IsAscendancy { get; init; }
    public bool Verified { get; init; }
    public bool Reachable { get; init; }
    public List<string> NodesToAllocate { get; init; } = [];
    public int PointCost { get; init; }
    public string Notes { get; init; } = "";
    public string NotesZh { get; init; } = "";
}

public sealed record PassiveSimulationRequest
{
    public List<string> AddNodeIds { get; init; } = [];
    public List<string> RemoveNodeIds { get; init; } = [];
    public Dictionary<string, AttributeKind> AttributeChoiceOverrides { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool IgnoreGoldCost { get; init; }
}

public sealed record PassiveSimulationResult
{
    public bool Allowed { get; init; }
    public bool Verified { get; init; }
    public List<BilingualText> Errors { get; init; } = [];
    public List<BilingualText> Warnings { get; init; } = [];
    public int NormalPointsDelta { get; init; }
    public int AscendancyPointsDelta { get; init; }
    public int GoldCost { get; init; }
    public List<string> OrphanedNodeIds { get; init; } = [];
    public List<BilingualText> BrokenRequirements { get; init; } = [];
    public ComputedCharacterStats BeforeStats { get; init; } = new();
    public ComputedCharacterStats AfterStats { get; init; } = new();
    public CharacterState SimulatedCharacter { get; init; } = new();
}

public sealed record EquipmentSwapComparison
{
    public EquipmentSlot Slot { get; init; }
    public EquipmentItem? CurrentItem { get; init; }
    public EquipmentItem CandidateItem { get; init; } = new();
    public SwapVerdict Verdict { get; init; }
    public ComputedCharacterStats BeforeStats { get; init; } = new();
    public ComputedCharacterStats AfterStats { get; init; } = new();
    public double DpsDelta { get; init; }
    public double DpsDeltaPct { get; init; }
    public double EhpDelta { get; init; }
    public double EhpDeltaPct { get; init; }
    public double LifeDelta { get; init; }
    public double FireResDelta { get; init; }
    public double ColdResDelta { get; init; }
    public double LightningResDelta { get; init; }
    public double MovementSpeedDelta { get; init; }
    public List<BilingualText> NewlyBrokenRequirements { get; init; } = [];
    public List<BilingualText> NewlySatisfiedRequirements { get; init; } = [];
    public List<BilingualText> Reasons { get; init; } = [];
}

public sealed record BuildDiff
{
    public List<string> MissingSkills { get; init; } = [];
    public List<string> ExtraSkills { get; init; } = [];
    public Dictionary<string, List<string>> MissingSupportsBySkill { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> PassiveNodesToAdd { get; init; } = [];
    public List<string> PassiveNodesToRemove { get; init; } = [];
    public List<string> AscendancyNodesToAdd { get; init; } = [];
    public List<BilingualText> StatGaps { get; init; } = [];
    public List<BilingualText> ChangesSincePreviousPlan { get; init; } = [];
}

public sealed record BuildAdjustmentPlan
{
    public int PlanVersion { get; init; } = 1;
    public DateTimeOffset GeneratedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string ProfileId { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public string ProfileNameZh { get; init; } = "";
    public string CharacterName { get; init; } = "";
    public int Level { get; init; }
    public int Act { get; init; }
    public BuildGoal Goal { get; init; }
    public string ActiveStageId { get; init; } = "";
    public string ActiveStageName { get; init; } = "";
    public string ActiveStageNameZh { get; init; } = "";
    public string NextStageName { get; init; } = "";
    public string NextStageNameZh { get; init; } = "";
    public ComputedCharacterStats Stats { get; init; } = new();
    public List<GemRequirementReport> AvailableNow { get; init; } = [];
    public List<GemRequirementReport> NextToAcquire { get; init; } = [];
    public List<GemRequirementReport> Deferred { get; init; } = [];
    public List<string> ActiveClearSkills { get; init; } = [];
    public List<string> ActiveBossSkills { get; init; } = [];
    public List<string> ActiveSpiritSkills { get; init; } = [];
    public List<PassivePathPlan> NextPassivePlans { get; init; } = [];
    public List<PassivePathPlan> NextAscendancyPlans { get; init; } = [];
    public List<string> SafeRespecCandidates { get; init; } = [];
    public List<BilingualText> GearRecommendations { get; init; } = [];
    public List<BilingualText> PlaystyleTips { get; init; } = [];
    public List<BilingualText> PendingVerification { get; init; } = [];
    public BuildDiff Diff { get; init; } = new();
    public List<BilingualText> Warnings { get; init; } = [];
}
