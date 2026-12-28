using System.Numerics;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;

namespace POE2Radar.Core.Agent;

public enum InteractableKind
{
    None,
    QuestOrPoiObject,
    ValuableChest,
    CommonChest,
    FieldQuestNpc,
    TownNpc,
    Transition,
    Portal,
    Stash,
    Waypoint,
    Checkpoint,
}

public enum ProjectedHazardKind
{
    BurstTelegraph,
    GroundDegen,
    Projectile,
    ChasingActor,
    BossAction,
}

public readonly record struct ProjectedInteractable(
    uint Id,
    Vector2 Grid,
    float Distance,
    InteractableKind Kind,
    string ShortName,
    string Metadata,
    bool IsInteractableNow,
    Poe2Live.EntityDot Raw,
    bool HasLabelPoint = false,
    int LabelScreenX = 0,
    int LabelScreenY = 0);

public readonly record struct ProjectedActor(
    uint Id,
    Vector2 Grid,
    float Distance,
    int HpCur,
    int HpMax,
    bool IsBoss,
    bool IsTargetable,
    string ShortName,
    string Metadata,
    Poe2Live.EntityActionState? Action,
    bool IsFrozen = false,
    bool HasContagion = false,
    bool HasEssenceDrain = false,
    bool HasCurse = false,
    IReadOnlyList<MemoryBuffSnapshot>? Buffs = null);

public readonly record struct ProjectedHazard(
    uint EntityId,
    ProjectedHazardKind Kind,
    GroundHazard Hazard);

public readonly record struct ProjectedLoot(
    string Key,
    uint EntityId,
    Vector2 Grid,
    float Distance,
    int Priority,
    LootKind Kind,
    string Label,
    string Metadata,
    bool HasScreenPoint,
    int ScreenX,
    int ScreenY);

public readonly record struct AgentLootFilter(
    bool Enabled = true,
    bool QuestItems = true,
    bool Currency = true,
    bool Gems = true,
    bool Gold = true,
    bool Equipment = true,
    bool Flasks = true,
    IReadOnlyList<string>? Whitelist = null,
    IReadOnlyList<string>? Blacklist = null)
{
    public AgentLootFilter()
        : this(true, true, true, true, true, true, true, null, null) { }

    public static readonly AgentLootFilter Default = new();
}

public readonly record struct TownUiState(
    bool IsTownArea,
    bool IsVendorOpen,
    bool IsInventoryOpen,
    bool IsDialogOpen,
    bool IsProgressionPanelOpen,
    bool IsStashOrRewardOpen,
    bool HasBlockingModal,
    bool HasQuestRewardModal = false)
{
    public bool IsStationaryTownUi =>
        IsTownArea && (IsVendorOpen || IsInventoryOpen || IsDialogOpen || IsProgressionPanelOpen || IsStashOrRewardOpen);
}

public sealed record AgentFrame(
    long VirtualMs,
    bool InGame,
    string AreaCode,
    uint AreaHash,
    Vector2 PlayerGrid,
    float HpPct,
    float ManaPct,
    float EsPct,
    bool IsDead,
    int OccupiedBagCells,
    int TotalBagCells,
    bool HasOpenInventoryScan,
    bool CanFit2x2,
    TownUiState Ui,
    IReadOnlyList<ProjectedActor> Hostiles,
    IReadOnlyList<ProjectedActor> Bosses,
    IReadOnlyList<ProjectedActor> DeadBosses,
    IReadOnlyList<ProjectedHazard> Hazards,
    IReadOnlyList<ProjectedInteractable> Interactables,
    IReadOnlyList<string> CompletedInteractableMetadatas,
    IReadOnlyList<ProjectedLoot> LootItems,
    Poe2Live.TerrainData? Terrain,
    bool HasUnspentPassivePoints = false,
    bool HasPersistentInventory = false,
    bool HasConsumableQuestReward = false,
    bool HasCursorItem = false,
    bool IsLifeFlaskActive = false,
    bool IsManaFlaskActive = false,
    bool HasDangerousAilment = false,
    bool HasUsableLifeFlask = true,
    bool HasUsableManaFlask = true,
    int LifeFlaskUsesRemaining = 0,
    int DeployedObjectCount = 0)
{
    public bool HasActiveBoss => Bosses.Count > 0;
    public float BagFillRatio => TotalBagCells > 0 ? Math.Clamp((float)OccupiedBagCells / TotalBagCells, 0f, 1f) : 0f;
}

public static class PerceptionProjection
{
    private static readonly string[] ChestPropClutterKeywords =
    [
        "Manor/Bottle", "Manor/Jug", "Empty", "SmashableProps"
    ];

    private static readonly string[] NonInteractableDecorKeywords =
    [
        "Checkpoint", "Waypoint", "HealingWell",
        "Blocker", "CraftingBench", "SalvageBench", "ReforgingBench", "Bench", "ZombieCorpse", "Decoration",
        "Posting", "Noticeboard", "Lore", "Glyph", "Signpost", "Roadsign",
        "Gravestone", "Headstone", "Tombstone", "Plaque", "Monument",
        "TreeOfSoulsRoots", "TreeOfSoulsBodies", "GrimTangleRoots",
        "BossMedallion", "NormalMedallion",
        "SummonAllyVarek", "VarekCrafting",
        "Monolith",
        "Manor/Bottle", "Manor/Jug", "SmashableProps",
        "RitualRuneObject", "RitualRuneLight", "BloodPool", "BossRitualForceField", "ForceField"
    ];

    private static readonly string[] QuestObjectKeywords =
    [
        "PrisonerCartDoor", "CaravanDoor", "WagonDoor", "CartDoor",
        "CampsiteChest", "CampChest", "QuestChest", "TutorialChest", "AbandonedStash",
        "Supply", "Supplies", "Cache", "Strongbox", "Smuggler", "Treasure",
        "CorpseTree", "TreeOfSouls", "NailStake", "Shrine", "Altar", "Obelisk",
        "RustKingInert", "Ritual", "Memorial", "Guillotine", "Cage", "Lever", "QuestObject"
    ];

    private static readonly string[] ValuableChestKeywords =
    [
        "Suppl", "Supply", "Supplies", "Cache", "Strongbox", "Chest", "Crate", "Cargo", "Trunk", "Stash",
        "Casket", "Coffer", "Coffin", "Sack", "Box", "Lockbox", "Reliquary", "Cairn",
        "Armour", "Weapon", "Basket", "Urn", "Barrel",
        "Corpse", "Stump", "Sarcophagus",
        "貨箱", "寶箱", "货箱", "宝箱", "木箱"
    ];

    private static readonly string[] StandaloneContainerObjectKeywords =
    [
        "Crate", "Cargo", "Chest", "Strongbox", "Coffer", "Lockbox", "Supply", "Supplies", "Cache", "Trunk",
        "貨箱", "寶箱", "货箱", "宝箱"
    ];

    public static bool IsTownArea(string? areaCode)
        => !string.IsNullOrEmpty(areaCode) && areaCode.Contains("_town", StringComparison.OrdinalIgnoreCase);

    public static TownUiState ProjectTownUi(
        string? areaCode,
        Poe2Live.InventoryUiInfo? inventoryUi,
        Poe2Live.NpcDialogInfo? npcDialog,
        Poe2Live.ProgressionUiInfo? progressionUi,
        Poe2Live.ModalOverlayInfo? modalOverlay)
    {
        var inTown = IsTownArea(areaCode);
        var vendorOpen = inventoryUi is { IsVendorWindowOpen: true };
        var invOpen = inventoryUi is { IsInventoryOpen: true };
        var dialogOpen = npcDialog is { IsOpen: true };
        var progOpen = progressionUi is { IsPassiveTreeOpen: true } or { IsSkillsPanelOpen: true } or { IsGemCutPanelOpen: true };
        var questRewardOpen = modalOverlay is { IsOpen: true, Kind: "QuestReward" };
        var stashOrReward = modalOverlay is { IsOpen: true, Kind: "Stash" or "QuestReward" };
        var blockingModal = modalOverlay is { IsOpen: true } && !stashOrReward;
        return new TownUiState(inTown, vendorOpen, invOpen, dialogOpen, progOpen, stashOrReward, blockingModal, questRewardOpen);
    }

    public static InteractableKind ClassifyInteractable(Poe2Live.EntityDot e, string? areaCode, out bool isInteractableNow)
    {
        isInteractableNow = e.HasTargetableComponent && e.IsTargetable && !e.Opened && !e.IsLocked && !e.IconComplete;
        if (!isInteractableNow)
            return InteractableKind.None;

        var meta = e.Metadata ?? "";
        if (e.Category == Poe2Live.EntityCategory.Transition)
            return InteractableKind.Transition;

        if (e.Category is Poe2Live.EntityCategory.Monster or Poe2Live.EntityCategory.Player or Poe2Live.EntityCategory.Loot)
        {
            isInteractableNow = false;
            return InteractableKind.None;
        }

        if (meta.Contains("Waypoint", StringComparison.OrdinalIgnoreCase))
            return InteractableKind.Waypoint;
        if (meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase))
            return InteractableKind.Checkpoint;
        if (meta.Contains("AreaTransition", StringComparison.OrdinalIgnoreCase))
            return InteractableKind.Transition;
        if (meta.Contains("Portal", StringComparison.OrdinalIgnoreCase))
            return InteractableKind.Portal;
        if (meta.EndsWith("/Stash", StringComparison.OrdinalIgnoreCase)
            || meta.EndsWith("/PlayerStash", StringComparison.OrdinalIgnoreCase)
            || string.Equals(meta, "Stash", StringComparison.OrdinalIgnoreCase))
            return InteractableKind.Stash;

        if (e.Category == Poe2Live.EntityCategory.Chest)
        {
            if (ContainsAny(meta, ChestPropClutterKeywords))
            {
                isInteractableNow = false;
                return InteractableKind.None;
            }
            var chestSubpath = StripChestsRootPrefix(meta);
            var isValuable = e.Poi || e.IsLarge
                || e.Rarity is Poe2Live.Rarity.Magic or Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique
                || ContainsAny(chestSubpath, ValuableChestKeywords)
                || ContainsAny(chestSubpath, QuestObjectKeywords);
            return isValuable ? InteractableKind.ValuableChest : InteractableKind.CommonChest;
        }

        if (ContainsAny(meta, NonInteractableDecorKeywords))
        {
            isInteractableNow = false;
            return InteractableKind.None;
        }

        if (e.Category == Poe2Live.EntityCategory.Npc)
        {
            var isFieldQuestNpc = e.HasQuestMarker || (e.Poi && !e.IconComplete) || !IsTownArea(areaCode);
            return isFieldQuestNpc ? InteractableKind.FieldQuestNpc : InteractableKind.TownNpc;
        }

        var isPoiObject = e.Category is Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other && e.Poi;
        var isNamedQuestObj = e.Category is Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other
            && ContainsAny(meta, QuestObjectKeywords);
        if (isPoiObject || isNamedQuestObj)
            return InteractableKind.QuestOrPoiObject;

        if (e.Category is Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other
            && !meta.Contains("/Chests", StringComparison.OrdinalIgnoreCase)
            && ContainsAny(meta, StandaloneContainerObjectKeywords))
            return InteractableKind.ValuableChest;

        isInteractableNow = false;
        return InteractableKind.None;
    }

    public static AgentFrame Project(
        long virtualMs,
        bool inGame,
        string? areaCode,
        uint areaHash,
        Vector2 playerGrid,
        Poe2Live.Vitals? vitals,
        IReadOnlyList<Poe2Live.EntityDot> entities,
        Poe2Live.TerrainData? terrain = null,
        TargetVelocityTracker? velocityTracker = null,
        float latencyMs = 120f,
        Poe2Live.InventoryUiInfo? inventoryUi = null,
        Poe2Live.NpcDialogInfo? npcDialog = null,
        Poe2Live.ProgressionUiInfo? progressionUi = null,
        Poe2Live.ModalOverlayInfo? modalOverlay = null,
        IReadOnlyList<Poe2Live.GroundLabelInfo>? groundLabels = null,
        int windowX = 0,
        int windowY = 0,
        int windowWidth = 1920,
        int windowHeight = 1080,
        IReadOnlyList<string>? preferredWeaponTypes = null,
        AgentLootFilter? lootFilter = null,
        PersistentInventorySnapshot? persistentInventory = null,
        CharacterMemorySnapshot? characterMemory = null)
    {
        var safeArea = areaCode ?? "";
        var ui = ProjectTownUi(safeArea, inventoryUi, npcDialog, progressionUi, modalOverlay);
        var activeLootFilter = lootFilter ?? AgentLootFilter.Default;

        var hostiles = new List<ProjectedActor>(16);
        var bosses = new List<ProjectedActor>(2);
        var deadBosses = new List<ProjectedActor>(2);
        var interactables = new List<ProjectedInteractable>(16);
        var completedInteractables = new List<string>(8);
        var lootItems = new List<ProjectedLoot>(16);
        var rawHazards = new List<GroundHazard>(16);
        var seenLootKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (activeLootFilter.Enabled && groundLabels is { Count: > 0 } && !ui.IsTownArea)
        {
            var winW = Math.Max(800, windowWidth);
            var winH = Math.Max(600, windowHeight);
            for (int i = 0; i < groundLabels.Count; i++)
            {
                var lb = groundLabels[i];
                if (!TryClassifyFilteredLoot(lb.Metadata, lb.Text, in activeLootFilter, preferredWeaponTypes, out var cls))
                    continue;

                var scale = winH / Math.Max(1.0, lb.CanvasHeight > 0f ? lb.CanvasHeight : 1600.0);
                var cx = (int)Math.Round((lb.X + lb.Width * 0.5) * scale);
                var cy = (int)Math.Round((lb.Y + lb.Height * 0.5) * scale);
                if (cx < winW * 0.04 || cx > winW * 0.96 || cy < winH * 0.05 || cy > winH * 0.84)
                    continue;

                var display = !string.IsNullOrWhiteSpace(lb.Text) ? lb.Text : ExtractShortName(lb.Metadata);
                var key = $"lblgrid:{display.Trim()}@{(int)MathF.Round(playerGrid.X / 24f)}:{(int)MathF.Round(playerGrid.Y / 24f)}";
                if (!seenLootKeys.Add(key))
                    continue;
                var screenDist = MathF.Sqrt((cx - winW * 0.5f) * (cx - winW * 0.5f) + (cy - winH * 0.45f) * (cy - winH * 0.45f)) / 40f;
                lootItems.Add(new ProjectedLoot(
                    Key: key,
                    EntityId: 0,
                    Grid: playerGrid,
                    Distance: screenDist,
                    Priority: cls.Priority,
                    Kind: cls.Kind,
                    Label: string.IsNullOrWhiteSpace(display) ? cls.CategoryZh : display,
                    Metadata: lb.Metadata ?? "",
                    HasScreenPoint: true,
                    ScreenX: windowX + cx,
                    ScreenY: windowY + cy));
            }
        }

        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            var dist = Vector2.Distance(e.Grid, playerGrid);

            if (e.Category == Poe2Live.EntityCategory.Monster && !e.IsFriendly)
            {
                var isBoss = e.IsBoss || e.Rarity == Poe2Live.Rarity.Unique;
                var actor = new ProjectedActor(
                    e.Id, e.Grid, dist, e.HpCur, e.HpMax, isBoss, e.IsTargetable,
                    ExtractShortName(e.Metadata), e.Metadata ?? "", e.Action,
                    IsFrozen: e.IsFrozen,
                    HasContagion: e.HasContagion,
                    HasEssenceDrain: e.HasEssenceDrain,
                    HasCurse: e.HasCurse,
                    Buffs: e.Buffs);
                if (!e.IsAlive)
                {
                    if (isBoss)
                        deadBosses.Add(actor);
                }
                else
                {
                    if (isBoss)
                        bosses.Add(actor);
                    if (e.IsTargetable && !WorldModel.IsBossHazardMonster(e, out _, out _))
                        hostiles.Add(actor);
                }
            }

            if (WorldModel.TryClassifyGroundHazard(e, out var radius, out var weight))
            {
                rawHazards.Add(new GroundHazard(
                    e.Id, e.Metadata ?? "", ExtractShortName(e.Metadata), e.Grid, radius, weight, dist));
            }

            var kind = ClassifyInteractable(e, safeArea, out var interactableNow);
            if (interactableNow && kind != InteractableKind.None)
            {
                var shortName = ExtractShortName(e.Metadata);
                var hasLbl = TryFindInteractableLabelPoint(
                    groundLabels, e.Metadata, shortName, windowX, windowY, windowWidth, windowHeight, out var lx, out var ly);
                interactables.Add(new ProjectedInteractable(
                    e.Id, e.Grid, dist, kind, shortName, e.Metadata ?? "", true, e, hasLbl, lx, ly));
            }
            else if (dist <= 42f
                && e.Category is Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Chest
                && (e.IconComplete || e.Opened || (!e.IsTargetable && e.HasTargetableComponent))
                && !string.IsNullOrWhiteSpace(e.Metadata))
            {
                completedInteractables.Add(e.Metadata);
            }

            if (activeLootFilter.Enabled
                && !ui.IsTownArea
                && dist <= 52f
                && (e.Category == Poe2Live.EntityCategory.Loot
                    || e.GroundItem is not null
                    || (e.Metadata ?? "").Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                    || (e.Metadata ?? "").Contains("/Items/", StringComparison.OrdinalIgnoreCase)))
            {
                var itemMeta = !string.IsNullOrWhiteSpace(e.GroundItem?.Metadata) ? e.GroundItem!.Metadata : (e.Metadata ?? "");
                var shortName = !string.IsNullOrWhiteSpace(e.GroundItem?.DisplayName)
                    ? e.GroundItem!.DisplayName
                    : ExtractShortName(itemMeta);
                var key = $"ent:{e.Id}";
                if (TryClassifyFilteredLoot(itemMeta, shortName, in activeLootFilter, preferredWeaponTypes, out var cls, e.GroundItem)
                    && seenLootKeys.Add(key))
                {
                    lootItems.Add(new ProjectedLoot(
                        Key: key,
                        EntityId: e.Id,
                        Grid: e.Grid,
                        Distance: dist,
                        Priority: cls.Priority,
                        Kind: cls.Kind,
                        Label: string.IsNullOrWhiteSpace(shortName) ? cls.CategoryZh : shortName,
                        Metadata: itemMeta,
                        HasScreenPoint: false,
                        ScreenX: 0,
                        ScreenY: 0));
                }
            }
        }

        lootItems.Sort(static (a, b) =>
        {
            var prio = b.Priority.CompareTo(a.Priority);
            if (prio != 0) return prio;
            if (a.HasScreenPoint != b.HasScreenPoint) return a.HasScreenPoint ? -1 : 1;
            return a.Distance.CompareTo(b.Distance);
        });

        var synthesized = WorldModel.SynthesizeActionAndVelocityHazards(
            rawHazards, entities, playerGrid, velocityTracker, latencyMs);
        var hazards = new List<ProjectedHazard>(synthesized.Count);
        for (int i = 0; i < synthesized.Count; i++)
        {
            var h = synthesized[i];
            hazards.Add(new ProjectedHazard(h.EntityId, ClassifyHazardKind(h), h));
        }

        var hasPersistentInv = persistentInventory is { HasData: true };
        var occupiedBagCells = hasPersistentInv
            ? persistentInventory!.OccupiedBagCells
            : (inventoryUi?.OccupiedCells ?? 0);
        var totalBagCells = hasPersistentInv
            ? persistentInventory!.TotalBagCells
            : (inventoryUi?.TotalCells ?? 60);
        var hasBagScan = hasPersistentInv || inventoryUi is { HasItemScan: true };
        var canFit2x2 = hasPersistentInv
            ? persistentInventory!.CanFitRect(2, 2)
            : (inventoryUi is not { HasItemScan: true } || inventoryUi.CanFitRect(2, 2));
        var hasConsumableReward = hasPersistentInv && persistentInventory!.GetConsumableQuestRewards().Count > 0;
        var hasCursorItem = (hasPersistentInv && persistentInventory!.HasCursorItem)
            || inventoryUi is { HasCursorItem: true };

        return new AgentFrame(
            VirtualMs: virtualMs,
            InGame: inGame,
            AreaCode: safeArea,
            AreaHash: areaHash,
            PlayerGrid: playerGrid,
            HpPct: vitals?.HpPct ?? 100f,
            ManaPct: vitals?.ManaPct ?? 100f,
            EsPct: vitals?.EsPct ?? 0f,
            IsDead: vitals?.IsDead ?? false,
            OccupiedBagCells: occupiedBagCells,
            TotalBagCells: totalBagCells,
            HasOpenInventoryScan: hasBagScan,
            CanFit2x2: canFit2x2,
            Ui: ui,
            Hostiles: hostiles,
            Bosses: bosses,
            DeadBosses: deadBosses,
            Hazards: hazards,
            Interactables: interactables,
            CompletedInteractableMetadatas: completedInteractables,
            LootItems: lootItems,
            Terrain: terrain,
            HasUnspentPassivePoints: progressionUi is { UnspentPassivePoints: > 0 } or { HasUnspentPassiveIndicator: true },
            HasPersistentInventory: hasPersistentInv,
            HasConsumableQuestReward: hasConsumableReward,
            HasCursorItem: hasCursorItem,
            IsLifeFlaskActive: characterMemory is { HasData: true, IsLifeFlaskActive: true },
            IsManaFlaskActive: characterMemory is { HasData: true, IsManaFlaskActive: true },
            HasDangerousAilment: characterMemory is { HasData: true, HasDangerousAilment: true },
            HasUsableLifeFlask: !hasPersistentInv || !persistentInventory!.FlaskItems.Any(f => f.IsLifeFlask) || persistentInventory.HasUsableLifeFlask,
            HasUsableManaFlask: !hasPersistentInv || !persistentInventory!.FlaskItems.Any(f => f.IsManaFlask) || persistentInventory.HasUsableManaFlask,
            LifeFlaskUsesRemaining: hasPersistentInv ? persistentInventory!.LifeFlaskUsesRemaining : 0,
            DeployedObjectCount: characterMemory is { HasData: true } ? characterMemory.DeployedObjectCount : 0);
    }

    private static bool TryFindInteractableLabelPoint(
        IReadOnlyList<Poe2Live.GroundLabelInfo>? groundLabels,
        string? entityMetadata,
        string shortName,
        int windowX,
        int windowY,
        int windowWidth,
        int windowHeight,
        out int screenX,
        out int screenY)
    {
        screenX = 0;
        screenY = 0;
        if (groundLabels is null || groundLabels.Count == 0)
            return false;

        var meta = entityMetadata ?? "";
        if (string.IsNullOrEmpty(meta) && string.IsNullOrEmpty(shortName))
            return false;

        var winW = Math.Max(800, windowWidth);
        var winH = Math.Max(600, windowHeight);
        for (int i = 0; i < groundLabels.Count; i++)
        {
            var lb = groundLabels[i];
            var metaMatch = !string.IsNullOrEmpty(lb.Metadata)
                && !string.IsNullOrEmpty(meta)
                && (string.Equals(lb.Metadata, meta, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(shortName) && lb.Metadata.Contains(shortName, StringComparison.OrdinalIgnoreCase)));
            var textMatch = !string.IsNullOrEmpty(shortName)
                && shortName.Length >= 4
                && !string.IsNullOrEmpty(lb.Text)
                && lb.Text.Contains(shortName, StringComparison.OrdinalIgnoreCase);
            if (!metaMatch && !textMatch)
                continue;

            var scale = winH / Math.Max(1.0, lb.CanvasHeight > 0f ? lb.CanvasHeight : 1600.0);
            var cx = (int)Math.Round((lb.X + lb.Width * 0.5) * scale);
            var cy = (int)Math.Round((lb.Y + lb.Height * 0.5) * scale);
            if (cx < 40 || cx > winW - 40 || cy < 40 || cy > winH - 120)
                continue;

            screenX = windowX + cx;
            screenY = windowY + cy;
            return true;
        }
        return false;
    }

    public static bool TryClassifyFilteredLoot(
        string? metadata,
        string? label,
        in AgentLootFilter filter,
        IReadOnlyList<string>? preferredWeaponTypes,
        out ClassifiedLoot classified,
        MemoryItemSnapshot? groundItem = null,
        IReadOnlySet<string>? emptyEquipSlots = null)
    {
        var meta = metadata ?? "";
        var text = label ?? "";
        var baseId = groundItem?.BaseId ?? "";
        if (!filter.Enabled)
        {
            classified = new ClassifiedLoot(LootKind.Other, 0, false, "", text, meta);
            return false;
        }

        if (MatchesCustomList(meta, text, baseId, filter.Blacklist))
        {
            classified = new ClassifiedLoot(LootKind.Other, 0, false, "", text, meta);
            return false;
        }

        var raw = LootClassifier.Classify(
            meta,
            text,
            pickupGold: filter.Gold,
            pickupCurrency: filter.Currency,
            pickupGems: filter.Gems,
            pickupEquipment: filter.Equipment,
            pickupFlasks: filter.Flasks,
            preferredWeaponTypes: preferredWeaponTypes,
            emptyEquipmentSlots: emptyEquipSlots);

        if (groundItem is { IsQuestItem: true })
            raw = raw with { Kind = LootKind.QuestItem, Priority = Math.Max(raw.Priority, 100), ShouldPickup = filter.QuestItems };
        else if (groundItem is { Rarity: MemoryItemRarity.Unique } && raw.Kind == LootKind.Equipment && filter.Equipment)
            raw = raw with { Priority = Math.Max(raw.Priority, 92), ShouldPickup = true };

        if (MatchesCustomList(meta, text, baseId, filter.Whitelist))
        {
            classified = raw with { Priority = 99, ShouldPickup = true };
            return true;
        }

        if (raw.Kind == LootKind.QuestItem && !filter.QuestItems)
        {
            classified = raw with { ShouldPickup = false };
            return false;
        }

        classified = raw;
        return raw.ShouldPickup;
    }

    private static bool MatchesCustomList(string metadata, string label, string baseId, IReadOnlyList<string>? patterns)
    {
        if (patterns is null || patterns.Count == 0)
            return false;
        for (int i = 0; i < patterns.Count; i++)
        {
            var token = patterns[i];
            if (string.IsNullOrWhiteSpace(token))
                continue;
            var trimmed = token.Trim();
            if (metadata.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || label.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(baseId) && baseId.Contains(trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    private static ProjectedHazardKind ClassifyHazardKind(GroundHazard h)
    {
        if (h.IsFromActorAction)
            return ProjectedHazardKind.BossAction;
        if (WorldModel.IsChasingHazardMetadata(h.Metadata))
            return ProjectedHazardKind.ChasingActor;
        if (h.Shape == HazardShapeKind.Line || h.Velocity.LengthSquared() >= 36f
            || h.Metadata.Contains("Projectile", StringComparison.OrdinalIgnoreCase)
            || h.Metadata.Contains("Proj", StringComparison.OrdinalIgnoreCase))
            return ProjectedHazardKind.Projectile;
        if (h.ThreatWeight >= 3.0f || (h.TimeToImpactMs > 0f && h.TimeToImpactMs <= 300f))
            return ProjectedHazardKind.BurstTelegraph;
        return ProjectedHazardKind.GroundDegen;
    }

    private static bool ContainsAny(string text, string[] keywords)
    {
        for (int i = 0; i < keywords.Length; i++)
        {
            if (text.Contains(keywords[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static string StripChestsRootPrefix(string meta)
    {
        const string prefix = "/Chests/";
        var idx = meta.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
        return idx >= 0 ? meta[(idx + prefix.Length)..] : meta;
    }

    private static string ExtractShortName(string? meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
