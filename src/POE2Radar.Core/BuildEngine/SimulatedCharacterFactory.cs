namespace POE2Radar.Core.BuildEngine;

public static class SimulatedCharacterFactory
{
    public static CharacterState CreateForProfile(
        BuildProfile profile,
        int level = 5,
        BuildGoal goal = BuildGoal.Clear)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var clampedLevel = Math.Clamp(level, 1, 100);
        var act = EstimateActFromLevel(clampedLevel);
        var spiritMax = clampedLevel >= 30 ? 60 : clampedLevel >= 10 ? 30 : 0;

        var character = new CharacterState
        {
            Name = $"{profile.Name} (Lv {clampedLevel})",
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Ascendancy = clampedLevel >= 20 ? profile.Ascendancy : "",
            Level = clampedLevel,
            Act = act,
            Goal = goal,
            BaseAttributes = profile.BaseAttributes with { },
            AvailablePassivePoints = Math.Max(0, clampedLevel - 1),
            AvailableAscendancyPoints = clampedLevel >= 45 ? 6 : clampedLevel >= 33 ? 4 : clampedLevel >= 20 ? 2 : 0,
            SpiritMax = spiritMax,
            Gold = clampedLevel * 350,
            LifeFlaskLevel = Math.Max(1, clampedLevel - 2),
            ManaFlaskLevel = Math.Max(1, clampedLevel - 2)
        };

        if (!string.IsNullOrWhiteSpace(profile.PassiveTree.ClassStartNodeId))
            character.AllocatedPassiveIds.Add(profile.PassiveTree.ClassStartNodeId);

        var (activeStage, _) = StageResolver.Resolve(profile, character);

        if (activeStage.AreaPrefixes.Count > 0)
        {
            var prefix = activeStage.AreaPrefixes[0];
            character.AreaCode = prefix.EndsWith('_') ? prefix + "1" : prefix;
        }

        var primaryWeaponType = profile.PrimaryWeaponTypes.FirstOrDefault() ?? "Weapon";
        character.EquippedItems[EquipmentSlot.MainHand] = CreateStarterWeapon(profile, primaryWeaponType, clampedLevel);
        character.EquippedItems[EquipmentSlot.Boots] = new EquipmentItem
        {
            Id = "starter_boots",
            Name = $"Starter Boots (Lv {clampedLevel})",
            NameZh = $"起步靴子（{clampedLevel} 级）",
            Slot = EquipmentSlot.Boots,
            ItemType = "Boots",
            ItemLevel = clampedLevel,
            RequiredLevel = Math.Max(1, clampedLevel - 1),
            Stats = new StatBlock
            {
                Life = 12 + (clampedLevel * 1.5),
                Evasion = 15 + (clampedLevel * 3),
                MovementSpeedPct = clampedLevel >= 15 ? 15 : 10,
                ColdRes = clampedLevel >= 10 ? 12 : 5
            }
        };

        var currentStats = StatCalculator.Compute(profile, character);
        var gemLevel = Math.Clamp((clampedLevel / 5) + 1, 1, 20);

        foreach (var setup in activeStage.SkillSetups.OrderBy(s => s.Priority))
        {
            var gem = profile.FindGem(setup.SkillId);
            if (gem is null || gem.UnlockLevel > clampedLevel)
                continue;

            if (!setup.Required && setup.Priority > 2)
                continue;

            var effectiveGemLevel = gem.MaxRecommendedLevel.HasValue
                ? Math.Min(gemLevel, gem.MaxRecommendedLevel.Value)
                : gemLevel;

            while (effectiveGemLevel > 1 && !currentStats.Attributes.Meets(gem.GetRequirementsForGemLevel(effectiveGemLevel)))
                effectiveGemLevel--;

            var linkedSupports = new List<string>();
            var maxSupportSlots = Math.Max(1, setup.MinSockets - 1);
            foreach (var supportId in setup.SupportOrder)
            {
                if (linkedSupports.Count >= maxSupportSlots)
                    break;

                var support = profile.FindGem(supportId);
                if (support is null || support.UnlockLevel > clampedLevel)
                    continue;

                if (!currentStats.Attributes.Meets(support.BaseRequirements))
                    continue;

                linkedSupports.Add(support.Id);
            }

            character.OwnedGems.Add(new OwnedGemState
            {
                GemId = gem.Id,
                Level = effectiveGemLevel,
                Sockets = Math.Max(2, setup.MinSockets),
                LinkedSupportIds = linkedSupports,
                Enabled = true
            });
        }

        var spiritOrder = goal == BuildGoal.Survival && activeStage.SpiritOrderSurvival.Count > 0
            ? activeStage.SpiritOrderSurvival
            : activeStage.SpiritOrderDefault;

        var reservedSpirit = 0;
        foreach (var spiritId in spiritOrder)
        {
            var spiritGem = profile.FindGem(spiritId);
            if (spiritGem is null || spiritGem.UnlockLevel > clampedLevel)
                continue;
            if (reservedSpirit + spiritGem.SpiritCost > character.SpiritMax)
                continue;
            if (!currentStats.Attributes.Meets(spiritGem.BaseRequirements))
                continue;

            character.OwnedGems.Add(new OwnedGemState
            {
                GemId = spiritGem.Id,
                Level = 1,
                Sockets = 2,
                Enabled = true
            });
            reservedSpirit += spiritGem.SpiritCost;
        }

        return character;
    }

    public static CharacterState CreateDeadeyeScenario(BuildProfile deadeyeProfile, string scenarioName)
    {
        ArgumentNullException.ThrowIfNull(deadeyeProfile);
        if (string.IsNullOrWhiteSpace(scenarioName))
            throw new ArgumentException("Scenario name cannot be empty.", nameof(scenarioName));

        return scenarioName.Trim().ToLowerInvariant() switch
        {
            "act1_starter" => CreateDeadeyeAct1Starter(deadeyeProfile),
            "act2_midgame" => CreateDeadeyeAct2Midgame(deadeyeProfile),
            "act5_endgame_prep" => CreateDeadeyeAct5EndgamePrep(deadeyeProfile),
            _ => throw new ArgumentException(
                $"Unknown Deadeye scenario '{scenarioName}'. Supported scenarios: act1_starter, act2_midgame, act5_endgame_prep.",
                nameof(scenarioName))
        };
    }

    private static CharacterState CreateDeadeyeAct1Starter(BuildProfile profile)
    {
        return new CharacterState
        {
            Name = "Deadeye Act 1 Starter",
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Ascendancy = "",
            Level = 5,
            Act = 1,
            AreaCode = "G1_2",
            Goal = BuildGoal.Clear,
            BaseAttributes = profile.BaseAttributes with { },
            AvailablePassivePoints = 3,
            AvailableAscendancyPoints = 0,
            SpiritMax = 30,
            Gold = 1800,
            LifeFlaskLevel = 4,
            ManaFlaskLevel = 4,
            OwnedGems =
            [
                new OwnedGemState
                {
                    GemId = "lightning_arrow",
                    Level = 2,
                    Sockets = 2,
                    LinkedSupportIds = ["chain_1"],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "lightning_rod",
                    Level = 2,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                }
            ],
            AllocatedPassiveIds =
            [
                "ranger_start",
                "start_proj_1",
                "attr_choice_1",
                "primal_small_1",
                "primal_sundering",
                "early_proj_leaf"
            ],
            AttributeChoices = new Dictionary<string, AttributeKind>(StringComparer.OrdinalIgnoreCase)
            {
                ["attr_choice_1"] = AttributeKind.Dexterity
            },
            EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
            {
                [EquipmentSlot.MainHand] = new EquipmentItem
                {
                    Id = "act1_shortbow",
                    Name = "Act 1 Crude Shortbow",
                    NameZh = "第一章粗糙短弓",
                    Slot = EquipmentSlot.MainHand,
                    ItemType = "Bow",
                    ItemLevel = 5,
                    RequiredLevel = 4,
                    RequiredAttributes = new AttributeSet(0, 14, 0),
                    Weapon = new WeaponDamageProfile(
                        PhysMin: 11,
                        PhysMax: 21,
                        ElemMin: 3,
                        ElemMax: 7,
                        AttacksPerSecond: 1.25,
                        CritChancePct: 5.5),
                    Stats = new StatBlock
                    {
                        FlatAddedAttackDamage = 3,
                        Dexterity = 4
                    }
                },
                [EquipmentSlot.Boots] = new EquipmentItem
                {
                    Id = "act1_runner_boots",
                    Name = "Act 1 Runner Boots",
                    NameZh = "第一章疾步短靴",
                    Slot = EquipmentSlot.Boots,
                    ItemType = "Boots",
                    ItemLevel = 4,
                    RequiredLevel = 3,
                    Stats = new StatBlock
                    {
                        Life = 18,
                        Evasion = 24,
                        MovementSpeedPct = 10,
                        ColdRes = 10
                    }
                }
            }
        };
    }

    private static CharacterState CreateDeadeyeAct2Midgame(BuildProfile profile)
    {
        return new CharacterState
        {
            Name = "Deadeye Act 2 Midgame",
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Ascendancy = profile.Ascendancy,
            Level = 24,
            Act = 2,
            AreaCode = "G2_3",
            Goal = BuildGoal.Boss,
            BaseAttributes = profile.BaseAttributes with { },
            AvailablePassivePoints = 4,
            AvailableAscendancyPoints = 0,
            SpiritMax = 60,
            Gold = 8500,
            LifeFlaskLevel = 22,
            ManaFlaskLevel = 22,
            OwnedGems =
            [
                new OwnedGemState
                {
                    GemId = "lightning_arrow",
                    Level = 7,
                    Sockets = 2,
                    LinkedSupportIds = ["chain_1", "rapid_attacks_1"],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "lightning_rod",
                    Level = 7,
                    Sockets = 2,
                    LinkedSupportIds = ["elemental_armament_1", "multishot_1"],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "barrage",
                    Level = 5,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "herald_of_thunder",
                    Level = 5,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                }
            ],
            AllocatedPassiveIds =
            [
                "ranger_start",
                "start_proj_1",
                "attr_choice_1",
                "primal_small_1",
                "primal_sundering",
                "attr_choice_2",
                "harness_small_1",
                "harness_the_elements",
                "catalysis_small_1",
                "catalysis"
            ],
            AttributeChoices = new Dictionary<string, AttributeKind>(StringComparer.OrdinalIgnoreCase)
            {
                ["attr_choice_1"] = AttributeKind.Dexterity,
                ["attr_choice_2"] = AttributeKind.Intelligence
            },
            AllocatedAscendancyIds =
            [
                "deadeye_start",
                "asc_small_proj_1",
                "point_blank"
            ],
            EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
            {
                [EquipmentSlot.MainHand] = new EquipmentItem
                {
                    Id = "lv16_composite_bow",
                    Name = "Lv 16 Stormstring Bow",
                    NameZh = "16 级雷弦长弓",
                    Slot = EquipmentSlot.MainHand,
                    ItemType = "Bow",
                    ItemLevel = 16,
                    RequiredLevel = 16,
                    RequiredAttributes = new AttributeSet(0, 38, 0),
                    Weapon = new WeaponDamageProfile(
                        PhysMin: 26,
                        PhysMax: 52,
                        ElemMin: 10,
                        ElemMax: 24,
                        AttacksPerSecond: 1.35,
                        CritChancePct: 6.0),
                    Stats = new StatBlock
                    {
                        Dexterity = 14,
                        FlatAddedAttackDamage = 12,
                        AttackSpeedPct = 10,
                        LightningDamagePct = 18
                    }
                },
                [EquipmentSlot.OffHand] = new EquipmentItem
                {
                    Id = "lv16_broadhead_quiver",
                    Name = "Lv 16 Broadhead Quiver",
                    NameZh = "16 级阔锋箭袋",
                    Slot = EquipmentSlot.OffHand,
                    ItemType = "Quiver",
                    ItemLevel = 16,
                    RequiredLevel = 15,
                    Stats = new StatBlock
                    {
                        FlatAddedAttackDamage = 9,
                        AttackSpeedPct = 8,
                        ProjectileSpeedPct = 18,
                        ProjectileSkillLevels = 1,
                        Dexterity = 12,
                        Life = 35
                    }
                },
                [EquipmentSlot.Ring1] = new EquipmentItem
                {
                    Id = "act2_sapphire_ring",
                    Name = "Sapphire Cold Res Ring",
                    NameZh = "蓝玉冰抗戒指",
                    Slot = EquipmentSlot.Ring1,
                    ItemType = "Ring",
                    ItemLevel = 18,
                    RequiredLevel = 14,
                    Stats = new StatBlock
                    {
                        ColdRes = 32,
                        FireRes = 15,
                        LightningRes = 15,
                        Life = 42,
                        Strength = 10,
                        Intelligence = 10
                    }
                },
                [EquipmentSlot.Boots] = new EquipmentItem
                {
                    Id = "act2_strider_boots",
                    Name = "Act 2 Strider Boots",
                    NameZh = "第二章行者战靴",
                    Slot = EquipmentSlot.Boots,
                    ItemType = "Boots",
                    ItemLevel = 18,
                    RequiredLevel = 16,
                    Stats = new StatBlock
                    {
                        MovementSpeedPct = 15,
                        Life = 48,
                        Evasion = 95,
                        FireRes = 18,
                        LightningRes = 18
                    }
                }
            }
        };
    }

    private static CharacterState CreateDeadeyeAct5EndgamePrep(BuildProfile profile)
    {
        return new CharacterState
        {
            Name = "Deadeye Act 5 Endgame Prep",
            ProfileId = profile.Id,
            ClassName = profile.ClassName,
            Ascendancy = profile.Ascendancy,
            Level = 56,
            Act = 5,
            AreaCode = "G5_1",
            Goal = BuildGoal.Survival,
            BaseAttributes = profile.BaseAttributes with { },
            AvailablePassivePoints = 5,
            AvailableAscendancyPoints = 2,
            SpiritMax = 60,
            Gold = 32000,
            LifeFlaskLevel = 42,
            ManaFlaskLevel = 42,
            OwnedGems =
            [
                new OwnedGemState
                {
                    GemId = "lightning_arrow",
                    Level = 13,
                    Sockets = 3,
                    LinkedSupportIds = ["chain_1", "rapid_attacks_1", "lightning_infusion"],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "lightning_rod",
                    Level = 13,
                    Sockets = 3,
                    LinkedSupportIds = ["elemental_armament_1", "multishot_1", "concentrated_area"],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "barrage",
                    Level = 10,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "voltaic_mark",
                    Level = 10,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "wind_dancer",
                    Level = 10,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                },
                new OwnedGemState
                {
                    GemId = "herald_of_thunder",
                    Level = 10,
                    Sockets = 2,
                    LinkedSupportIds = [],
                    Enabled = true
                }
            ],
            AllocatedPassiveIds =
            [
                "ranger_start",
                "start_proj_1",
                "attr_choice_1",
                "primal_small_1",
                "primal_sundering",
                "attr_choice_2",
                "harness_small_1",
                "harness_the_elements",
                "catalysis_small_1",
                "catalysis",
                "attr_choice_3",
                "accel_small_1",
                "acceleration",
                "calamity_small_1",
                "coming_calamity",
                "attr_choice_4",
                "fletching_small_1",
                "feathered_fletching"
            ],
            AttributeChoices = new Dictionary<string, AttributeKind>(StringComparer.OrdinalIgnoreCase)
            {
                ["attr_choice_1"] = AttributeKind.Dexterity,
                ["attr_choice_2"] = AttributeKind.Dexterity,
                ["attr_choice_3"] = AttributeKind.Intelligence,
                ["attr_choice_4"] = AttributeKind.Strength
            },
            AllocatedAscendancyIds =
            [
                "deadeye_start",
                "asc_small_proj_1",
                "point_blank",
                "asc_small_muni_1",
                "endless_munitions"
            ],
            EquippedItems = new Dictionary<EquipmentSlot, EquipmentItem>
            {
                [EquipmentSlot.MainHand] = new EquipmentItem
                {
                    Id = "ilvl46_gale_bow",
                    Name = "iLvl 46 Gale Recurve Bow",
                    NameZh = "46 物等疾风反曲弓",
                    Slot = EquipmentSlot.MainHand,
                    ItemType = "Bow",
                    ItemLevel = 46,
                    RequiredLevel = 46,
                    RequiredAttributes = new AttributeSet(0, 92, 0),
                    Weapon = new WeaponDamageProfile(
                        PhysMin: 72,
                        PhysMax: 138,
                        ElemMin: 24,
                        ElemMax: 58,
                        AttacksPerSecond: 1.42,
                        CritChancePct: 6.5),
                    Stats = new StatBlock
                    {
                        FlatAddedAttackDamage = 22,
                        AttackSpeedPct = 14,
                        Dexterity = 28,
                        LightningDamagePct = 28
                    }
                },
                [EquipmentSlot.OffHand] = new EquipmentItem
                {
                    Id = "ilvl48_feathered_quiver",
                    Name = "iLvl 48 Feathered Quiver",
                    NameZh = "48 物等羽箭箭袋",
                    Slot = EquipmentSlot.OffHand,
                    ItemType = "Quiver",
                    ItemLevel = 48,
                    RequiredLevel = 44,
                    Stats = new StatBlock
                    {
                        FlatAddedAttackDamage = 18,
                        AttackSpeedPct = 10,
                        ProjectileSpeedPct = 25,
                        ProjectileSkillLevels = 2,
                        Dexterity = 24,
                        Life = 65
                    }
                },
                [EquipmentSlot.BodyArmour] = new EquipmentItem
                {
                    Id = "ilvl48_raider_garb",
                    Name = "iLvl 48 Raider Garb",
                    NameZh = "48 物等游侠轻甲",
                    Slot = EquipmentSlot.BodyArmour,
                    ItemType = "BodyArmour",
                    ItemLevel = 48,
                    RequiredLevel = 45,
                    Stats = new StatBlock
                    {
                        Life = 95,
                        Evasion = 420,
                        FireRes = 22,
                        ColdRes = 18,
                        LightningRes = 20,
                        Strength = 18,
                        Dexterity = 26,
                        Intelligence = 24
                    }
                },
                [EquipmentSlot.Boots] = new EquipmentItem
                {
                    Id = "ilvl50_wind_greaves",
                    Name = "iLvl 50 Windstep Boots",
                    NameZh = "50 物等逐风靴",
                    Slot = EquipmentSlot.Boots,
                    ItemType = "Boots",
                    ItemLevel = 50,
                    RequiredLevel = 46,
                    Stats = new StatBlock
                    {
                        MovementSpeedPct = 25,
                        Life = 65,
                        Evasion = 190,
                        FireRes = 15,
                        ColdRes = 12,
                        LightningRes = 16
                    }
                }
            }
        };
    }

    private static EquipmentItem CreateStarterWeapon(BuildProfile profile, string weaponType, int level)
    {
        var isSpell = string.Equals(profile.Scaling.PrimaryOffenseMode, "Spell", StringComparison.OrdinalIgnoreCase);

        if (isSpell)
        {
            return new EquipmentItem
            {
                Id = $"starter_{weaponType.ToLowerInvariant()}",
                Name = $"Starter {weaponType} (Lv {level})",
                NameZh = $"起步{weaponType}（{level} 级）",
                Slot = EquipmentSlot.MainHand,
                ItemType = weaponType,
                ItemLevel = level,
                RequiredLevel = Math.Max(1, level - 1),
                Stats = new StatBlock
                {
                    Intelligence = 4 + (level / 2),
                    SpellDamagePct = 15 + (level * 1.2),
                    FlatAddedSpellDamage = 4 + (level * 0.8),
                    CastSpeedPct = 8,
                    FireDamagePct = string.Equals(profile.Scaling.PrimaryElement, "Fire", StringComparison.OrdinalIgnoreCase) ? 15 : 0,
                    ColdDamagePct = string.Equals(profile.Scaling.PrimaryElement, "Cold", StringComparison.OrdinalIgnoreCase) ? 15 : 0,
                    LightningDamagePct = string.Equals(profile.Scaling.PrimaryElement, "Lightning", StringComparison.OrdinalIgnoreCase) ? 15 : 0
                }
            };
        }

        return new EquipmentItem
        {
            Id = $"starter_{weaponType.ToLowerInvariant()}",
            Name = $"Starter {weaponType} (Lv {level})",
            NameZh = $"起步{weaponType}（{level} 级）",
            Slot = EquipmentSlot.MainHand,
            ItemType = weaponType,
            ItemLevel = level,
            RequiredLevel = Math.Max(1, level - 1),
            Weapon = new WeaponDamageProfile(
                PhysMin: 8 + (level * 1.4),
                PhysMax: 15 + (level * 2.5),
                ElemMin: 2 + (level * 0.5),
                ElemMax: 5 + (level * 1.0),
                AttacksPerSecond: 1.25,
                CritChancePct: 5.5),
            Stats = new StatBlock
            {
                Dexterity = 4 + (level / 2),
                FlatAddedAttackDamage = 2 + (level * 0.5),
                AttackSpeedPct = 6
            }
        };
    }

    private static int EstimateActFromLevel(int level) => level switch
    {
        <= 15 => 1,
        <= 30 => 2,
        <= 40 => 3,
        <= 52 => 4,
        _ => 5
    };
}
