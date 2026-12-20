namespace POE2Radar.Core.BuildEngine;

public static class StatCalculator
{
    public static ComputedCharacterStats Compute(BuildProfile profile, CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        var scaling = profile.Scaling;
        var baseAttributes = character.BaseAttributes.IsZero
            ? profile.BaseAttributes
            : character.BaseAttributes;

        var totalStats = StatBlock.Empty;
        foreach (var item in character.EquippedItems.Values)
        {
            if (item is not null)
                totalStats = totalStats.Add(item.Stats);
        }

        var nodeMap = new Dictionary<string, PassiveNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in profile.PassiveTree.Nodes)
        {
            if (!string.IsNullOrWhiteSpace(node.Id))
                nodeMap.TryAdd(node.Id, node);
        }

        var allocatedAll = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var attributeChoices = AttributeSet.Zero;
        int normalPassivesSpent = 0;
        int ascendancyPassivesSpent = 0;

        void AccumulateNodes(IEnumerable<string> nodeIds)
        {
            foreach (var rawId in nodeIds)
            {
                if (string.IsNullOrWhiteSpace(rawId) || !nodeMap.TryGetValue(rawId, out var node))
                    continue;

                if (!allocatedAll.Add(node.Id))
                    continue;

                totalStats = totalStats.Add(node.Stats);

                if (node.Kind == PassiveNodeKind.AttributeChoice)
                {
                    var chosen = character.AttributeChoices.TryGetValue(node.Id, out var overrideChoice)
                        ? overrideChoice
                        : (node.DefaultAttributeChoice ?? AttributeKind.Dexterity);

                    attributeChoices += AttributeSet.FromKind(chosen, node.AttributeChoiceAmount);
                }

                int cost = Math.Max(0, node.PointCost);
                if (node.IsAscendancy)
                    ascendancyPassivesSpent += cost;
                else
                    normalPassivesSpent += cost;
            }
        }

        AccumulateNodes(character.AllocatedPassiveIds);
        AccumulateNodes(character.AllocatedAscendancyIds);

        var finalAttributes = baseAttributes + totalStats.ToAttributeSet() + attributeChoices;

        int maxLife = (int)Math.Round(
            (50.0 + character.Level * scaling.BaseLifePerLevel + finalAttributes.Strength * scaling.LifePerStrength + totalStats.Life)
            * (1.0 + totalStats.LifePct / 100.0));
        int maxMana = (int)Math.Round(
            (30.0 + character.Level * scaling.BaseManaPerLevel + finalAttributes.Intelligence * scaling.ManaPerIntelligence + totalStats.Mana)
            * (1.0 + totalStats.ManaPct / 100.0));
        int maxEnergyShield = (int)Math.Round(
            totalStats.EnergyShield * (1.0 + totalStats.EnergyShieldPct / 100.0));
        int evasion = (int)Math.Round(
            totalStats.Evasion * (1.0 + totalStats.EvasionPct / 100.0));
        int armour = (int)Math.Round(
            totalStats.Armour * (1.0 + totalStats.ArmourPct / 100.0));

        var gemMap = new Dictionary<string, GemSpec>(StringComparer.OrdinalIgnoreCase);
        foreach (var gem in profile.Gems)
        {
            if (!string.IsNullOrWhiteSpace(gem.Id))
                gemMap.TryAdd(gem.Id, gem);
        }

        int spiritMax = character.SpiritMax + totalStats.Spirit;
        int spiritUsed = 0;
        var countedSpiritIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int primarySkillLevel = 1;
        int bestActivePriority = int.MaxValue;
        int bestMinionSkillLevel = 1;
        int itemGrantedFreeMinions = 0;
        var itemGrantedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in character.EquippedItems.Values)
        {
            if (item.GrantedFreeMinionCount > 0)
                itemGrantedFreeMinions += item.GrantedFreeMinionCount;
            foreach (var gs in item.GrantedSkillIds)
            {
                if (!string.IsNullOrWhiteSpace(gs))
                {
                    itemGrantedSkills.Add(gs);
                    bestMinionSkillLevel = Math.Max(bestMinionSkillLevel, Math.Max(1, item.GrantedSkillLevel));
                }
            }
        }

        var persistentMinionSpecs = new List<(GemSpec Spec, int GemLevel, int SupportCount)>();
        foreach (var owned in character.OwnedGems)
        {
            if (!owned.Enabled || string.IsNullOrWhiteSpace(owned.GemId))
                continue;

            if (!gemMap.TryGetValue(owned.GemId, out var spec))
                continue;

            if (spec.Kind == GemKind.Spirit)
            {
                bool isPersistentMinion = spec.Tags.Any(t => string.Equals(t, "Persistent", StringComparison.OrdinalIgnoreCase))
                    && spec.Tags.Any(t => string.Equals(t, "Minion", StringComparison.OrdinalIgnoreCase));
                if (isPersistentMinion)
                {
                    persistentMinionSpecs.Add((spec, Math.Max(1, owned.Level), owned.LinkedSupportIds.Count));
                    bestMinionSkillLevel = Math.Max(bestMinionSkillLevel, Math.Max(1, owned.Level));
                }
                else if (countedSpiritIds.Add(spec.Id))
                {
                    spiritUsed += Math.Max(0, spec.SpiritCost);
                }
            }
            else if (spec.Kind == GemKind.Active && spec.UpgradePriority < bestActivePriority)
            {
                bestActivePriority = spec.UpgradePriority;
                primarySkillLevel = Math.Max(1, owned.Level);
            }
        }

        // Compute integer Spirit-reserved persistent minion count (floor division: spare Spirit below 1 unit cost grants +0 minions!)
        int spiritReservedMinions = 0;
        int availForMinions = Math.Max(0, spiritMax - spiritUsed);
        if (persistentMinionSpecs.Count > 0)
        {
            var primaryMinion = persistentMinionSpecs
                .OrderBy(p => p.Spec.UpgradePriority)
                .First();
            var unitCost = Math.Max(1, primaryMinion.Spec.SpiritCost);
            if (availForMinions >= unitCost)
            {
                spiritReservedMinions = availForMinions / unitCost;
                spiritUsed += spiritReservedMinions * unitCost;
            }
        }
        int activePersistentMinionCap = itemGrantedFreeMinions + spiritReservedMinions;
        int spiritRemaining = spiritMax - spiritUsed;

        double directDps;
        double minionDps = 0.0;
        double estimatedDps;
        if (string.Equals(scaling.PrimaryOffenseMode, "Minion", StringComparison.OrdinalIgnoreCase))
        {
            // Strictly separate player direct spell DPS from Minion DPS (never count SpellDamagePct or Bow damage as Minion DPS!)
            directDps = ComputeDirectSpellTransitionDps(scaling, character, totalStats, primarySkillLevel);
            if (activePersistentMinionCap > 0)
            {
                int minionLvls = Math.Max(0, bestMinionSkillLevel - 1) + totalStats.MinionSkillLevels + totalStats.AllSkillLevels;
                double lvlMul = Math.Max(0.1, 1.0 + minionLvls * (scaling.SkillLevelDpsMultiplierPct / 100.0));
                double minionInc = Math.Max(0.1, 1.0 + (totalStats.MinionDamagePct + totalStats.IncreasedDamagePct * 0.25) / 100.0);
                double unitBaseDps = (scaling.BaseOffensePower * 0.95) * (1.0 + character.Level * 0.14);
                minionDps = activePersistentMinionCap * unitBaseDps * minionInc * lvlMul;
                estimatedDps = minionDps + directDps * 0.25;
            }
            else
            {
                estimatedDps = directDps;
            }
        }
        else
        {
            estimatedDps = ComputeEstimatedDps(
                scaling,
                character,
                totalStats,
                allocatedAll,
                primarySkillLevel);
            directDps = estimatedDps;
        }

        double estimatedEhp = ComputeEstimatedEhp(
            character.Level,
            maxLife,
            maxEnergyShield,
            evasion,
            armour,
            totalStats);

        return new ComputedCharacterStats
        {
            Attributes = finalAttributes,
            MaxLife = maxLife,
            MaxMana = maxMana,
            MaxEnergyShield = maxEnergyShield,
            Evasion = evasion,
            Armour = armour,
            FireRes = totalStats.FireRes,
            ColdRes = totalStats.ColdRes,
            LightningRes = totalStats.LightningRes,
            ChaosRes = totalStats.ChaosRes,
            MovementSpeedPct = totalStats.MovementSpeedPct,
            SpiritMax = spiritMax,
            SpiritUsed = spiritUsed,
            SpiritRemaining = spiritRemaining,
            EstimatedDps = estimatedDps,
            DirectDps = directDps,
            MinionDps = minionDps,
            ActivePersistentMinionCap = activePersistentMinionCap,
            ItemGrantedFreeMinions = itemGrantedFreeMinions,
            EstimatedEhp = estimatedEhp,
            NormalPassivesSpent = normalPassivesSpent,
            AscendancyPassivesSpent = ascendancyPassivesSpent,
            TotalStats = totalStats
        };
    }

    private static double ComputeDirectSpellTransitionDps(
        StatScalingRules scaling,
        CharacterState character,
        StatBlock totalStats,
        int primarySkillLevel)
    {
        double baseDmg = (scaling.BaseOffensePower * 0.75) * (1.0 + character.Level * 0.14) + totalStats.FlatAddedSpellDamage;
        double speed = 1.2 * (1.0 + totalStats.CastSpeedPct / 100.0);
        double inc = Math.Max(0.1, 1.0 + (totalStats.IncreasedDamagePct + totalStats.SpellDamagePct + totalStats.PhysicalDamagePct) / 100.0);
        int bonusLvls = Math.Max(0, primarySkillLevel - 1) + totalStats.SpellSkillLevels + totalStats.AllSkillLevels;
        double lvlMul = Math.Max(0.1, 1.0 + bonusLvls * 0.12);
        return Math.Max(0.0, baseDmg * speed * inc * lvlMul);
    }

    private static double ComputeEstimatedDps(
        StatScalingRules scaling,
        CharacterState character,
        StatBlock totalStats,
        HashSet<string> allocatedAll,
        int primarySkillLevel)
    {
        bool isSpell = string.Equals(scaling.PrimaryOffenseMode, "Spell", StringComparison.OrdinalIgnoreCase);
        bool isMinion = string.Equals(scaling.PrimaryOffenseMode, "Minion", StringComparison.OrdinalIgnoreCase);

        double baseDmg;
        double speed;
        double critChance;

        if (!isSpell && !isMinion)
        {
            character.EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var mainHand);
            character.EquippedItems.TryGetValue(EquipmentSlot.OffHand, out var offHand);
            var weapon = mainHand?.Weapon;

            // Data-driven unarmed keystone scaling (e.g. Hollow Palm Technique: empty hands + skill-level base + armor Evasion/ES bonuses)
            bool unarmedKeystoneActive = !string.IsNullOrWhiteSpace(scaling.UnarmedKeystoneNodeId)
                && allocatedAll.Contains(scaling.UnarmedKeystoneNodeId)
                && mainHand is null
                && offHand is null;

            if (unarmedKeystoneActive)
            {
                double armorEvasion = 0.0;
                double armorEs = 0.0;
                foreach (var (slot, item) in character.EquippedItems)
                {
                    if (slot is EquipmentSlot.Helm or EquipmentSlot.BodyArmour or EquipmentSlot.Gloves or EquipmentSlot.Boots)
                    {
                        armorEvasion += Math.Max(0.0, item.Stats.Evasion);
                        armorEs += Math.Max(0.0, item.Stats.EnergyShield);
                    }
                }

                double skillLvlBase = scaling.BaseOffensePower + Math.Max(1, primarySkillLevel) * scaling.UnarmedBaseDamagePerSkillLevel;
                baseDmg = skillLvlBase + totalStats.FlatAddedAttackDamage;
                double moreAsFromEva = scaling.UnarmedEvasionPerMoreAttackSpeedPct > 0
                    ? 1.0 + (armorEvasion / scaling.UnarmedEvasionPerMoreAttackSpeedPct) * 0.01
                    : 1.0;
                speed = 1.45 * (1.0 + totalStats.AttackSpeedPct / 100.0) * moreAsFromEva;
                double flatCritFromEs = scaling.UnarmedEsPerFlatCritPct > 0
                    ? (armorEs / scaling.UnarmedEsPerFlatCritPct) * 0.1
                    : 0.0;
                critChance = Math.Clamp((5.0 + flatCritFromEs) * (1.0 + totalStats.CritChancePct / 100.0), 0.0, 100.0);
            }
            else
            {
                double weaponAvg = weapon is not null && weapon.AverageHit > 0
                    ? weapon.AverageHit
                    : scaling.BaseOffensePower * (1.0 + character.Level * 0.12);

                baseDmg = weaponAvg + totalStats.FlatAddedAttackDamage;
                double baseAps = weapon is not null && weapon.AttacksPerSecond > 0
                    ? weapon.AttacksPerSecond
                    : 1.2;
                speed = baseAps * (1.0 + totalStats.AttackSpeedPct / 100.0);

                double baseCrit = weapon is not null && weapon.CritChancePct > 0
                    ? weapon.CritChancePct
                    : 5.0;
                critChance = Math.Clamp(baseCrit * (1.0 + totalStats.CritChancePct / 100.0), 0.0, 100.0);
            }
        }
        else
        {
            baseDmg = scaling.BaseOffensePower * (1.0 + character.Level * 0.18) + totalStats.FlatAddedSpellDamage;
            speed = 1.25 * (1.0 + totalStats.CastSpeedPct / 100.0);
            critChance = Math.Clamp(6.0 * (1.0 + totalStats.CritChancePct / 100.0), 0.0, 100.0);
        }

        double incPct = totalStats.IncreasedDamagePct;

        if (string.Equals(scaling.PrimaryElement, "Lightning", StringComparison.OrdinalIgnoreCase))
            incPct += totalStats.ElementalDamagePct + totalStats.LightningDamagePct;
        else if (string.Equals(scaling.PrimaryElement, "Fire", StringComparison.OrdinalIgnoreCase))
            incPct += totalStats.ElementalDamagePct + totalStats.FireDamagePct;
        else if (string.Equals(scaling.PrimaryElement, "Cold", StringComparison.OrdinalIgnoreCase))
            incPct += totalStats.ElementalDamagePct + totalStats.ColdDamagePct;
        else if (string.Equals(scaling.PrimaryElement, "Physical", StringComparison.OrdinalIgnoreCase))
            incPct += totalStats.PhysicalDamagePct;
        else if (string.Equals(scaling.PrimaryElement, "Chaos", StringComparison.OrdinalIgnoreCase))
            incPct += totalStats.ChaosDamagePct;
        else if (string.Equals(scaling.PrimaryElement, "Elemental", StringComparison.OrdinalIgnoreCase))
            incPct += totalStats.ElementalDamagePct;

        if (scaling.UseProjectileScaling)
            incPct += totalStats.ProjectileDamagePct;

        if (scaling.ProjectileSpeedToDamageFactor != 0.0)
            incPct += totalStats.ProjectileSpeedPct * scaling.ProjectileSpeedToDamageFactor;

        if (isSpell)
            incPct += totalStats.SpellDamagePct;
        else if (isMinion)
            incPct += totalStats.MinionDamagePct;

        foreach (var (nodeId, factor) in scaling.ConditionalScalingBonuses)
        {
            if (allocatedAll.Contains(nodeId))
                incPct += totalStats.ProjectileSpeedPct * factor;
        }

        int relevantSkillLevels = totalStats.AllSkillLevels;
        if (scaling.UseProjectileScaling)
            relevantSkillLevels += totalStats.ProjectileSkillLevels;
        if (isSpell)
            relevantSkillLevels += totalStats.SpellSkillLevels;
        if (isMinion)
            relevantSkillLevels += totalStats.MinionSkillLevels;

        int totalBonusLevels = Math.Max(0, primarySkillLevel - 1) + relevantSkillLevels;
        double skillLvlMul = Math.Max(0.1, 1.0 + totalBonusLevels * (scaling.SkillLevelDpsMultiplierPct / 100.0));

        double extraProjMul = 1.0 + Math.Max(0, totalStats.ExtraProjectiles) * (scaling.ExtraProjectileDpsMultiplierPct / 100.0);
        double moreMul = Math.Max(0.0, 1.0 + totalStats.MoreDamagePct / 100.0);
        double critMul = 1.0 + (critChance / 100.0) * Math.Max(0.0, 1.0 + totalStats.CritDamageBonusPct / 100.0);

        double rawDps = Math.Max(0.0, baseDmg)
            * Math.Max(0.1, speed)
            * Math.Max(0.0, 1.0 + incPct / 100.0)
            * moreMul
            * skillLvlMul
            * extraProjMul
            * critMul;

        return Math.Round(rawDps, 1);
    }

    private static double ComputeEstimatedEhp(
        int level,
        double maxLife,
        double maxEnergyShield,
        double evasion,
        double armour,
        StatBlock totalStats)
    {
        double clampedFire = Math.Clamp(totalStats.FireRes, -60.0, 75.0);
        double clampedCold = Math.Clamp(totalStats.ColdRes, -60.0, 75.0);
        double clampedLightning = Math.Clamp(totalStats.LightningRes, -60.0, 75.0);

        double avgEleTaken = ((1.0 - clampedFire / 100.0)
            + (1.0 - clampedCold / 100.0)
            + (1.0 - clampedLightning / 100.0)) / 3.0;

        double safeEvasion = Math.Max(0.0, evasion);
        double safeArmour = Math.Max(0.0, armour);

        double evaMul = 1.0 + Math.Min(0.60, safeEvasion / (safeEvasion + 250.0 + level * 35.0));
        double armMul = 1.0 + Math.Min(0.50, safeArmour / (safeArmour + 300.0 + level * 40.0));

        double pool = Math.Max(0.0, maxLife + maxEnergyShield);
        return Math.Round(pool / Math.Max(0.25, avgEleTaken) * evaMul * armMul, 1);
    }
}
