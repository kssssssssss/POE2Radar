namespace POE2Radar.Core.BuildEngine;

public static class RequirementChecker
{
    public static List<BilingualText> CheckEquippedItems(
        BuildProfile profile,
        CharacterState character,
        ComputedCharacterStats stats)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(stats);

        var issues = new List<BilingualText>();
        bool unarmedKeystoneAllocated = !string.IsNullOrWhiteSpace(profile.Scaling.UnarmedKeystoneNodeId)
            && character.AllocatedPassiveIds.Contains(profile.Scaling.UnarmedKeystoneNodeId, StringComparer.OrdinalIgnoreCase);

        // Two-handed occupancy guard (Bow + Quiver is allowed; other 2H weapons forbid OffHand)
        if (character.EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var mh)
            && mh is not null
            && character.EquippedItems.TryGetValue(EquipmentSlot.OffHand, out var oh)
            && oh is not null)
        {
            bool isBow = mh.ItemType.Contains("Bow", StringComparison.OrdinalIgnoreCase);
            bool isQuiver = oh.ItemType.Contains("Quiver", StringComparison.OrdinalIgnoreCase);
            bool twoHand = mh.IsTwoHanded || mh.ItemType.Contains("Quarterstaff", StringComparison.OrdinalIgnoreCase) || mh.ItemType.Contains("Staff", StringComparison.OrdinalIgnoreCase) || isBow;
            if (twoHand && !(isBow && isQuiver))
            {
                issues.Add(new BilingualText(
                    $"Two-handed Main Hand '{mh.Name}' cannot be equipped together with Off Hand '{oh.Name}'.",
                    $"双手主手「{(string.IsNullOrWhiteSpace(mh.NameZh) ? mh.Name : mh.NameZh)}」不可与副手「{(string.IsNullOrWhiteSpace(oh.NameZh) ? oh.Name : oh.NameZh)}」同时装备。"));
            }
        }

        // Unarmed keystone constraint: once allocated, equipping MainHand or OffHand breaks Hollow Palm / Unarmed condition
        if (unarmedKeystoneAllocated)
        {
            if (character.EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var armedMh) && armedMh is not null)
            {
                issues.Add(new BilingualText(
                    $"Main Hand '{armedMh.Name}' invalidates unarmed keystone '{profile.Scaling.UnarmedKeystoneNodeId}' (both hand slots must stay empty).",
                    $"主手装备「{(string.IsNullOrWhiteSpace(armedMh.NameZh) ? armedMh.Name : armedMh.NameZh)}」会破坏空手基石「{profile.Scaling.UnarmedKeystoneNodeId}」（主副手必须保持空置）。"));
            }
            if (character.EquippedItems.TryGetValue(EquipmentSlot.OffHand, out var armedOh) && armedOh is not null)
            {
                issues.Add(new BilingualText(
                    $"Off Hand '{armedOh.Name}' invalidates unarmed keystone '{profile.Scaling.UnarmedKeystoneNodeId}' (both hand slots must stay empty).",
                    $"副手装备「{(string.IsNullOrWhiteSpace(armedOh.NameZh) ? armedOh.Name : armedOh.NameZh)}」会破坏空手基石「{profile.Scaling.UnarmedKeystoneNodeId}」（主副手必须保持空置）。"));
            }
        }

        foreach (var (slot, item) in character.EquippedItems.OrderBy(kv => kv.Key))
        {
            if (item is null)
                continue;

            var (enName, zhName) = GetItemNames(item, slot);
            var (slotEn, slotZh) = GetSlotNames(slot);

            if (item.RequiredLevel > character.Level)
            {
                int diff = item.RequiredLevel - character.Level;
                issues.Add(new BilingualText(
                    $"Equipped {slotEn} '{enName}' requires Level {item.RequiredLevel} (current Lv {character.Level}, short by {diff}).",
                    $"已装备的{slotZh}「{zhName}」需要等级 {item.RequiredLevel}（当前 {character.Level} 级，差 {diff} 级）。"));
            }

            var shortfall = stats.Attributes.Shortfall(item.RequiredAttributes);
            if (!shortfall.IsZero)
            {
                var (sfEn, sfZh) = FormatAttributeShortfall(shortfall);
                issues.Add(new BilingualText(
                    $"Equipped {slotEn} '{enName}' attribute requirement not met (short: {sfEn}).",
                    $"已装备的{slotZh}「{zhName}」属性需求不足（缺少：{sfZh}）。"));
            }

            if (slot == EquipmentSlot.MainHand
                && profile.PrimaryWeaponTypes.Count > 0
                && !MatchesWeaponType(item.ItemType, profile.PrimaryWeaponTypes))
            {
                string expected = string.Join("/", profile.PrimaryWeaponTypes);
                string actualEn = string.IsNullOrWhiteSpace(item.ItemType) ? "Unknown" : item.ItemType;
                string actualZh = string.IsNullOrWhiteSpace(item.ItemType) ? "未知" : item.ItemType;
                issues.Add(new BilingualText(
                    $"Main Hand '{enName}' type '{actualEn}' does not match profile weapon type ({expected}).",
                    $"主手装备「{zhName}」类型「{actualZh}」不符合流派主武器要求（{expected}）。"));
            }
        }

        return issues;
    }

    public static List<BilingualText> CheckOwnedGems(
        BuildProfile profile,
        CharacterState character,
        ComputedCharacterStats stats)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(stats);

        var issues = new List<BilingualText>();
        var gemMap = BuildGemMap(profile);
        string mainHandType = GetMainHandType(character);
        bool unarmedKeystoneAllocated = !string.IsNullOrWhiteSpace(profile.Scaling.UnarmedKeystoneNodeId)
            && character.AllocatedPassiveIds.Contains(profile.Scaling.UnarmedKeystoneNodeId, StringComparer.OrdinalIgnoreCase)
            && !character.EquippedItems.ContainsKey(EquipmentSlot.MainHand)
            && !character.EquippedItems.ContainsKey(EquipmentSlot.OffHand);
        if (unarmedKeystoneAllocated)
            mainHandType = "Unarmed|Quarterstaff";

        foreach (var owned in character.OwnedGems)
        {
            if (!owned.Enabled || string.IsNullOrWhiteSpace(owned.GemId))
                continue;

            if (!gemMap.TryGetValue(owned.GemId, out var spec))
                continue;

            var (enName, zhName) = GetGemNames(spec);
            int gemLevel = Math.Max(1, owned.Level);

            if (character.Level < spec.UnlockLevel)
            {
                int diff = spec.UnlockLevel - character.Level;
                issues.Add(new BilingualText(
                    $"Gem '{enName}' requires Level {spec.UnlockLevel} (current Lv {character.Level}, short by {diff}).",
                    $"宝石「{zhName}」需要等级 {spec.UnlockLevel}（当前 {character.Level} 级，差 {diff} 级）。"));
            }

            var reqAttrs = spec.GetRequirementsForGemLevel(gemLevel);
            var attrShortfall = stats.Attributes.Shortfall(reqAttrs);
            if (!attrShortfall.IsZero)
            {
                var (sfEn, sfZh) = FormatAttributeShortfall(attrShortfall);
                issues.Add(new BilingualText(
                    $"Gem '{enName}' (Lv {gemLevel}) attribute requirement not met (short: {sfEn}).",
                    $"宝石「{zhName}」（{gemLevel} 级）属性需求不足（缺少：{sfZh}）。"));
            }

            if (spec.RequiredWeaponTypes.Count > 0 && !MatchesWeaponType(mainHandType, spec.RequiredWeaponTypes))
            {
                string expected = string.Join("/", spec.RequiredWeaponTypes);
                string actualEn = string.IsNullOrWhiteSpace(mainHandType) ? "None" : mainHandType;
                string actualZh = string.IsNullOrWhiteSpace(mainHandType) ? "未装备" : mainHandType;
                issues.Add(new BilingualText(
                    $"Gem '{enName}' requires weapon type {expected} (equipped Main Hand: {actualEn}).",
                    $"宝石「{zhName}」需要武器类型 {expected}（当前主手：{actualZh}）。"));
            }

            if (owned.LinkedSupportIds.Count > owned.Sockets)
            {
                issues.Add(new BilingualText(
                    $"Gem '{enName}' has {owned.LinkedSupportIds.Count} linked supports, exceeding its {owned.Sockets} socket(s).",
                    $"宝石「{zhName}」连接了 {owned.LinkedSupportIds.Count} 颗辅助宝石，超过当前 {owned.Sockets} 个插槽。"));
            }

            foreach (var supportId in owned.LinkedSupportIds)
            {
                if (string.IsNullOrWhiteSpace(supportId))
                    continue;

                if (!gemMap.TryGetValue(supportId, out var supportSpec))
                {
                    issues.Add(new BilingualText(
                        $"Support '{supportId}' linked to '{enName}' is not defined in this build profile.",
                        $"连接到「{zhName}」的辅助宝石「{supportId}」未在当前流派配置中定义。"));
                    continue;
                }

                var (supEn, supZh) = GetGemNames(supportSpec);

                if (supportSpec.Kind != GemKind.Support)
                {
                    issues.Add(new BilingualText(
                        $"Linked gem '{supEn}' on '{enName}' is not a Support gem.",
                        $"连接到「{zhName}」的「{supZh}」不是辅助宝石。"));
                }

                if (character.Level < supportSpec.UnlockLevel)
                {
                    int diff = supportSpec.UnlockLevel - character.Level;
                    issues.Add(new BilingualText(
                        $"Support '{supEn}' on '{enName}' requires Level {supportSpec.UnlockLevel} (short by {diff}).",
                        $"「{zhName}」上的辅助宝石「{supZh}」需要等级 {supportSpec.UnlockLevel}（差 {diff} 级）。"));
                }

                var supShortfall = stats.Attributes.Shortfall(supportSpec.GetRequirementsForGemLevel(1));
                if (!supShortfall.IsZero)
                {
                    var (sfEn, sfZh) = FormatAttributeShortfall(supShortfall);
                    issues.Add(new BilingualText(
                        $"Support '{supEn}' on '{enName}' attribute requirement not met (short: {sfEn}).",
                        $"「{zhName}」上的辅助宝石「{supZh}」属性需求不足（缺少：{sfZh}）。"));
                }

                if (!AreTagsCompatible(spec, supportSpec))
                {
                    issues.Add(new BilingualText(
                        $"Support '{supEn}' is not tag-compatible with '{enName}'.",
                        $"辅助宝石「{supZh}」与技能「{zhName}」的标签不兼容。"));
                }
            }

            if (spec.MaxRecommendedLevel.HasValue && gemLevel > spec.MaxRecommendedLevel.Value)
            {
                string noteEn = string.IsNullOrWhiteSpace(spec.StopLevelingNote)
                    ? $"Gem '{enName}' is Lv {gemLevel}, above recommended max Lv {spec.MaxRecommendedLevel.Value}."
                    : $"Gem '{enName}' is Lv {gemLevel} (recommended max Lv {spec.MaxRecommendedLevel.Value}): {spec.StopLevelingNote}";
                string noteZh = string.IsNullOrWhiteSpace(spec.StopLevelingNoteZh)
                    ? $"宝石「{zhName}」当前 {gemLevel} 级，超过建议上限 {spec.MaxRecommendedLevel.Value} 级。"
                    : $"宝石「{zhName}」当前 {gemLevel} 级（建议上限 {spec.MaxRecommendedLevel.Value} 级）：{spec.StopLevelingNoteZh}";
                issues.Add(new BilingualText(noteEn, noteZh));
            }
        }

        if (stats.SpiritRemaining < 0)
        {
            int deficit = -stats.SpiritRemaining;
            issues.Add(new BilingualText(
                $"Spirit overflow: active Spirit gems require {stats.SpiritUsed}, exceeding max Spirit {stats.SpiritMax} by {deficit}.",
                $"精魂超限：当前启用的精魂技能共需 {stats.SpiritUsed} 精魂，超出上限 {stats.SpiritMax}（缺 {deficit} 点）。"));
        }

        return issues;
    }

    public static (List<GemRequirementReport> AvailableNow, List<GemRequirementReport> NextToAcquire, List<GemRequirementReport> Deferred) EvaluateStageGems(
        BuildProfile profile,
        BuildStage stage,
        CharacterState character,
        ComputedCharacterStats stats)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(stats);

        var availableNow = new List<GemRequirementReport>();
        var nextToAcquire = new List<GemRequirementReport>();
        var deferred = new List<GemRequirementReport>();

        var gemMap = BuildGemMap(profile);
        var ownedMap = BuildOwnedGemMap(character);
        string mainHandType = GetMainHandType(character);
        bool unarmedKeystoneAllocated = !string.IsNullOrWhiteSpace(profile.Scaling.UnarmedKeystoneNodeId)
            && character.AllocatedPassiveIds.Contains(profile.Scaling.UnarmedKeystoneNodeId, StringComparer.OrdinalIgnoreCase)
            && !character.EquippedItems.ContainsKey(EquipmentSlot.MainHand)
            && !character.EquippedItems.ContainsKey(EquipmentSlot.OffHand);
        if (unarmedKeystoneAllocated)
            mainHandType = "Unarmed|Quarterstaff";
        var evaluatedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int spiritBudgetRemaining = Math.Max(0, stats.SpiritMax);

        foreach (var setup in stage.SkillSetups.OrderBy(s => s.Priority))
        {
            if (string.IsNullOrWhiteSpace(setup.SkillId) || !gemMap.TryGetValue(setup.SkillId, out var spec))
                continue;

            if (!evaluatedIds.Add(spec.Id))
                continue;

            var report = EvaluateSingleGem(
                spec,
                setup,
                gemMap,
                ownedMap,
                character,
                stats,
                mainHandType,
                ref spiritBudgetRemaining);

            AddToBucket(report, availableNow, nextToAcquire, deferred);
        }

        var spiritOrder = character.Goal == BuildGoal.Survival
            ? (stage.SpiritOrderSurvival.Count > 0 ? stage.SpiritOrderSurvival : stage.SpiritOrderDefault)
            : (stage.SpiritOrderDefault.Count > 0 ? stage.SpiritOrderDefault : stage.SpiritOrderSurvival);

        foreach (var spiritId in spiritOrder)
        {
            if (string.IsNullOrWhiteSpace(spiritId) || !gemMap.TryGetValue(spiritId, out var spec))
                continue;

            if (!evaluatedIds.Add(spec.Id))
                continue;

            var report = EvaluateSingleGem(
                spec,
                setup: null,
                gemMap,
                ownedMap,
                character,
                stats,
                mainHandType,
                ref spiritBudgetRemaining);

            AddToBucket(report, availableNow, nextToAcquire, deferred);
        }

        return (availableNow, nextToAcquire, deferred);
    }

    private static GemRequirementReport EvaluateSingleGem(
        GemSpec spec,
        StageSkillSetup? setup,
        Dictionary<string, GemSpec> gemMap,
        Dictionary<string, OwnedGemState> ownedMap,
        CharacterState character,
        ComputedCharacterStats stats,
        string mainHandType,
        ref int spiritBudgetRemaining)
    {
        var (enName, zhName) = GetGemNames(spec);
        bool hasOwnedRecord = ownedMap.TryGetValue(spec.Id, out var owned);
        bool isOwned = hasOwnedRecord && owned is not null && owned.Enabled;
        int gemLevel = owned is not null ? Math.Max(1, owned.Level) : 1;

        var missingReasons = new List<BilingualText>();

        int levelShortfall = Math.Max(0, spec.UnlockLevel - character.Level);
        if (levelShortfall > 0)
        {
            missingReasons.Add(new BilingualText(
                $"Requires Level {spec.UnlockLevel} (current Lv {character.Level}, short by {levelShortfall}).",
                $"需要等级 {spec.UnlockLevel}（当前 {character.Level} 级，差 {levelShortfall} 级）。"));
        }

        var reqAttrs = spec.GetRequirementsForGemLevel(gemLevel);
        var attrShortfall = stats.Attributes.Shortfall(reqAttrs);
        if (!attrShortfall.IsZero)
        {
            var (sfEn, sfZh) = FormatAttributeShortfall(attrShortfall);
            missingReasons.Add(new BilingualText(
                $"Requires attributes: short by {sfEn}.",
                $"属性不足：缺少 {sfZh}。"));
        }

        bool weaponOk = spec.RequiredWeaponTypes.Count == 0
            || MatchesWeaponType(mainHandType, spec.RequiredWeaponTypes);
        if (!weaponOk)
        {
            string expected = string.Join("/", spec.RequiredWeaponTypes);
            string actualEn = string.IsNullOrWhiteSpace(mainHandType) ? "None" : mainHandType;
            string actualZh = string.IsNullOrWhiteSpace(mainHandType) ? "未装备" : mainHandType;
            missingReasons.Add(new BilingualText(
                $"Requires weapon type {expected} (current Main Hand: {actualEn}).",
                $"需要武器类型 {expected}（当前主手：{actualZh}）。"));
        }

        int spiritShortfall = 0;
        if (spec.SpiritCost > 0)
        {
            if (spec.SpiritCost > spiritBudgetRemaining)
            {
                spiritShortfall = spec.SpiritCost - spiritBudgetRemaining;
                missingReasons.Add(new BilingualText(
                    $"Requires {spec.SpiritCost} Spirit, but only {spiritBudgetRemaining} Spirit remains (short by {spiritShortfall}).",
                    $"需要 {spec.SpiritCost} 精魂，但按顺位仅剩 {spiritBudgetRemaining} 精魂（差 {spiritShortfall} 点）。"));
            }
        }

        bool meetsAll = levelShortfall == 0 && attrShortfall.IsZero && weaponOk && spiritShortfall == 0;
        if (meetsAll && spec.SpiritCost > 0)
            spiritBudgetRemaining -= spec.SpiritCost;

        var recommendedSupports = new List<string>();
        var usableSupports = new List<string>();
        var blockedSupports = new List<GemRequirementReport>();

        if (setup is not null && setup.SupportOrder.Count > 0)
        {
            int socketCap = owned is not null ? Math.Max(0, owned.Sockets) : int.MaxValue;

            foreach (var supportId in setup.SupportOrder)
            {
                if (string.IsNullOrWhiteSpace(supportId))
                    continue;

                recommendedSupports.Add(supportId);

                if (!gemMap.TryGetValue(supportId, out var supSpec))
                {
                    blockedSupports.Add(new GemRequirementReport
                    {
                        GemId = supportId,
                        Name = supportId,
                        NameZh = supportId,
                        Kind = GemKind.Support,
                        Status = RequirementStatus.Deferred,
                        MeetsAll = false,
                        MissingReasons =
                        [
                            new BilingualText(
                                $"Support '{supportId}' is not defined in this build profile.",
                                $"辅助宝石「{supportId}」未在当前流派配置中定义。")
                        ]
                    });
                    continue;
                }

                var (supEn, supZh) = GetGemNames(supSpec);
                var supReasons = new List<BilingualText>();

                int supLevelShortfall = Math.Max(0, supSpec.UnlockLevel - character.Level);
                if (supLevelShortfall > 0)
                {
                    supReasons.Add(new BilingualText(
                        $"Requires Level {supSpec.UnlockLevel} (short by {supLevelShortfall}).",
                        $"需要等级 {supSpec.UnlockLevel}（差 {supLevelShortfall} 级）。"));
                }

                var supAttrShortfall = stats.Attributes.Shortfall(supSpec.GetRequirementsForGemLevel(1));
                if (!supAttrShortfall.IsZero)
                {
                    var (sfEn, sfZh) = FormatAttributeShortfall(supAttrShortfall);
                    supReasons.Add(new BilingualText(
                        $"Attributes short by {sfEn}.",
                        $"属性缺少 {sfZh}。"));
                }

                if (!AreTagsCompatible(spec, supSpec))
                {
                    supReasons.Add(new BilingualText(
                        $"Tags incompatible with '{enName}'.",
                        $"与「{zhName}」的技能标签不兼容。"));
                }

                bool hasSocketRoom = usableSupports.Count < socketCap;
                if (supReasons.Count == 0 && !hasSocketRoom)
                {
                    supReasons.Add(new BilingualText(
                        $"Requires socket #{usableSupports.Count + 1} on '{enName}' (currently {socketCap} socket(s)).",
                        $"需要「{zhName}」的第 {usableSupports.Count + 1} 个辅助孔（当前仅 {socketCap} 孔）。"));
                }

                if (supReasons.Count == 0)
                {
                    usableSupports.Add(supSpec.Id);
                }
                else
                {
                    blockedSupports.Add(new GemRequirementReport
                    {
                        GemId = supSpec.Id,
                        Name = supEn,
                        NameZh = supZh,
                        Kind = supSpec.Kind,
                        Status = RequirementStatus.Deferred,
                        MeetsAll = false,
                        MissingReasons = supReasons,
                        AttributeShortfall = supAttrShortfall,
                        LevelShortfall = supLevelShortfall
                    });
                }
            }
        }

        RequirementStatus status = meetsAll
            ? (isOwned ? RequirementStatus.AvailableNow : RequirementStatus.NextToAcquire)
            : RequirementStatus.Deferred;

        return new GemRequirementReport
        {
            GemId = spec.Id,
            Name = enName,
            NameZh = zhName,
            Kind = spec.Kind,
            Status = status,
            MeetsAll = meetsAll,
            MissingReasons = missingReasons,
            AttributeShortfall = attrShortfall,
            LevelShortfall = levelShortfall,
            SpiritShortfall = spiritShortfall,
            RecommendedSupports = recommendedSupports,
            UsableSupports = usableSupports,
            BlockedSupports = blockedSupports
        };
    }

    private static void AddToBucket(
        GemRequirementReport report,
        List<GemRequirementReport> availableNow,
        List<GemRequirementReport> nextToAcquire,
        List<GemRequirementReport> deferred)
    {
        switch (report.Status)
        {
            case RequirementStatus.AvailableNow:
                availableNow.Add(report);
                break;
            case RequirementStatus.NextToAcquire:
                nextToAcquire.Add(report);
                break;
            default:
                deferred.Add(report);
                break;
        }
    }

    private static Dictionary<string, GemSpec> BuildGemMap(BuildProfile profile)
    {
        var map = new Dictionary<string, GemSpec>(StringComparer.OrdinalIgnoreCase);
        foreach (var gem in profile.Gems)
        {
            if (!string.IsNullOrWhiteSpace(gem.Id))
                map.TryAdd(gem.Id, gem);
        }

        return map;
    }

    private static Dictionary<string, OwnedGemState> BuildOwnedGemMap(CharacterState character)
    {
        var map = new Dictionary<string, OwnedGemState>(StringComparer.OrdinalIgnoreCase);
        foreach (var owned in character.OwnedGems)
        {
            if (string.IsNullOrWhiteSpace(owned.GemId))
                continue;

            if (!map.TryGetValue(owned.GemId, out var existing) || (!existing.Enabled && owned.Enabled))
                map[owned.GemId] = owned;
        }

        return map;
    }

    private static string GetMainHandType(CharacterState character) =>
        character.EquippedItems.TryGetValue(EquipmentSlot.MainHand, out var mainHand) && mainHand is not null
            ? mainHand.ItemType
            : string.Empty;

    private static bool MatchesWeaponType(string equippedType, List<string> allowedTypes)
    {
        if (string.IsNullOrWhiteSpace(equippedType))
            return false;

        foreach (var part in equippedType.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var allowed in allowedTypes)
            {
                if (string.Equals(part, allowed, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    private static bool AreTagsCompatible(GemSpec skill, GemSpec support)
    {
        if (support.SupportedTags.Count == 0 || skill.Tags.Count == 0)
            return true;

        foreach (var supportedTag in support.SupportedTags)
        {
            if (skill.Tags.Contains(supportedTag, StringComparer.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static (string En, string Zh) GetGemNames(GemSpec spec)
    {
        string en = string.IsNullOrWhiteSpace(spec.Name) ? spec.Id : spec.Name;
        string zh = string.IsNullOrWhiteSpace(spec.NameZh) ? en : spec.NameZh;
        return (en, zh);
    }

    private static (string En, string Zh) GetItemNames(EquipmentItem item, EquipmentSlot slot)
    {
        string en = string.IsNullOrWhiteSpace(item.Name)
            ? (string.IsNullOrWhiteSpace(item.Id) ? slot.ToString() : item.Id)
            : item.Name;
        string zh = string.IsNullOrWhiteSpace(item.NameZh) ? en : item.NameZh;
        return (en, zh);
    }

    private static (string En, string Zh) GetSlotNames(EquipmentSlot slot) => slot switch
    {
        EquipmentSlot.MainHand => ("Main Hand", "主手"),
        EquipmentSlot.OffHand => ("Off Hand", "副手"),
        EquipmentSlot.Helm => ("Helm", "头盔"),
        EquipmentSlot.BodyArmour => ("Body Armour", "胸甲"),
        EquipmentSlot.Gloves => ("Gloves", "手套"),
        EquipmentSlot.Boots => ("Boots", "鞋子"),
        EquipmentSlot.Amulet => ("Amulet", "项链"),
        EquipmentSlot.Ring1 => ("Ring 1", "戒指 1"),
        EquipmentSlot.Ring2 => ("Ring 2", "戒指 2"),
        EquipmentSlot.Belt => ("Belt", "腰带"),
        EquipmentSlot.LifeFlask => ("Life Flask", "生命药瓶"),
        EquipmentSlot.ManaFlask => ("Mana Flask", "魔力药瓶"),
        EquipmentSlot.Charm1 => ("Charm", "护符"),
        _ => (slot.ToString(), slot.ToString())
    };

    private static (string En, string Zh) FormatAttributeShortfall(AttributeSet shortfall)
    {
        var enParts = new List<string>(3);
        var zhParts = new List<string>(3);

        if (shortfall.Strength > 0)
        {
            enParts.Add($"Str +{shortfall.Strength}");
            zhParts.Add($"力量 +{shortfall.Strength}");
        }

        if (shortfall.Dexterity > 0)
        {
            enParts.Add($"Dex +{shortfall.Dexterity}");
            zhParts.Add($"敏捷 +{shortfall.Dexterity}");
        }

        if (shortfall.Intelligence > 0)
        {
            enParts.Add($"Int +{shortfall.Intelligence}");
            zhParts.Add($"智力 +{shortfall.Intelligence}");
        }

        return (string.Join(", ", enParts), string.Join("、", zhParts));
    }

    /// <summary>
    /// Normalizes a requirement-issue message to its canonical subject+kind key by stripping
    /// variable numeric shortfall amounts (e.g. "short by Dex +25" vs "short by Dex +5"),
    /// so partially improving an existing attribute/spirit gap is never misclassified as a newly broken requirement.
    /// </summary>
    public static string NormalizeIssueKey(string en)
    {
        if (string.IsNullOrWhiteSpace(en)) return "";
        var s = en.Trim();
        int idx = s.IndexOf(" (short", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) s = s[..idx];
        idx = s.IndexOf(" (current", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) s = s[..idx];
        idx = s.IndexOf(": short by", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) s = s[..idx];
        idx = s.IndexOf(" — short by", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) s = s[..idx];
        idx = s.IndexOf(" short by", StringComparison.OrdinalIgnoreCase);
        if (idx > 0) s = s[..idx];
        return s.TrimEnd('.', ' ', ':');
    }
}
