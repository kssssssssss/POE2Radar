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
    Poe2Live.EntityDot Raw);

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
    Poe2Live.EntityActionState? Action);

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
    bool HasBlockingModal)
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
    bool HasUnspentPassivePoints = false)
{
    public bool HasActiveBoss => Bosses.Count > 0;
    public float BagFillRatio => TotalBagCells > 0 ? Math.Clamp((float)OccupiedBagCells / TotalBagCells, 0f, 1f) : 0f;
}

public static class PerceptionProjection
{
    private static readonly string[] NonInteractableDecorKeywords =
    [
        "Checkpoint", "Waypoint", "HealingWell",
        "Blocker", "Bench", "ZombieCorpse", "Decoration",
        "Posting", "Noticeboard", "Lore", "OldForestGlyph",
        "TreeOfSoulsRoots", "TreeOfSoulsBodies", "GrimTangleRoots",
        "BossMedallion", "NormalMedallion", "HusbandEntranceGlyph", "WifeEntranceGlyph",
        "SummonAllyVarek", "VarekCrafting",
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
        "Supply", "Supplies", "Cache", "Strongbox", "Chest", "Crate", "Stash",
        "Casket", "Coffer", "Armour", "Weapon", "Basket", "Urn", "Barrel",
        "Corpse", "Stump", "Sarcophagus"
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
        var stashOrReward = modalOverlay is { IsOpen: true, Kind: "Stash" or "QuestReward" };
        var blockingModal = modalOverlay is { IsOpen: true } && !stashOrReward;
        return new TownUiState(inTown, vendorOpen, invOpen, dialogOpen, progOpen, stashOrReward, blockingModal);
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
            return InteractableKind.None;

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

        if (e.Category == Poe2Live.EntityCategory.Chest)
        {
            var isValuable = e.Poi || e.IsLarge
                || e.Rarity is Poe2Live.Rarity.Magic or Poe2Live.Rarity.Rare or Poe2Live.Rarity.Unique
                || ContainsAny(meta, ValuableChestKeywords)
                || ContainsAny(meta, QuestObjectKeywords);
            return isValuable ? InteractableKind.ValuableChest : InteractableKind.CommonChest;
        }

        var isPoiObject = e.Category is Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other && e.Poi;
        var isNamedQuestObj = e.Category is Poe2Live.EntityCategory.Object or Poe2Live.EntityCategory.Other
            && ContainsAny(meta, QuestObjectKeywords);
        if (isPoiObject || isNamedQuestObj)
            return InteractableKind.QuestOrPoiObject;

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
        AgentLootFilter? lootFilter = null)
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
                    ExtractShortName(e.Metadata), e.Metadata ?? "", e.Action);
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
                interactables.Add(new ProjectedInteractable(
                    e.Id, e.Grid, dist, kind, ExtractShortName(e.Metadata), e.Metadata ?? "", true, e));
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
                    || (e.Metadata ?? "").Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                    || (e.Metadata ?? "").Contains("/Items/", StringComparison.OrdinalIgnoreCase)))
            {
                var shortName = ExtractShortName(e.Metadata);
                var key = $"ent:{e.Id}";
                if (TryClassifyFilteredLoot(e.Metadata ?? "", shortName, in activeLootFilter, preferredWeaponTypes, out var cls)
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
                        Metadata: e.Metadata ?? "",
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
            OccupiedBagCells: inventoryUi?.OccupiedCells ?? 0,
            TotalBagCells: inventoryUi?.TotalCells ?? 60,
            HasOpenInventoryScan: inventoryUi is { HasItemScan: true },
            CanFit2x2: inventoryUi is not { HasItemScan: true } || inventoryUi.CanFitRect(2, 2),
            Ui: ui,
            Hostiles: hostiles,
            Bosses: bosses,
            DeadBosses: deadBosses,
            Hazards: hazards,
            Interactables: interactables,
            CompletedInteractableMetadatas: completedInteractables,
            LootItems: lootItems,
            Terrain: terrain,
            HasUnspentPassivePoints: progressionUi is { UnspentPassivePoints: > 0 } or { HasUnspentPassiveIndicator: true });
    }

    private static bool TryClassifyFilteredLoot(
        string? metadata,
        string? label,
        in AgentLootFilter filter,
        IReadOnlyList<string>? preferredWeaponTypes,
        out ClassifiedLoot classified)
    {
        var meta = metadata ?? "";
        var text = label ?? "";
        if (!filter.Enabled)
        {
            classified = new ClassifiedLoot(LootKind.Other, 0, false, "", text, meta);
            return false;
        }

        if (MatchesCustomList(meta, text, filter.Blacklist))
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
            preferredWeaponTypes: preferredWeaponTypes);

        if (MatchesCustomList(meta, text, filter.Whitelist))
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

    private static bool MatchesCustomList(string metadata, string label, IReadOnlyList<string>? patterns)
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
                || label.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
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

    private static string ExtractShortName(string? meta)
    {
        if (string.IsNullOrEmpty(meta)) return "";
        var slash = meta.LastIndexOf('/');
        var name = slash >= 0 ? meta[(slash + 1)..] : meta;
        var at = name.IndexOf('@');
        return at >= 0 ? name[..at] : name;
    }
}
