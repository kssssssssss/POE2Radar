namespace POE2Radar.Core.Game;

/// <summary>
/// Live PoE2 game-state reader for the radar overlay. Resolves the top-level chain each tick
/// (GameState → InGameState → AreaInstance) and exposes the player position, the entity list,
/// the walkable terrain grid, and the large-map UI state — all via offsets validated live and
/// recorded in <see cref="Poe2"/> / resources/community-offsets.md.
///
/// <para>Construct once with the AOB-resolved GameState pointer slot (see Bootstrap). Call
/// <see cref="TryResolve"/> at the start of each tick; everything else takes the resolved
/// AreaInstance / InGameState.</para>
/// </summary>
public sealed partial class Poe2Live
{
    private readonly MemoryReader _reader;
    private readonly nint _gameStateSlot;

    // Per-entity frozen data, keyed by entity object address (stable within an area).
    private readonly Dictionary<nint, nint> _renderAddr = new();   // entity → Render component
    private readonly Dictionary<nint, nint> _lifeAddr = new();     // entity → Life component (0 = none)
    private readonly Dictionary<nint, nint> _posAddr = new();      // entity → Positioned component (0 = none)
    private readonly Dictionary<nint, nint> _ompAddr = new();      // entity → ObjectMagicProperties (0 = none)
    private readonly Dictionary<nint, nint> _chestAddr = new();    // entity → Chest component (0 = none)
    private readonly Dictionary<nint, nint> _monsterAddr = new();  // entity → Monster component (0 = none)
    private readonly Dictionary<nint, nint> _targetableAddr = new(); // entity → Targetable component (0 = none)
    private readonly Dictionary<nint, nint> _pathfindingAddr = new(); // entity → Pathfinding component (0 = none)
    private readonly Dictionary<nint, nint> _npcAddr = new();         // entity → NPC component (0 = none)
    private readonly Dictionary<nint, nint> _actorAddr = new();       // entity → Actor component (0 = none)
    private readonly Dictionary<nint, nint> _buffsAddr = new();
    private readonly Dictionary<nint, ActorActionTrack> _actorActionTrack = new(); // actor addr → live state machine tracker
    private readonly Dictionary<int, float> _learnedSkillDurationMs = new();       // skillId → online EMA observed total cast duration
    private readonly Dictionary<nint, EntityCategory> _category = new();
    private readonly Dictionary<nint, string> _meta = new();
    private readonly Dictionary<nint, nint> _iconAddr = new();     // entity → MinimapIcon component (0 = none); game POI
    private readonly Dictionary<nint, string> _transitionDest = new(); // transition entity → "Code|LocalizedName"
    private readonly record struct EntityStaticProps(
        Rarity Rarity,
        bool IsBoss,
        bool IsLarge,
        float Scale,
        int BaseSpeed,
        float ModelHeightWorld,
        byte StaticReaction);

    private readonly Dictionary<nint, EntityStaticProps> _entityStatic = new();
    private readonly Dictionary<nint, MemoryItemSnapshot?> _groundItem = new();
    private readonly Dictionary<nint, uint> _idAt = new();         // entity address → last-seen std::map key id (recycle guard)
    private nint _entCacheKey;   // AreaInstance address the entity caches were built for

    // Reused across Entities() calls to avoid per-tick allocations. The std::map walk reads each
    // 48-byte node in ONE ReadProcessMemory (fields are contiguous), not 5 separate syscalls.
    private readonly Queue<nint> _entQueue = new();
    private readonly HashSet<nint> _entVisited = new();
    private readonly byte[] _nodeBuf = new byte[0x30];
    // Reused camera-matrix buffers (read every render frame).
    private readonly byte[] _camBytes = new byte[64];
    private readonly float[] _camMatrix = new float[16];

    // Persistent entity cache: remembers positions of important entities (transitions, NPCs, etc.)
    // so they stay visible on the radar after leaving the network bubble. Keyed by entity ID.
    private readonly Dictionary<uint, EntityDot> _persistentCache = new();
    private nint _persistentCacheKey;  // AreaInstance the cache was built for
    public bool PersistEntities { get; set; } = true;

    // Unknown visual entity telemetry ring buffer (unclassified visuals / effects for Boss-hit diagnostics).
    private const int MaxUnknownVisualSamples = 128;
    private const double UnknownVisualDedupMs = 1500.0;
    private readonly object _unknownVisualLock = new();
    private readonly Queue<UnknownVisualSample> _unknownVisuals = new(MaxUnknownVisualSamples);
    private readonly Dictionary<uint, DateTime> _unknownVisualSeenAt = new();
    private DateTime _unknownVisualLastPruneUtc = DateTime.MinValue;

    private readonly Dictionary<nint, string> _uiElementNameCache = new();
    private readonly HashSet<nint> _uiModalSkipElements = new();
    private nint _cachedHudRoot;
    private nint _cachedHudAvailPtsBtn;
    private UiNode _cachedHudAvailPtsNode;
    private nint _cachedHudPassiveBtn;
    private UiNode _cachedHudPassiveNode;
    private nint _cachedHudPortalBtn;
    private UiNode _cachedHudPortalNode;
    private nint _cachedHudSpiritTextEl;
    private DateTime _cachedHudBtnScanAt = DateTime.MinValue;
    private DateTime _cachedHudPortalScanAt = DateTime.MinValue;
    private DateTime _cachedSkillBarAt = DateTime.MinValue;
    private SkillBarUiInfo _cachedSkillBar = SkillBarUiInfo.Empty;
    private nint _cachedSkillsListEl;
    private nint _cachedClosedTreeEl;
    private int _cachedClosedTreePoints;
    private DateTime _cachedClosedTreeAt = DateTime.MinValue;
    private nint _cachedInvEl;
    private nint _cachedGoldTextEl;
    private nint _cachedInvGeoEl;
    private float _cachedInvGeoX;
    private float _cachedInvGeoY;
    private nint _cachedBagGridEl;
    private float _cachedGridAbsX;
    private float _cachedGridAbsY;
    private float _cachedGridW;
    private float _cachedGridH;
    private Dictionary<string, EquipmentSlotRect> _cachedEquipSlots = new(StringComparer.OrdinalIgnoreCase);
    private nint _cachedModalUiRoot;
    private ulong _cachedModalVisSig;
    private DateTime _cachedModalFullAt = DateTime.MinValue;
    private nint _cachedHudPauseRoot;
    private ulong _cachedHudPauseVisSig;
    private DateTime _cachedHudPauseAt = DateTime.MinValue;
    private ModalOverlayInfo _cachedHudPauseResult = ModalOverlayInfo.Closed;
    private nint _cachedQuestArea;
    private nint _cachedQuestPanel;
    private ulong _cachedQuestFlagHash;
    private DateTime _cachedQuestAt = DateTime.MinValue;
    private IReadOnlyList<QuestEntry> _cachedQuests = Array.Empty<QuestEntry>();

    public Poe2Live(MemoryReader reader, nint gameStateSlot)
    {
        _reader = reader;
        _gameStateSlot = gameStateSlot;
    }

    public enum EntityCategory { Player, Monster, Npc, Chest, Transition, Object, Loot, Other }

    /// <summary>Monster rarity from ObjectMagicProperties.Rarity. NonMonster = not applicable.</summary>
    public enum Rarity { Normal = 0, Magic = 1, Rare = 2, Unique = 3, NonMonster = -1 }

    public enum LeagueMechanic { None, Expedition, Breach, Ritual, Delirium, Abyss, Incursion, Legion, Betrayal, Ultimatum, Sanctum, Delve, Heist, Blight, Hellscape }

    public enum ActorActionPhase { Idle = 0, Startup = 1, Active = 2, Recovery = 3 }

    /// <summary>
    /// Per-actor live state-machine tracker for real-device ActorComponent (+0x2B0..+0x2D4) decoding.
    /// Tracks cast edges, ActionSeq resets, 30Hz stopwatch baselines, and post-cast Recovery grace windows.
    /// </summary>
    /// <summary>
    /// Calibrated frame-data timing splits (Startup windup, Active hitbox, Recovery window) for a skill id.
    /// </summary>
    public readonly record struct SkillFrameProfile(
        float StartupMs,
        float ActiveMs,
        float RecoveryMs,
        string ShapeHint = "Cone",
        float Range = 34f,
        float WidthOrRadius = 15f,
        float HalfAngleDeg = 46f);

    public struct ActorActionTrack
    {
        public bool WasCasting;
        public uint LastActionSeq;
        public int LastSkillId;
        public float BaseElapsedSec;
        public float LastElapsedSec;
        public float PeakElapsedMs;
        public DateTime CastEndedUtc;
        public float RecoveryWindowMs;
        public bool WasPosWindup;
        public float LastPosDurationSec;
        public float LastPosElapsedSec;
        public float LastPosGridX;
        public float LastPosGridY;
        public DateTime LastPosSampleUtc;
        public DateTime PosWindupStartUtc;
        public float PosWindupStartElSec;
        public float LastConsumedWindupDurSec;
        public float LastConsumedWindupElSec;
    }

    /// <summary>
    /// Structured snapshot of an entity's active skill cast or combat animation
    /// (Startup windup -> Active hitbox -> Recovery punish window).
    /// </summary>
    public sealed record EntityActionState(
        string SkillName,
        int SkillId,
        ActorActionPhase Phase,
        float ElapsedMs,
        float StartupMs,
        float ActiveMs,
        float RecoveryMs,
        System.Numerics.Vector2? DestinationGrid = null,
        string ShapeHint = "", // Circle | Cone | Line | ""
        float Range = 0f,
        float WidthOrRadius = 0f,
        float HalfAngleDeg = 0f)
    {
        public float TotalDurationMs => MathF.Max(1f, StartupMs + ActiveMs + RecoveryMs);
        public float RemainingStartupMs => Phase == ActorActionPhase.Startup ? MathF.Max(0f, StartupMs - ElapsedMs) : 0f;
        public float RemainingRecoveryMs => Phase == ActorActionPhase.Recovery ? MathF.Max(0f, TotalDurationMs - ElapsedMs) : 0f;
        public float Progress01 => Math.Clamp(ElapsedMs / TotalDurationMs, 0f, 1f);
    }

    /// <summary>
    /// Recent unclassified visual entity captured for Boss-hit telemetry (diagnosing missing hazard keywords).
    /// </summary>
    public readonly record struct UnknownVisualSample(
        uint EntityId,
        string Metadata,
        System.Numerics.Vector2 Grid,
        float Scale,
        DateTime ObservedAtUtc);

    public readonly record struct EntityDot(
        uint Id, nint Address, System.Numerics.Vector2 Grid, Vector3 World, EntityCategory Category, string Metadata,
        int HpCur, int HpMax, bool Poi, byte Reaction, Rarity Rarity, bool Opened,
        bool IsBoss = false, bool IsTargetable = true, bool IsLocked = false, bool IsLarge = false,
        float Scale = 1f, int BaseSpeed = -1, LeagueMechanic League = LeagueMechanic.None,
        bool IconComplete = false, bool HasQuestMarker = false,
        float Rotation = float.NaN, EntityActionState? Action = null,
        float ModelHeightWorld = 0f, bool HasTargetableComponent = true,
        MemoryItemSnapshot? GroundItem = null,
        IReadOnlyList<MemoryBuffSnapshot>? Buffs = null)
    {
        public bool IsAlive => HpMax <= 0 || HpCur > 0;
        public bool HasLife => HpMax > 0;
        public bool IsFriendly => (Reaction & 0x7F) == 1;
        public float HpFraction => HpMax > 0 ? Math.Clamp((float)HpCur / HpMax, 0f, 1f) : 1f;
        public bool IsImmobile => BaseSpeed == 0;
        public bool IsLeagueMechanic => League != LeagueMechanic.None;
        public bool HasRotation => float.IsFinite(Rotation);
        public bool IsFrozen => HasBuff("frozen");
        public bool IsShocked => HasBuff("shocked");
        public bool IsIgnited => HasBuff("ignited");
        public bool HasContagion => HasBuff("contagion");
        public bool HasEssenceDrain => HasBuff("essence_drain");
        public bool HasCurse => HasBuff("curse");

        public bool HasBuff(string nameFragment)
        {
            if (Buffs is not { Count: > 0 } || string.IsNullOrEmpty(nameFragment))
                return false;
            for (int i = 0; i < Buffs.Count; i++)
            {
                if (Buffs[i].Name.Contains(nameFragment, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public bool HasActiveBuffWithMinRemaining(string nameFragment, float minRemainingSec)
        {
            if (Buffs is not { Count: > 0 } || string.IsNullOrEmpty(nameFragment))
                return false;
            for (int i = 0; i < Buffs.Count; i++)
            {
                var b = Buffs[i];
                if (b.Name.Contains(nameFragment, StringComparison.OrdinalIgnoreCase)
                    && (b.IsPermanent || b.TimeLeft >= minRemainingSec))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 3D torso centroid Z-offset in world units above ground plane (Render.ModelBounds.Z * 0.52 when valid,
        /// otherwise scale-calibrated humanoid/Boss torso height so oblique W2S hits PoE2's 3D picking box).
        /// </summary>
        public float TorsoZOffsetWorld
        {
            get
            {
                if (float.IsFinite(ModelHeightWorld) && ModelHeightWorld is >= 14f and <= 340f)
                    return Math.Clamp(ModelHeightWorld * 0.52f, 16f, 130f);
                var effScale = Math.Clamp(Scale > 0.01f ? Scale : 1f, 0.7f, 2.5f);
                var baseTorso = (IsBoss || Rarity == Rarity.Unique) ? 62f : 44f;
                return Math.Clamp(baseTorso * effScale, 28f, 125f);
            }
        }
    }

    public readonly record struct MapUi(bool IsVisible, float ShiftX, float ShiftY, float Zoom);
    public readonly record struct MinimapUi(bool Available, float ShiftX, float ShiftY, float Zoom);

    public readonly record struct UiNode(nint Address, string Text, float X, float Y, float Width, float Height, bool Visible, int Depth);

    public sealed record NpcDialogInfo(
        bool IsOpen,
        string Title,
        IReadOnlyList<UiNode> Options,
        float CanvasWidth = 0f,
        float CanvasHeight = 0f)
    {
        public static readonly NpcDialogInfo Closed = new(false, "", Array.Empty<UiNode>());
    }

    public sealed record ResurrectDialogInfo(
        bool IsOpen,
        IReadOnlyList<UiNode> Buttons,
        float CanvasWidth = 2560f,
        float CanvasHeight = 1600f)
    {
        public static readonly ResurrectDialogInfo Closed = new(false, Array.Empty<UiNode>());
    }

    /// <summary>
    /// Snapshot of a blocking non-combat modal UI panel (Checkpoint travel, Waypoint, World Map, Pause menu)
    /// that captures LMB/Space inputs and must be dismissed via Esc before combat resumes.
    /// </summary>
    public sealed record ModalOverlayInfo(
        bool IsOpen,
        string PanelName,
        string Kind,
        int RootChildIndex = -1,
        UiRect? RespawnCheckpointButton = null,
        float CanvasHeight = 1600f,
        UiRect? ConfirmButton = null,
        string SignatureKey = "",
        UiOverlayActionKind LearnedAction = UiOverlayActionKind.Unknown,
        IReadOnlyList<UiDetectedButton>? DetectedButtons = null,
        UiRect? ActionButton = null,
        string ActionButtonText = "")
    {
        public static readonly ModalOverlayInfo Closed = new(false, "", "");
    }

    public sealed record GroundLabelInfo(
        nint Address,
        string Metadata,
        string Text,
        float X,
        float Y,
        float Width,
        float Height,
        float CanvasHeight = 1600f);

    /// <summary>
    /// Live 2D camera viewport state of the PoE2 Passive Skill Tree canvas (<c>UiRoot[25].2</c>),
    /// validated live (<1px accuracy): <c>PosX/PosY (+0x100/+0x104)</c> tracks pan in unscaled tree units,
    /// <c>PivotX/PivotY (+0x108/+0x10C)</c> holds the canvas world-(0,0) anchor (<c>Width/2, Height/2</c>),
    /// <c>CanvasScale (+0x118)</c> tracks zoom, and <c>EffectiveScale (+0x0F8)</c> is <c>uiToClient * zoom</c>.
    /// </summary>
    public readonly record struct PassiveTreeViewportInfo(
        bool Available,
        float CanvasPosX,
        float CanvasPosY,
        float CanvasScale,
        float CanvasWidth,
        float CanvasHeight,
        string HoveredTooltipTitle = "",
        float PivotX = 0f,
        float PivotY = 0f,
        float EffectiveScale = 0f)
    {
        public static readonly PassiveTreeViewportInfo Empty = new(false, 0f, 0f, 0f, 0f, 0f, "", 0f, 0f, 0f);
    }

    public readonly record struct UiRect(float AbsX, float AbsY, float Width, float Height)
    {
        public bool IsValid => Width > 1f && Height > 1f;
        public float CenterX => AbsX + Width * 0.5f;
        public float CenterY => AbsY + Height * 0.5f;
    }

    public sealed record SupportSocketUiInfo(
        int SocketIndex,
        UiRect Rect,
        bool IsOccupied);

    public sealed record SkillPanelRowInfo(
        int RowIndex,
        string Title,
        int GemLevel,
        string CommandSubSkillTitle,
        bool IsItemGranted,
        bool IsMinionRow,
        int MinionCount,
        UiRect? PlusButtonRect,
        UiRect? MinusButtonRect,
        UiRect MainGemSocketRect,
        IReadOnlyList<SupportSocketUiInfo> SupportSockets,
        UiRect? HeaderIconRect = null);

    public sealed record SkillsPanelUiInfo(
        bool IsOpen,
        int SpiritAvailable,
        int SpiritMax,
        int SupportCapStrUsed,
        int SupportCapStrMax,
        int SupportCapDexUsed,
        int SupportCapDexMax,
        int SupportCapIntUsed,
        int SupportCapIntMax,
        IReadOnlyList<SkillPanelRowInfo> Rows,
        IReadOnlyList<UiRect> EmptySkillGemSlots,
        float CanvasHeight = 1600f,
        UiRect? ScrollbarTrackRect = null,
        UiRect? ScrollbarThumbRect = null)
    {
        public static readonly SkillsPanelUiInfo Empty = new(
            false, 0, 0, 0, 0, 0, 0, 0, 0,
            Array.Empty<SkillPanelRowInfo>(), Array.Empty<UiRect>(), 1600f);
    }

    public sealed record SkillBarSlotInfo(
        int SlotIndex,
        string KeyName,
        UiRect Rect,
        string IconPath,
        bool IsBound);

    public sealed record SkillPickerTileInfo(
        string SectionName,
        UiRect Rect,
        string IconPath,
        bool IsAlreadyBound);

    public sealed record SkillBarUiInfo(
        IReadOnlyList<SkillBarSlotInfo> Slots,
        bool IsPickerOpen,
        IReadOnlyList<SkillPickerTileInfo> PickerTiles,
        float CanvasHeight = 1600f)
    {
        public static readonly SkillBarUiInfo Empty = new(
            Array.Empty<SkillBarSlotInfo>(), false, Array.Empty<SkillPickerTileInfo>(), 1600f);
    }

    public sealed record GemCutCardInfo(
        int Tier,
        string Name,
        UiRect Rect,
        bool IsSelected,
        bool IsUpgrade);

    public sealed record GemCuttingUiInfo(
        bool IsOpen,
        int PanelIndex,
        string PanelKind,
        UiRect? SearchBoxRect,
        UiRect? AllGemsTabRect,
        UiRect? AllValidTabRect,
        UiRect? EngraveButtonRect,
        IReadOnlyList<GemCutCardInfo> Cards,
        float CanvasHeight = 1600f)
    {
        public static readonly GemCuttingUiInfo Empty = new(
            false, -1, "", null, null, null, null, Array.Empty<GemCutCardInfo>(), 1600f);
    }

    public sealed record ProgressionUiInfo(
        bool HasUnspentPassiveIndicator,
        bool IsPassiveTreeOpen,
        int UnspentPassivePoints,
        int UnconfirmedPassiveChanges,
        bool IsSkillsPanelOpen,
        bool IsGemCutPanelOpen,
        UiNode? PassiveApplyButton = null,
        UiNode? PassiveHudButton = null,
        float CanvasHeight = 1600f,
        PassiveTreeViewportInfo? PassiveViewport = null,
        SkillsPanelUiInfo? SkillsPanel = null,
        SkillBarUiInfo? SkillBar = null,
        GemCuttingUiInfo? GemCutting = null)
    {
        public static readonly ProgressionUiInfo Empty = new(false, false, 0, 0, false, false);
    }

    public readonly record struct InventorySlotItem(
        nint Address,
        int Col,
        int Row,
        int CellsW,
        int CellsH,
        float AbsX,
        float AbsY,
        float Width,
        float Height,
        string Text = "",
        MemoryItemSnapshot? MemoryItem = null)
    {
        public int CellArea => Math.Max(1, CellsW) * Math.Max(1, CellsH);
    }

    public readonly record struct EquipmentSlotRect(
        string SlotName,
        float AbsX,
        float AbsY,
        float Width,
        float Height,
        bool IsOccupied = false);

    public sealed record InventoryUiInfo(
        bool IsInventoryOpen,
        bool IsVendorWindowOpen,
        int Gold,
        float GridAbsX,
        float GridAbsY,
        float GridWidth,
        float GridHeight,
        IReadOnlyList<InventorySlotItem> Items,
        int OccupiedCells,
        int TotalCells = 60,
        float CanvasHeight = 1600f,
        UiNode? PortalHudButton = null,
        IReadOnlyDictionary<string, EquipmentSlotRect>? EquipmentSlots = null,
        IReadOnlyList<InventorySlotItem>? VendorShopItems = null,
        bool HasCursorItem = false,
        int CursorItemCellsW = 0,
        int CursorItemCellsH = 0,
        IReadOnlyList<UiNode>? VendorShopTabs = null)
    {
        public static readonly InventoryUiInfo Empty = new(
            false, false, 0, 0f, 0f, 0f, 0f, Array.Empty<InventorySlotItem>(), 0, 60, 1600f, null, null, null, false, 0, 0, null);

        public bool HasItemScan => IsInventoryOpen && Items.Count > 0;
        public int FreeCells => Math.Max(0, TotalCells - OccupiedCells);

        /// <summary>
        /// Checks whether at least one contiguous <paramref name="rectW"/>x<paramref name="rectH"/> rectangle
        /// is currently free on the 12x5 backpack grid (detects fragmented 40/60 bags that cannot fit 2x2/2x3 loot).
        /// </summary>
        public bool CanFitRect(int rectW, int rectH)
        {
            if (rectW <= 0 || rectH <= 0 || rectW > 12 || rectH > 5) return false;
            if (!HasItemScan) return FreeCells >= rectW * rectH;
            return TryFindEmptySlotCenter(rectW, rectH).HasValue;
        }

        public bool IsCellOccupied(int col, int row)
        {
            if (col < 0 || col >= 12 || row < 0 || row >= 5) return false;
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                if (col >= it.Col && col < it.Col + Math.Max(1, it.CellsW)
                    && row >= it.Row && row < it.Row + Math.Max(1, it.CellsH))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Finds the first contiguous empty <paramref name="rectW"/>x<paramref name="rectH"/> slot on the 12x5 backpack
        /// grid and returns its top-left (Col, Row) plus exact canvas center pixel for safe cursor-item parking.
        /// </summary>
        public (int Col, int Row, float CenterAbsX, float CenterAbsY)? TryFindEmptySlotCenter(int rectW, int rectH)
        {
            if (rectW <= 0 || rectH <= 0 || rectW > 12 || rectH > 5) return null;
            if (!IsInventoryOpen || GridWidth < 24f || GridHeight < 10f) return null;

            var grid = new bool[60];
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                for (int r = it.Row; r < Math.Min(5, it.Row + Math.Max(1, it.CellsH)); r++)
                {
                    for (int c = it.Col; c < Math.Min(12, it.Col + Math.Max(1, it.CellsW)); c++)
                    {
                        if (r >= 0 && c >= 0) grid[r * 12 + c] = true;
                    }
                }
            }

            var cellW = GridWidth / 12f;
            var cellH = GridHeight / 5f;
            for (int r = 0; r <= 5 - rectH; r++)
            {
                for (int c = 0; c <= 12 - rectW; c++)
                {
                    var fits = true;
                    for (int dr = 0; dr < rectH && fits; dr++)
                    {
                        for (int dc = 0; dc < rectW; dc++)
                        {
                            if (grid[(r + dr) * 12 + (c + dc)]) { fits = false; break; }
                        }
                    }
                    if (fits)
                    {
                        // Bias even-width placements slightly inward (-0.08 cell) so clicks never sit on the
                        // exact inter-column seam and spill a 2-wide item 1 column right onto an occupied neighbor.
                        var xBias = (rectW % 2 == 0) ? -0.08f : 0f;
                        var cx = GridAbsX + (c + rectW * 0.5f + xBias) * cellW;
                        var cy = GridAbsY + (r + rectH * 0.5f) * cellH;
                        return (c, r, cx, cy);
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Finds a <paramref name="rectW"/>x<paramref name="rectH"/> window on the 12x5 backpack grid that overlaps
        /// EXACTLY ONE smaller existing item (area &lt; rectW*rectH), enabling a 2-step swap-park when a fragmented bag
        /// has enough total free cells for a big stuck cursor item but no contiguous free rectangle.
        /// </summary>
        public (int Col, int Row, float CenterAbsX, float CenterAbsY, InventorySlotItem Victim)? TryFindSingleOverlapSwapWindow(int rectW, int rectH)
        {
            if (rectW <= 0 || rectH <= 0 || rectW > 12 || rectH > 5) return null;
            if (!IsInventoryOpen || GridWidth < 24f || GridHeight < 10f || Items.Count == 0) return null;

            var grid = new int[60];
            Array.Fill(grid, -1);
            for (int i = 0; i < Items.Count; i++)
            {
                var it = Items[i];
                for (int r = it.Row; r < Math.Min(5, it.Row + Math.Max(1, it.CellsH)); r++)
                {
                    for (int c = it.Col; c < Math.Min(12, it.Col + Math.Max(1, it.CellsW)); c++)
                    {
                        if (r >= 0 && c >= 0) grid[r * 12 + c] = i;
                    }
                }
            }

            var targetArea = rectW * rectH;
            var cellW = GridWidth / 12f;
            var cellH = GridHeight / 5f;
            (int Col, int Row, float CenterAbsX, float CenterAbsY, InventorySlotItem Victim, int VictimArea)? best = null;

            for (int r = 0; r <= 5 - rectH; r++)
            {
                for (int c = 0; c <= 12 - rectW; c++)
                {
                    int overlapIdx = -1;
                    var valid = true;
                    for (int dr = 0; dr < rectH && valid; dr++)
                    {
                        for (int dc = 0; dc < rectW; dc++)
                        {
                            var idx = grid[(r + dr) * 12 + (c + dc)];
                            if (idx < 0) continue;
                            if (overlapIdx < 0) overlapIdx = idx;
                            else if (overlapIdx != idx) { valid = false; break; }
                        }
                    }
                    if (!valid || overlapIdx < 0) continue;

                    var victim = Items[overlapIdx];
                    var vArea = victim.CellArea;
                    if (vArea >= targetArea) continue;
                    if (best is null || vArea < best.Value.VictimArea)
                    {
                        var cx = GridAbsX + (c + rectW * 0.5f) * cellW;
                        var cy = GridAbsY + (r + rectH * 0.5f) * cellH;
                        best = (c, r, cx, cy, victim, vArea);
                    }
                }
            }

            return best is { } b ? (b.Col, b.Row, b.CenterAbsX, b.CenterAbsY, b.Victim) : null;
        }
    }

    public sealed record LoginUiSnapshot(
        bool IsLoginScreen,
        bool IsCharacterSelectScreen,
        UiNode? UsernameBox,
        UiNode? PasswordBox,
        UiNode? LoginButton,
        bool IsConnectingOrQueue,
        bool HasUnlockOrVerificationPrompt,
        string? DialogTitle,
        string? DialogMessage,
        UiNode? DialogConfirmButton,
        UiNode? PlayButton,
        IReadOnlyList<UiNode> CharacterEntries,
        float CanvasHeight = 1600f,
        bool HasActiveGameState = true)
    {
        public bool HasErrorDialog =>
            !string.IsNullOrWhiteSpace(DialogTitle) || !string.IsNullOrWhiteSpace(DialogMessage);

        public static readonly LoginUiSnapshot Empty = new(
            false, false, null, null, null, false, false, null, null, null, null, Array.Empty<UiNode>(), 1600f, HasActiveGameState: false);
    }

    /// <summary>
    /// Convert a PoE2 UI element rect (in height-normalized 1600p virtual canvas units) to exact
    /// client-area pixel coordinates for any window size, aspect ratio, or DPI scaling.
    /// Live-verified on PoE2 1.0.0c: scale = clientHeight / 1600.0 (exact to &lt;0.5 px on 16:9).
    /// </summary>
    public static (int X, int Y) UiNodeToClientPixel(UiNode node, int clientWidth, int clientHeight, float canvasHeight = 1600f)
    {
        var ch = canvasHeight > 100f ? canvasHeight : 1600f;
        var scale = clientHeight / (double)ch;
        var cx = (node.X + node.Width * 0.5) * scale;
        var cy = (node.Y + node.Height * 0.5) * scale;
        var px = Math.Clamp((int)Math.Round(cx), 1, Math.Max(1, clientWidth - 1));
        var py = Math.Clamp((int)Math.Round(cy), 1, Math.Max(1, clientHeight - 1));
        return (px, py);
    }

    public static (int X, int Y) UiRectToClientPixel(UiRect rect, int clientWidth, int clientHeight, float canvasHeight = 1600f)
    {
        var ch = canvasHeight > 100f ? canvasHeight : 1600f;
        var scale = clientHeight / (double)ch;
        var cx = rect.CenterX * scale;
        var cy = rect.CenterY * scale;
        var px = Math.Clamp((int)Math.Round(cx), 1, Math.Max(1, clientWidth - 1));
        var py = Math.Clamp((int)Math.Round(cy), 1, Math.Max(1, clientHeight - 1));
        return (px, py);
    }

    public sealed record QuestEntry(string Id, string Title, string Detail, int State, bool Completed);

    /// <summary>A static tile-based landmark: a notable terrain feature and its grid centroid.</summary>
    public readonly record struct Landmark(string Name, string Path, System.Numerics.Vector2 Center, int TileCount);

    /// <summary>A raw tile path entry with grid position (unfiltered, for discovery).</summary>
    public readonly record struct TilePathEntry(string Path, System.Numerics.Vector2 Center, int TileCount);

    public sealed record TerrainData(byte[] Walkable, int Width, int Height, int Revision = 0)
    {
        public bool IsWalkable(int x, int y)
            => Walkable is not null
            && (uint)x < (uint)Width
            && (uint)y < (uint)Height
            && y * Width + x < Walkable.Length
            && Walkable[y * Width + x] != 0;
    }

    /// <summary>Resolve the in-game chain. Returns false during loading / character select.</summary>
    public bool TryResolve(out nint inGameState, out nint areaInstance, out nint localPlayer)
    {
        inGameState = areaInstance = localPlayer = 0;
        var gameState = Ptr(_gameStateSlot);
        if (gameState == 0) return false;

        // InGameState = first element of the CurrentStatePtr StdVector; fall back to States[].
        var candidates = new List<nint>(Poe2.GameState.StateSlotCount + 1);
        var vecFirst = Ptr(gameState + Poe2.GameState.CurrentStatePtr);
        if (vecFirst != 0) candidates.Add(Ptr(vecFirst));
        for (var i = 0; i < Poe2.GameState.StateSlotCount; i++)
            candidates.Add(Ptr(gameState + Poe2.GameState.States + (nint)(i * Poe2.GameState.StateSlotStride)));

        foreach (var igs in candidates)
        {
            if (igs == 0) continue;
            var ai = Ptr(igs + Poe2.InGameState.AreaInstanceData);
            if (ai == 0) continue;
            var lp = Ptr(ai + Poe2.AreaInstance.LocalPlayer);
            if (lp == 0) continue;
            if (!ReadMetadata(lp).StartsWith("Metadata/", StringComparison.Ordinal)) continue;
            inGameState = igs; areaInstance = ai; localPlayer = lp;
            return true;
        }
        return false;
    }

    /// <summary>Per-area instance hash. (Caches key on the AreaInstance address; this is for display/ID.)</summary>
    public uint AreaHash(nint areaInstance)
    {
        _reader.TryReadStruct<uint>(areaInstance + Poe2.AreaInstance.CurrentAreaHash, out var h);
        return h;
    }

    /// <summary>Monster/area level (validated live: byte field 1..100; reading int picks up adjacent flag byte as 257 on Lv1).</summary>
    public int AreaLevel(nint areaInstance)
    {
        _reader.TryReadStruct<byte>(areaInstance + Poe2.AreaInstance.CurrentAreaLevel, out var l);
        return l;
    }

    private string _areaCode = ""; private nint _areaCodeFor = -1;

    /// <summary>Area code identifier (e.g. "G1_town"). Cached per area.</summary>
    public string AreaCode(nint areaInstance)
    {
        if (areaInstance == _areaCodeFor) return _areaCode;
        _areaCodeFor = areaInstance;
        var info = Ptr(areaInstance + Poe2.AreaInstance.AreaInfoPtr);
        var s = Ptr(info);
        _areaCode = s == 0 ? "" : _reader.ReadStringUtf16(s, 64);
        return _areaCode;
    }

    private nint _plPlayer, _plPlayerFor;
    private nint PlayerComp(nint localPlayer)
    {
        if (localPlayer != _plPlayerFor) { _plPlayerFor = localPlayer; _plPlayer = ResolveComponent(localPlayer, "Player"); }
        return _plPlayer;
    }

    /// <summary>Local character name (validated via StdWString @ Player+0x1B0).</summary>
    public string PlayerName(nint localPlayer)
    {
        var c = PlayerComp(localPlayer);
        return c == 0 ? "" : ReadStdWString(c + Poe2.PlayerComponent.Name);
    }

    /// <summary>Local character level (byte @ Player+0x20C).</summary>
    public int PlayerLevel(nint localPlayer)
    {
        var c = PlayerComp(localPlayer);
        return c != 0 && _reader.TryReadStruct<byte>(c + Poe2.PlayerComponent.Level, out var b) ? b : 0;
    }

    /// <summary>Local character cumulative experience (uint32 @ Player+0x1E0).</summary>
    public uint PlayerExperience(nint localPlayer)
    {
        var c = PlayerComp(localPlayer);
        return c != 0 && _reader.TryReadStruct<uint>(c + Poe2.PlayerComponent.Experience, out var xp) ? xp : 0u;
    }

    /// <summary>Player grid position (from the Render component's world position ÷ grid ratio).</summary>
    public System.Numerics.Vector2? PlayerGrid(nint localPlayer) => EntityGrid(localPlayer);

    /// <summary>Player 3D world position (X, Y, Z) from the Render component.</summary>
    public Vector3? PlayerWorld(nint localPlayer) => EntityWorld(localPlayer);

    public readonly record struct Vitals(int HpCur, int HpUnreserved, int ManaCur, int ManaUnreserved, int EsCur, int EsUnreserved)
    {
        public float HpPct   => HpUnreserved   > 0 ? 100f * HpCur   / HpUnreserved   : 100f;
        public float ManaPct => ManaUnreserved > 0 ? 100f * ManaCur / ManaUnreserved : 100f;
        public float EsPct   => EsUnreserved   > 0 ? 100f * EsCur   / EsUnreserved   : 0f;
        public bool IsDead   => HpUnreserved   > 0 && HpCur <= 0;
    }

    private nint _plLife, _plLifeFor;

    // Self-healing vital offsets: if the configured Health offset reads garbage after a patch,
    // scan the Life component for valid VitalStructs and auto-relocate. Health is safety-critical
    // (auto-flask); mana degrades safely to "always full" if its offset drifts.
    private int _healthOff = Poe2.Life.Health, _manaOff = Poe2.Life.Mana, _esOff = Poe2.Life.EnergyShield;
    private bool _vitalOffsetsResolved;

    private void EnsureVitalOffsets(nint lifeComp)
    {
        if (_vitalOffsetsResolved || lifeComp == 0) return;
        if (_reader.TryReadStruct<VitalStruct>(lifeComp + Poe2.Life.Health, out var h) && h.LooksValid())
        { _vitalOffsetsResolved = true; return; }

        var found = new List<int>(4);
        for (var off = 0x80; off <= 0x400 && found.Count < 4;)
        {
            if (_reader.TryReadStruct<VitalStruct>(lifeComp + off, out var v) && v.LooksValid())
            { found.Add(off); off += 0x34; }
            else off += 4;
        }
        if (found.Count == 0) return;

        _vitalOffsetsResolved = true;
        _healthOff = found[0];
        if (_healthOff != Poe2.Life.Health)
            Console.WriteLine($"Poe2Live: Life Health offset drifted — auto-relocated " +
                $"0x{Poe2.Life.Health:X}->0x{_healthOff:X}. Update Poe2.Life + re-validate (Research --hp).");
    }

    /// <summary>
    /// Local player HP/mana as current vs. *unreserved* max (auras reserve part of the pool, so
    /// raw Max would understate the real % full). Drives the auto-flask thresholds.
    /// </summary>
    public Vitals? PlayerVitals(nint localPlayer)
    {
        if (localPlayer != _plLifeFor) { _plLifeFor = localPlayer; _plLife = ResolveComponent(localPlayer, "Life"); }
        if (_plLife == 0) return null;
        EnsureVitalOffsets(_plLife);
        if (!_reader.TryReadStruct<VitalStruct>(_plLife + _healthOff, out var hp) || hp.Max <= 0) return null;
        _reader.TryReadStruct<VitalStruct>(_plLife + _manaOff, out var mana);
        _reader.TryReadStruct<VitalStruct>(_plLife + _esOff, out var es);
        return new Vitals(hp.Current, Unreserved(hp), mana.Current, Unreserved(mana), es.Current, Unreserved(es));
    }

    private static int Unreserved(VitalStruct v)
    {
        var reserved = (int)Math.Ceiling(v.ReservedFraction / 10000f * v.Max) + v.ReservedFlat;
        return Math.Max(0, v.Max - reserved);
    }

    /// <summary>
    /// Walk the awake-entity std::map and project each to a grid dot with a category. Visuals /
    /// decorations (id ≥ 0x40000000) are skipped. Render addresses + categories are cached per
    /// entity for the area's lifetime; the per-tick cost is then ~1 pointer read per entity.
    /// </summary>
    private static bool ShouldPersist(EntityCategory cat) =>
        cat is EntityCategory.Transition or EntityCategory.Npc or EntityCategory.Chest;

    public List<EntityDot> Entities(nint areaInstance)
    {
        if (areaInstance != _entCacheKey)
        {
            _renderAddr.Clear(); _lifeAddr.Clear(); _posAddr.Clear(); _ompAddr.Clear(); _chestAddr.Clear();
            _monsterAddr.Clear(); _targetableAddr.Clear(); _pathfindingAddr.Clear(); _npcAddr.Clear();
            _actorAddr.Clear(); _buffsAddr.Clear(); _actorActionTrack.Clear(); _learnedSkillDurationMs.Clear(); _category.Clear(); _meta.Clear(); _iconAddr.Clear(); _transitionDest.Clear(); _entityStatic.Clear(); _groundItem.Clear(); _idAt.Clear();
            _entCacheKey = areaInstance;
            lock (_unknownVisualLock)
            {
                _unknownVisuals.Clear();
                _unknownVisualSeenAt.Clear();
            }
        }
        if (!PersistEntities)
            _persistentCache.Clear();
        else if (areaInstance != _persistentCacheKey)
        {
            _persistentCache.Clear();
            _persistentCacheKey = areaInstance;
        }

        var scanNowUtc = DateTime.UtcNow;
        var dots = new List<EntityDot>(256);
        var liveIds = new HashSet<uint>();
        var head = Ptr(areaInstance + Poe2.AreaInstance.AwakeEntities);
        _reader.TryReadStruct<int>(areaInstance + Poe2.AreaInstance.AwakeEntities + 8, out var size);
        if (head == 0 || size <= 0 || size > 100000) goto merge;

        var root = Ptr(head + Poe2.StdMapNode.Parent);
        _entQueue.Clear(); _entQueue.Enqueue(root);
        _entVisited.Clear();
        while (_entQueue.Count > 0 && _entVisited.Count < 200000)
        {
            var node = _entQueue.Dequeue();
            if (node == 0 || node == head || !_entVisited.Add(node)) continue;

            // One read for the whole node — Left/Right/IsNil/KeyId/ValueEntityPtr are contiguous in
            // 48 bytes, so this replaces 5 separate ReadProcessMemory syscalls per node with one.
            if (_reader.TryReadBytes(node, _nodeBuf) < _nodeBuf.Length) continue;
            if (_nodeBuf[Poe2.StdMapNode.IsNil] != 0) continue;

            var id = BitConverter.ToUInt32(_nodeBuf, Poe2.StdMapNode.KeyId);
            var entity = (nint)BitConverter.ToInt64(_nodeBuf, Poe2.StdMapNode.ValueEntityPtr);
            _entQueue.Enqueue((nint)BitConverter.ToInt64(_nodeBuf, Poe2.StdMapNode.Left));
            _entQueue.Enqueue((nint)BitConverter.ToInt64(_nodeBuf, Poe2.StdMapNode.Right));

            if (entity == 0) continue;

            // Recycle guard: entity addresses are reused within an area. If this address now
            // carries a different id, the prior occupant is gone — evict stale component caches.
            if (_idAt.TryGetValue(entity, out var prevId) && prevId != id) EvictEntity(entity);
            _idAt[entity] = id;

            if (id >= Poe2.EntityList.VisualIdThreshold)
            {
                if (!_meta.TryGetValue(entity, out var vMeta))
                {
                    vMeta = ReadMetadata(entity);
                    _meta[entity] = vMeta;
                }
                var isDynamicGenericEffect = id >= Poe2.EntityList.DynamicEffectIdThreshold
                    && IsDynamicGenericEffectMetadata(vMeta);
                if (!IsVisualHazardMetadata(vMeta) && !isDynamicGenericEffect)
                {
                    if (!IsBenignVisualMetadata(vMeta) && !IsUnknownVisualSuppressed(id, scanNowUtc))
                    {
                        var uvWorld = EntityWorld(entity);
                        var uvw = uvWorld ?? default;
                        var uvg = uvWorld is { } w
                            ? new System.Numerics.Vector2(w.X / Poe2.WorldToGridRatio, w.Y / Poe2.WorldToGridRatio)
                            : System.Numerics.Vector2.Zero;
                        var uvScale = ReadScale(entity);
                        var uvReaction = ReadReaction(entity);
                        var uvDot = new EntityDot(id, entity, uvg, uvw, EntityCategory.Other, vMeta, 0, 0,
                            false, uvReaction, Rarity.NonMonster, false, false, false, false, false,
                            uvScale, -1, LeagueMechanic.None, false, false);
                        RecordUnknownVisualIfUnclassified(in uvDot, scanNowUtc);
                    }
                    continue;
                }

                var vReaction = ReadReaction(entity);
                if (isDynamicGenericEffect && vReaction != 0)
                    continue;

                var vWorld = EntityWorld(entity);
                if (vWorld is not { } vwv) continue;
                var vg = new System.Numerics.Vector2(vwv.X / Poe2.WorldToGridRatio, vwv.Y / Poe2.WorldToGridRatio);
                var vScale = ReadScale(entity);
                var vDot = new EntityDot(id, entity, vg, vwv, EntityCategory.Other, vMeta, 0, 0,
                    false, vReaction, Rarity.NonMonster, false, false, false, false, false,
                    vScale, -1, LeagueMechanic.None, false, false);
                dots.Add(vDot);
                if (!isDynamicGenericEffect)
                    RecordUnknownVisualIfUnclassified(in vDot, scanNowUtc);
                continue;
            }

            var world = EntityWorld(entity);
            if (world is not { } wv) continue;
            var g = new System.Numerics.Vector2(wv.X / Poe2.WorldToGridRatio, wv.Y / Poe2.WorldToGridRatio);

            var cat = Categorize(entity);
            int hpCur = 0, hpMax = 0;
            var opened = false;
            bool isLocked = false;
            bool hasTargetableComponent = true, isTargetable = true;
            if (cat is EntityCategory.Monster or EntityCategory.Player) (hpCur, hpMax) = ReadHp(entity);
            (hasTargetableComponent, isTargetable) = ReadTargetableState(entity);

            if (!_entityStatic.TryGetValue(entity, out var sp))
            {
                var r = cat is EntityCategory.Monster or EntityCategory.Chest ? ReadRarity(entity) : Rarity.NonMonster;
                var boss = cat == EntityCategory.Monster && ReadIsBoss(entity);
                var large = cat == EntityCategory.Chest && ReadIsLarge(entity);
                var sc = ReadScale(entity);
                var spd = cat is EntityCategory.Monster or EntityCategory.Player ? ReadBaseSpeed(entity) : -1;
                var mh = cat is EntityCategory.Player or EntityCategory.Monster ? ReadModelHeightWorld(entity) : 0f;
                var sReact = ReadReaction(entity);
                sp = new EntityStaticProps(r, boss, large, sc, spd, mh, sReact);
                _entityStatic[entity] = sp;
            }

            var rarity = sp.Rarity;
            var isBoss = sp.IsBoss;
            var isLarge = sp.IsLarge;
            var scale = sp.Scale;
            var baseSpeed = sp.BaseSpeed;
            var modelHeightWorld = sp.ModelHeightWorld;

            if (cat == EntityCategory.Chest)
            {
                opened = ReadChestOpened(entity);
                isLocked = ReadIsLocked(entity);
            }

            var meta = _meta.GetValueOrDefault(entity, "");
            if (cat == EntityCategory.Transition && !string.IsNullOrEmpty(meta))
            {
                var dest = ReadTransitionDestination(entity);
                if (!string.IsNullOrEmpty(dest))
                    meta = $"{meta}@{dest}";
            }
            var league = DetectLeague(meta);
            var (poi, iconComplete) = ReadIcon(entity);
            var hasQuestMarker = cat == EntityCategory.Npc && ReadNpcMarker(entity);
            var reaction = cat is EntityCategory.Monster or EntityCategory.Player ? ReadReaction(entity) : sp.StaticReaction;

            var rotation = float.NaN;
            EntityActionState? action = null;
            IReadOnlyList<MemoryBuffSnapshot>? entBuffs = null;
            if (cat is EntityCategory.Player or EntityCategory.Monster)
            {
                var posAddr = GetPositionedAddr(entity);
                if (posAddr != 0)
                    rotation = ReadRotation(posAddr);

                if ((hpMax <= 0 || hpCur > 0)
                    && (cat == EntityCategory.Player
                        || isBoss
                        || rarity is Rarity.Rare or Rarity.Unique))
                {
                    var actorAddr = GetActorAddr(entity);
                    if (actorAddr != 0)
                        action = ReadActorAction(actorAddr, g, isBoss || rarity == Rarity.Unique, scanNowUtc, posAddr);

                    if (cat == EntityCategory.Monster && (reaction & 0x7F) != 1)
                    {
                        var readBuffs = ReadEntityBuffsCached(entity);
                        if (readBuffs.Count > 0)
                            entBuffs = readBuffs;
                    }
                }
            }

            MemoryItemSnapshot? groundItem = null;
            if (cat == EntityCategory.Loot && !_groundItem.TryGetValue(entity, out groundItem))
            {
                groundItem = ReadWorldItemEntity(entity);
                _groundItem[entity] = groundItem;
            }

            var dot = new EntityDot(id, entity, g, wv, cat, meta, hpCur, hpMax,
                poi, reaction, rarity, opened,
                isBoss, isTargetable, isLocked, isLarge, scale, baseSpeed, league, iconComplete, hasQuestMarker,
                rotation, action, modelHeightWorld, hasTargetableComponent, groundItem, entBuffs);
            dots.Add(dot);
            liveIds.Add(id);

            if (cat == EntityCategory.Other && !string.IsNullOrEmpty(meta))
                RecordUnknownVisualIfUnclassified(in dot, scanNowUtc);

            if (ShouldPersist(cat))
                _persistentCache[id] = dot;
        }

        merge:
        foreach (var (id, cached) in _persistentCache)
        {
            if (liveIds.Contains(id)) continue;
            if (cached.Category == EntityCategory.Chest && cached.Opened) continue;
            dots.Add(cached);
        }

        // Dedup transitions stacked at the same grid cell (game spawns many overlapping transition entities)
        var seenTransPos = new HashSet<(int, int)>();
        for (int i = dots.Count - 1; i >= 0; i--)
        {
            if (dots[i].Category != EntityCategory.Transition) continue;
            var key = ((int)dots[i].Grid.X, (int)dots[i].Grid.Y);
            if (!seenTransPos.Add(key))
                dots.RemoveAt(i);
        }

        return dots;
    }

    private void EvictEntity(nint entity)
    {
        if (_actorAddr.TryGetValue(entity, out var oldActor) && oldActor != 0)
            _actorActionTrack.Remove(oldActor);
        _renderAddr.Remove(entity); _lifeAddr.Remove(entity); _posAddr.Remove(entity);
        _ompAddr.Remove(entity); _chestAddr.Remove(entity); _monsterAddr.Remove(entity);
        _targetableAddr.Remove(entity); _pathfindingAddr.Remove(entity); _npcAddr.Remove(entity);
        _actorAddr.Remove(entity); _buffsAddr.Remove(entity); _category.Remove(entity); _meta.Remove(entity); _iconAddr.Remove(entity); _transitionDest.Remove(entity); _entityStatic.Remove(entity); _groundItem.Remove(entity);
    }

    public IReadOnlyList<UnknownVisualSample> GetRecentUnknownVisuals(int maxAgeMs = 600)
    {
        if (maxAgeMs <= 0) return Array.Empty<UnknownVisualSample>();
        var cutoff = DateTime.UtcNow.AddMilliseconds(-maxAgeMs);
        lock (_unknownVisualLock)
        {
            if (_unknownVisuals.Count == 0) return Array.Empty<UnknownVisualSample>();
            List<UnknownVisualSample>? recent = null;
            foreach (var sample in _unknownVisuals)
            {
                if (sample.ObservedAtUtc >= cutoff)
                    (recent ??= new List<UnknownVisualSample>()).Add(sample);
            }
            return recent is null ? Array.Empty<UnknownVisualSample>() : recent;
        }
    }

    private bool IsUnknownVisualSuppressed(uint entityId, DateTime nowUtc)
    {
        lock (_unknownVisualLock)
        {
            return _unknownVisualSeenAt.TryGetValue(entityId, out var prev)
                && (nowUtc - prev).TotalMilliseconds < UnknownVisualDedupMs;
        }
    }

    private static readonly string[] PlayerOwnedVisualKeywords =
    [
        "PlayerSummoned", "WandProjectile", "PlayerArrow", "PlayerBolt", "PlayerMinion", "PlayerSkill"
    ];

    private static bool IsPlayerOwnedVisualMetadata(string meta)
        => !string.IsNullOrEmpty(meta) && ContainsAnyKeyword(meta, PlayerOwnedVisualKeywords);

    private void RecordUnknownVisualIfUnclassified(in EntityDot dot, DateTime nowUtc)
    {
        if (string.IsNullOrEmpty(dot.Metadata)) return;
        if (IsPlayerOwnedVisualMetadata(dot.Metadata)) return;
        if (dot.IsFriendly) return;
        if (IsBenignVisualMetadata(dot.Metadata)) return;
        if (POE2Radar.Core.Domain.WorldModel.TryClassifyGroundHazard(dot, out _, out _)) return;

        lock (_unknownVisualLock)
        {
            if (_unknownVisualSeenAt.TryGetValue(dot.Id, out var prev)
                && (nowUtc - prev).TotalMilliseconds < UnknownVisualDedupMs)
                return;

            _unknownVisualSeenAt[dot.Id] = nowUtc;
            if (_unknownVisuals.Count >= MaxUnknownVisualSamples)
                _unknownVisuals.Dequeue();
            _unknownVisuals.Enqueue(new UnknownVisualSample(
                dot.Id,
                dot.Metadata,
                dot.Grid,
                dot.Scale,
                nowUtc));

            if (_unknownVisualSeenAt.Count > MaxUnknownVisualSamples * 2
                && (nowUtc - _unknownVisualLastPruneUtc).TotalSeconds >= 5.0)
            {
                PruneUnknownVisualDedupLocked(nowUtc);
            }
        }
    }

    private void PruneUnknownVisualDedupLocked(DateTime nowUtc)
    {
        _unknownVisualLastPruneUtc = nowUtc;
        List<uint>? stale = null;
        foreach (var kv in _unknownVisualSeenAt)
        {
            if ((nowUtc - kv.Value).TotalMilliseconds >= UnknownVisualDedupMs * 4.0)
                (stale ??= new List<uint>()).Add(kv.Key);
        }
        if (stale is null) return;
        for (var i = 0; i < stale.Count; i++)
            _unknownVisualSeenAt.Remove(stale[i]);
    }

    public bool ReadNpcMarker(nint entity)
    {
        if (!_npcAddr.TryGetValue(entity, out var npc))
        {
            npc = ResolveComponent(entity, "NPC");
            _npcAddr[entity] = npc;
        }
        if (npc == 0) return false;
        return _reader.TryReadStruct<byte>(npc + Poe2.NpcComponent.MarkerEnabled, out var b) && b != 0;
    }

    /// <summary>
    /// Reads the destination WorldArea Code and localized Name (e.g. <c>"G1_2|皆伐"</c>) from an
    /// AreaTransition entity's <c>AreaTransition (+0x48 -> WorldAreaRow)</c> component.
    /// Live-validated on PoE2 1.0.0c so generic <c>AreaTransition_Animate</c> exits match target zones reliably.
    /// </summary>
    public string ReadTransitionDestination(nint entity)
    {
        if (_transitionDest.TryGetValue(entity, out var cached))
            return cached;

        var result = "";
        var comp = ResolveComponent(entity, "AreaTransition");
        if (comp != 0)
        {
            var worldArea = Ptr(comp + Poe2.AreaTransitionComponent.WorldAreaPtr);
            if (worldArea != 0)
            {
                var codePtr = Ptr(worldArea + Poe2.WorldAreaRow.CodePtr);
                var namePtr = Ptr(worldArea + Poe2.WorldAreaRow.NamePtr);
                var code = codePtr != 0 ? SanitizeUiLabel(_reader.ReadStringUtf16(codePtr, 64)) : "";
                var name = namePtr != 0 ? SanitizeUiLabel(_reader.ReadStringUtf16(namePtr, 64)) : "";
                if (code.Length > 0 && name.Length > 0)
                    result = $"{code}|{name}";
                else if (code.Length > 0)
                    result = code;
                else if (name.Length > 0)
                    result = name;
            }
        }

        _transitionDest[entity] = result;
        return result;
    }

    private static string SanitizeUiLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var trimmed = raw.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (char.IsControl(c) || char.IsSurrogate(c))
                return "";
        }
        return trimmed;
    }

    /// <summary>
    /// The entity's POI state from its MinimapIcon component. The component stays put once resolved,
    /// so we cache only its ADDRESS and read CompletedState live every tick (it flips).
    /// </summary>
    private (bool poi, bool complete) ReadIcon(nint entity)
    {
        if (!_iconAddr.TryGetValue(entity, out var icon))
        {
            icon = ResolveComponent(entity, "MinimapIcon");
            _iconAddr[entity] = icon;
        }
        if (icon == 0) return (false, false);
        var complete = _reader.TryReadStruct<int>(icon + Poe2.MinimapIcon.CompletedState, out var s) && s != 0;
        return (true, complete);
    }

    private Rarity ReadRarity(nint entity)
    {
        if (!_ompAddr.TryGetValue(entity, out var omp))
        {
            omp = ResolveComponent(entity, "ObjectMagicProperties");
            _ompAddr[entity] = omp;
        }
        if (omp == 0) return Rarity.Normal;
        if (!_reader.TryReadStruct<int>(omp + Poe2.ObjectMagicProperties.Rarity, out var r) || r is < 0 or > 3)
            return Rarity.Normal;
        return (Rarity)r;
    }

    private nint GetPositionedAddr(nint entity)
    {
        if (!_posAddr.TryGetValue(entity, out var pos))
        {
            pos = ResolveComponent(entity, "Positioned");
            _posAddr[entity] = pos;
        }
        return pos;
    }

    private nint GetActorAddr(nint entity)
    {
        if (!_actorAddr.TryGetValue(entity, out var actor))
        {
            actor = ResolveComponent(entity, "Actor");
            _actorAddr[entity] = actor;
        }
        return actor;
    }

    private byte ReadReaction(nint entity)
    {
        var pos = GetPositionedAddr(entity);
        if (pos == 0) return 0;
        return _reader.TryReadStruct<byte>(pos + Poe2.Positioned.Reaction, out var b) ? b : (byte)0;
    }

    private float ReadRotation(nint posAddr)
    {
        if (posAddr == 0) return float.NaN;
        if (!_reader.TryReadStruct<float>(posAddr + Poe2.Positioned.Rotation, out var r)) return float.NaN;
        // Live PoE2 Positioned.Rotation frequently reads 0f or denormal/sub-milliradian garbage (e.g. 0.00144, 1e-23);
        // treat near-zero values as unpopulated so WorldModel aims Boss Cone hazards toward the player instead of due East.
        return float.IsFinite(r) && MathF.Abs(r) >= 0.01f && MathF.Abs(r) <= MathF.Tau + 0.25f ? r : float.NaN;
    }

    // Live-measured frame-data & 2D Sector SDF geometry profiles seeded from boss_probe,
    // inc_20261220_172253_327_playerdeath.json, inc_20261221_001351_460_playerdeath.json,
    // and Act 1 Beira (UrchinHagBoss) live boss_probe/incident captures:
    // Swollen Miller: skill_4415 & skill_5095 (~1090ms fast swings), skill_35554/36057/3559/36603 (long-range fan shockwaves),
    // skill_37510 (~2112ms heavy slam/rush).
    // Beira (UrchinHagBoss): skill_499 (ice shard volley cone), skill_33018 (ice shard burst cone),
    // skill_519 (ranged cast cone), and skill_1230/33625/34378 (live-observed cast IDs).
    private static readonly Dictionary<int, SkillFrameProfile> KnownSkillFrameProfiles = new()
    {
        [4415]  = new SkillFrameProfile(StartupMs: 320f, ActiveMs: 260f, RecoveryMs: 510f, ShapeHint: "Cone", Range: 28f, WidthOrRadius: 14f, HalfAngleDeg: 45f),
        [5095]  = new SkillFrameProfile(StartupMs: 320f, ActiveMs: 260f, RecoveryMs: 510f, ShapeHint: "Cone", Range: 28f, WidthOrRadius: 14f, HalfAngleDeg: 45f),
        [32825] = new SkillFrameProfile(StartupMs: 360f, ActiveMs: 440f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 28f, WidthOrRadius: 14f, HalfAngleDeg: 45f),
        [3559]  = new SkillFrameProfile(StartupMs: 340f, ActiveMs: 280f, RecoveryMs: 480f, ShapeHint: "Cone", Range: 38f, WidthOrRadius: 16f, HalfAngleDeg: 46f),
        [35554] = new SkillFrameProfile(StartupMs: 350f, ActiveMs: 300f, RecoveryMs: 470f, ShapeHint: "Cone", Range: 38f, WidthOrRadius: 16f, HalfAngleDeg: 46f),
        [36057] = new SkillFrameProfile(StartupMs: 350f, ActiveMs: 300f, RecoveryMs: 470f, ShapeHint: "Cone", Range: 38f, WidthOrRadius: 16f, HalfAngleDeg: 46f),
        [36603] = new SkillFrameProfile(StartupMs: 350f, ActiveMs: 300f, RecoveryMs: 470f, ShapeHint: "Cone", Range: 40f, WidthOrRadius: 16f, HalfAngleDeg: 46f),
        [37510] = new SkillFrameProfile(StartupMs: 400f, ActiveMs: 460f, RecoveryMs: 1200f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 16f, HalfAngleDeg: 48f),
        // Beira of the Rotten Pack (UrchinHagBoss)
        [499]   = new SkillFrameProfile(StartupMs: 500f, ActiveMs: 450f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 15f, HalfAngleDeg: 48f),
        [33018] = new SkillFrameProfile(StartupMs: 420f, ActiveMs: 360f, RecoveryMs: 380f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 15f, HalfAngleDeg: 46f),
        [519]   = new SkillFrameProfile(StartupMs: 380f, ActiveMs: 320f, RecoveryMs: 360f, ShapeHint: "Cone", Range: 34f, WidthOrRadius: 15f, HalfAngleDeg: 46f),
        [1230]  = new SkillFrameProfile(StartupMs: 380f, ActiveMs: 320f, RecoveryMs: 400f, ShapeHint: "Cone", Range: 34f, WidthOrRadius: 15f, HalfAngleDeg: 46f),
        [33625] = new SkillFrameProfile(StartupMs: 400f, ActiveMs: 340f, RecoveryMs: 420f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 15f, HalfAngleDeg: 46f),
        [34378] = new SkillFrameProfile(StartupMs: 400f, ActiveMs: 340f, RecoveryMs: 420f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 15f, HalfAngleDeg: 46f),
        // Lachlann of Endless Lament (BitterGuyBoss, G1_7) — live-measured from inc_20261227_011229 & boss_probe_011227
        // + PoE2DB act1_boss_moves.json (1785ms slams/melees, 1000..2000ms cold storms/surges).
        [22210] = new SkillFrameProfile(StartupMs: 650f, ActiveMs: 750f, RecoveryMs: 420f, ShapeHint: "Cone", Range: 34f, WidthOrRadius: 16f, HalfAngleDeg: 52f),
        [24333] = new SkillFrameProfile(StartupMs: 550f, ActiveMs: 800f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 16f, HalfAngleDeg: 50f),
        [56035] = new SkillFrameProfile(StartupMs: 550f, ActiveMs: 700f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 42f, WidthOrRadius: 16f, HalfAngleDeg: 48f),
        [58175] = new SkillFrameProfile(StartupMs: 650f, ActiveMs: 850f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 17f, HalfAngleDeg: 55f),
        [20113] = new SkillFrameProfile(StartupMs: 500f, ActiveMs: 700f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 40f, WidthOrRadius: 16f, HalfAngleDeg: 48f),
        [53925] = new SkillFrameProfile(StartupMs: 550f, ActiveMs: 750f, RecoveryMs: 450f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 16f, HalfAngleDeg: 50f),
    };

    /// <summary>
    /// Returns true if <paramref name="skillId"/> has a live-calibrated entry in <see cref="KnownSkillFrameProfiles"/>.
    /// </summary>
    public static bool IsKnownSkillFrameProfile(int skillId)
        => skillId > 0 && KnownSkillFrameProfiles.ContainsKey(skillId);

    /// <summary>
    /// Resolves calibrated Startup/Active/Recovery frame data for a live SkillId, falling back
    /// from known live-measured profiles to online EMA duration calibration, then a universal
    /// Boss-aware fallback profile (since PoE2 randomizes numeric SkillIds across instances!).
    /// </summary>
    public static SkillFrameProfile ResolveSkillFrameProfile(int skillId, float learnedTotalMs = 0f, bool isBossOrUnique = false)
    {
        if (skillId > 0 && KnownSkillFrameProfiles.TryGetValue(skillId, out var known))
            return known;

        if (learnedTotalMs >= 600f && learnedTotalMs <= 4500f)
        {
            var startup = Math.Clamp(learnedTotalMs * 0.34f, isBossOrUnique ? 420f : 280f, 680f);
            var active = Math.Clamp(learnedTotalMs * 0.42f, isBossOrUnique ? 520f : 260f, 950f);
            var recovery = MathF.Max(360f, learnedTotalMs - startup - active);
            return new SkillFrameProfile(
                StartupMs: startup,
                ActiveMs: active,
                RecoveryMs: recovery,
                ShapeHint: isBossOrUnique ? "Cone" : "Circle",
                Range: isBossOrUnique ? 36f : 18f,
                WidthOrRadius: isBossOrUnique ? 15f : 12f,
                HalfAngleDeg: isBossOrUnique ? 50f : 42f);
        }

        // PoE2's Actor.CurrentAction.SkillId changes across instances (e.g. Run 1: 22210/24333/56035/58175 vs
        // Run 2: 1069/32812/58687). Give any Boss/Unique executing an unmapped SkillId a conservative Boss-aware
        // profile (550ms Startup / 800ms Active / 420ms Recovery, 36-cell 50-deg Cone & 15-cell melee slam)
        // instead of a short trash-mob profile that prematurely fakes Recovery mid-slam!
        if (isBossOrUnique)
            return new SkillFrameProfile(StartupMs: 550f, ActiveMs: 800f, RecoveryMs: 420f, ShapeHint: "Cone", Range: 36f, WidthOrRadius: 15f, HalfAngleDeg: 50f);

        return new SkillFrameProfile(StartupMs: 360f, ActiveMs: 440f, RecoveryMs: 450f, ShapeHint: "Circle", Range: 18f, WidthOrRadius: 12f, HalfAngleDeg: 42f);
    }

    private EntityActionState? ReadActorAction(
        nint actorAddr,
        System.Numerics.Vector2 entityGrid,
        bool isBossOrUnique,
        DateTime nowUtc,
        nint posAddr = 0)
    {
        if (actorAddr == 0) return null;

        Span<byte> stateBuf = stackalloc byte[Poe2.ActorComponent.StateReadLength];
        if (_reader.TryReadBytes(actorAddr + Poe2.ActorComponent.StateReadStart, stateBuf) < stateBuf.Length)
            return null;

        _actorActionTrack.TryGetValue(actorAddr, out var track);
        var wasCastingBefore = track.WasCasting;
        var prevSkillId = track.LastSkillId;
        var prevPeakMs = track.PeakElapsedMs;

        var rawSkillId = (int)BitConverter.ToUInt16(
            stateBuf.Slice(Poe2.ActorComponent.SkillId - Poe2.ActorComponent.StateReadStart, 2));
        var lookupSkillId = rawSkillId > 0 ? rawSkillId : prevSkillId;
        var learnedTotal = lookupSkillId > 0 && _learnedSkillDurationMs.TryGetValue(lookupSkillId, out var lt) ? lt : 0f;
        var hasKnownOrLearnedProfile = (lookupSkillId > 0 && KnownSkillFrameProfiles.ContainsKey(lookupSkillId))
            || learnedTotal >= 600f;
        SkillFrameProfile? frameOverride = hasKnownOrLearnedProfile
            ? ResolveSkillFrameProfile(lookupSkillId, learnedTotal, isBossOrUnique)
            : null;

        var state = DecodeActorActionState(stateBuf, ref track, nowUtc, isBossOrUnique, frameOverride);

        // Online EMA calibration when a genuine cast finishes (1 -> 0 falling edge on ActionFlagCastingBit)
        if (wasCastingBefore && !track.WasCasting && prevSkillId > 0 && prevPeakMs is >= 600f and <= 4500f)
        {
            _learnedSkillDurationMs[prevSkillId] = _learnedSkillDurationMs.TryGetValue(prevSkillId, out var existing)
                ? existing * 0.65f + prevPeakMs * 0.35f
                : prevPeakMs;
        }

        // Live-verified 2026-12-29 on G2_4_3 ForsakenSon@27 (20Hz azarian_deep_probe):
        // Heavy Boss slams/sweeps (e.g. 1.70s GAForsakenSonDoubleSlam / 1.90s GAForsakenSonLacerateFire)
        // execute with Actor.ActionFlags=0x400002 (casting bit 0x0080 == 0!), while Positioned+0x280 holds
        // the exact constant action duration (1.70s / 1.90s) and Positioned+0x28C ticks smoothly at 30Hz
        // from 0.03s -> duration while the Boss stands stationary! In contrast, walking shrinks pDur every
        // frame (1.56->1.36->...->0.41) with pEl stuck near 0.00. Decode stationary heavy windups directly
        // so combat evasion gets 650-1650ms of accurate countdown AND a true post-slam Recovery punish window!
        if (isBossOrUnique && posAddr != 0 && (state is null || state.Phase == ActorActionPhase.Recovery))
        {
            if (_reader.TryReadStruct<float>(posAddr + Poe2.Positioned.ActionDurationSec, out var posDur)
                && _reader.TryReadStruct<float>(posAddr + Poe2.Positioned.ActionElapsedSec, out var posEl)
                && float.IsFinite(posDur) && float.IsFinite(posEl))
            {
                var movedSinceLast = track.LastPosSampleUtc != DateTime.MinValue
                    ? MathF.Sqrt((entityGrid.X - track.LastPosGridX) * (entityGrid.X - track.LastPosGridX)
                               + (entityGrid.Y - track.LastPosGridY) * (entityGrid.Y - track.LastPosGridY))
                    : 0f;
                var sameStableDur = MathF.Abs(posDur - track.LastPosDurationSec) <= 0.03f;
                var elAdvancing = posEl > track.LastPosElapsedSec + 0.005f;
                var isValidDurRange = posDur >= 0.85f && posDur <= 3.20f && posEl >= 0.01f && posEl < posDur - 0.02f;
                var sameAsConsumed = MathF.Abs(posDur - track.LastConsumedWindupDurSec) <= 0.02f
                    && MathF.Abs(posEl - track.LastConsumedWindupElSec) <= 0.01f;
                var startingNewWindup = isValidDurRange
                    && movedSinceLast <= 0.5f
                    && ((!track.WasPosWindup && posEl <= 0.45f && (elAdvancing || !sameAsConsumed))
                        || (track.WasPosWindup && !sameStableDur && posEl <= 0.45f)
                        || (track.WasPosWindup && sameStableDur && posEl < track.LastPosElapsedSec - 0.08f));
                if (startingNewWindup)
                {
                    track.PosWindupStartUtc = nowUtc;
                    track.PosWindupStartElSec = posEl;
                }
                else if (track.WasPosWindup && track.PosWindupStartUtc == DateTime.MinValue)
                {
                    track.PosWindupStartUtc = nowUtc;
                    track.PosWindupStartElSec = posEl;
                }
                else if (elAdvancing && track.WasPosWindup)
                {
                    // Re-anchor wall-clock fallback to fresh hardware ticks whenever posEl advances cleanly.
                    track.PosWindupStartUtc = nowUtc;
                    track.PosWindupStartElSec = posEl;
                }

                // Live-verified on G2_4_3 Azarian (inc_100711/101012/101656/101836): on several heavy slams/flame shots,
                // Positioned+0x28C freezes at 0.033..0.231s while posDur stays locked for the entire 0.9-2.0s windup.
                // Advance via wall-clock fallback so RemainingStartupMs crosses the dodge threshold on time AND
                // expires cleanly past posDur+0.30s instead of freezing forever!
                var wallSinceAnchorSec = track.PosWindupStartUtc != DateTime.MinValue
                    ? MathF.Max(0f, (float)(nowUtc - track.PosWindupStartUtc).TotalSeconds)
                    : 0f;
                var effectiveElSec = elAdvancing
                    ? posEl
                    : MathF.Max(posEl, track.PosWindupStartElSec + wallSinceAnchorSec);
                var withinWallDuration = effectiveElSec < posDur + 0.30f;

                var isHeavyStationaryWindup = isValidDurRange
                    && movedSinceLast <= 0.85f
                    && withinWallDuration
                    && (startingNewWindup || (sameStableDur && (elAdvancing || track.WasPosWindup)));

                if (isHeavyStationaryWindup)
                {
                    track.WasPosWindup = true;
                    track.CastEndedUtc = DateTime.MinValue;
                    var totalMs = posDur * 1000f;
                    var activeMs = Math.Clamp(totalMs * 0.18f, 220f, 340f);
                    var startupMs = MathF.Max(320f, totalMs - activeMs);
                    var elapsedMs = MathF.Min(effectiveElSec * 1000f, totalMs);
                    var phase = elapsedMs < startupMs ? ActorActionPhase.Startup : ActorActionPhase.Active;
                    state = new EntityActionState(
                        SkillName: "boss_windup",
                        SkillId: 0,
                        Phase: phase,
                        ElapsedMs: elapsedMs,
                        StartupMs: startupMs,
                        ActiveMs: activeMs,
                        RecoveryMs: 480f,
                        DestinationGrid: null,
                        ShapeHint: "Line",
                        Range: 95f,
                        WidthOrRadius: 15.0f,
                        HalfAngleDeg: 0f);
                }
                else if (track.WasPosWindup)
                {
                    track.WasPosWindup = false;
                    track.PosWindupStartUtc = DateTime.MinValue;
                    track.PosWindupStartElSec = 0f;
                    track.LastConsumedWindupDurSec = posDur;
                    track.LastConsumedWindupElSec = posEl;
                    // Only emit post-windup Recovery when the Boss actually stayed stationary; if the Boss suddenly
                    // launched a 40 cells/s whirlwind charge (movedSinceLast > 0.45f), NEVER fake a 480ms Recovery!
                    if (movedSinceLast <= 0.45f && MathF.Max(track.LastPosElapsedSec, effectiveElSec) >= 0.45f)
                    {
                        track.CastEndedUtc = nowUtc;
                        track.RecoveryWindowMs = 480f;
                        state = new EntityActionState(
                            SkillName: "boss_windup",
                            SkillId: 0,
                            Phase: ActorActionPhase.Recovery,
                            ElapsedMs: track.LastPosDurationSec * 1000f,
                            StartupMs: MathF.Max(320f, track.LastPosDurationSec * 1000f - 280f),
                            ActiveMs: 280f,
                            RecoveryMs: 480f,
                            DestinationGrid: null,
                            ShapeHint: "Line",
                            Range: 24f,
                            WidthOrRadius: 14f,
                            HalfAngleDeg: 0f);
                    }
                }

                track.LastPosDurationSec = posDur;
                track.LastPosElapsedSec = posEl;
                track.LastPosGridX = entityGrid.X;
                track.LastPosGridY = entityGrid.Y;
                track.LastPosSampleUtc = nowUtc;
            }
        }

        _actorActionTrack[actorAddr] = track;
        return state;
    }

    /// <summary>
    /// Pure, deterministic decoder for the live-verified PoE2 ActorComponent action state machine
    /// (<c>+0x2B0 ActionFlags</c> with <c>0x0080</c> casting bit, <c>+0x2CC ActionSeq</c>,
    /// <c>+0x2D0 ElapsedSec</c> 30Hz float stopwatch, <c>+0x2D4 SkillId</c>).
    /// Outputs exact <c>ElapsedMs</c> across <c>Startup -&gt; Active -&gt; Recovery</c>, with a brief
    /// post-cast Recovery grace window on the casting-bit falling edge so Whiff Punish fires reliably.
    /// </summary>
    public static EntityActionState? DecodeActorActionState(
        ReadOnlySpan<byte> stateBuf,
        ref ActorActionTrack track,
        DateTime nowUtc,
        bool isBossOrUnique = true,
        SkillFrameProfile? frameOverride = null)
    {
        if (stateBuf.Length < Poe2.ActorComponent.StateReadLength)
            return null;

        const int seqRel = Poe2.ActorComponent.ActionSeq - Poe2.ActorComponent.StateReadStart;
        const int elapsedRel = Poe2.ActorComponent.ElapsedSec - Poe2.ActorComponent.StateReadStart;
        const int skillRel = Poe2.ActorComponent.SkillId - Poe2.ActorComponent.StateReadStart;

        var actionFlags = BitConverter.ToUInt32(stateBuf.Slice(0, 4));
        var actionSeq = BitConverter.ToUInt32(stateBuf.Slice(seqRel, 4));
        var rawElapsedSec = BitConverter.ToSingle(stateBuf.Slice(elapsedRel, 4));
        var skillId = (int)BitConverter.ToUInt16(stateBuf.Slice(skillRel, 2));

        var elapsedValid = float.IsFinite(rawElapsedSec) && rawElapsedSec >= 0f && rawElapsedSec <= 15.0f;
        var isCasting = (actionFlags & Poe2.ActorComponent.ActionFlagCastingBit) != 0;

        const float PostCastRecoveryGraceMs = 350f;
        var profile = frameOverride ?? ResolveSkillFrameProfile(skillId > 0 ? skillId : track.LastSkillId, isBossOrUnique: isBossOrUnique);
        var startupMs = profile.StartupMs;
        var activeMs = profile.ActiveMs;
        var recoveryMs = profile.RecoveryMs;

        if (isCasting)
        {
            var curSec = elapsedValid ? rawElapsedSec : 0f;
            var isNewCast = !track.WasCasting
                || (actionSeq != 0 && track.LastActionSeq != 0 && actionSeq != track.LastActionSeq)
                || (skillId != 0 && track.LastSkillId != 0 && skillId != track.LastSkillId)
                || curSec < track.LastElapsedSec - 0.04f;

            if (isNewCast)
            {
                // If the engine reset the 30Hz stopwatch on cast start (typical: 0.000..0.250s),
                // keep BaseElapsedSec = 0 so ElapsedMs is the exact hardware stopwatch reading.
                // Only rebase if a continuous non-cast movement timer bled across the 0->1 cast edge.
                var continuousFromIdleTimer = !track.WasCasting
                    && curSec > 0.25f
                    && track.LastElapsedSec > 0.01f
                    && curSec >= track.LastElapsedSec - 0.01f
                    && (curSec - track.LastElapsedSec) <= 0.22f;

                track.BaseElapsedSec = continuousFromIdleTimer ? curSec : 0f;
                track.PeakElapsedMs = 0f;
                track.CastEndedUtc = DateTime.MinValue;
            }

            var elapsedSec = MathF.Max(0f, curSec - track.BaseElapsedSec);
            var elapsedMs = elapsedSec * 1000f;

            track.WasCasting = true;
            track.LastActionSeq = actionSeq;
            track.LastSkillId = skillId;
            track.LastElapsedSec = curSec;
            if (elapsedMs > track.PeakElapsedMs)
                track.PeakElapsedMs = elapsedMs;

            const float UnmappedBossActiveCapMs = 1800f;
            var isMappedSkill = skillId > 0 && KnownSkillFrameProfiles.ContainsKey(skillId);
            var isUnmappedBossCast = isBossOrUnique && frameOverride is null && !isMappedSkill;
            // Live-verified on Lachlann V3 (inc_20261227_021232 F0-F3): unmapped Boss walk/channel actions
            // (e.g. skill_62973 holding 0x0080 open for 7,953ms) must never lock the AI in an infinite Active cone.
            // Keep track state updated above so elapsedMs never resets, and stop emitting Active past 1800ms.
            if (isUnmappedBossCast && elapsedMs > UnmappedBossActiveCapMs)
                return null;

            // Live-verified on G2_4_3 Azarian (inc_20261229_101836 skill_55300/61698 whirlwind charge -104/-92/-90/-104HP):
            // Never report Phase=Recovery while ActionFlagCastingBit (0x0080) is STILL set on an unmapped Boss skill
            // (even after online EMA learns a duration): the Boss is still spinning/channeling! Wait for the 1->0 edge.
            var isUncalibratedLongCast = isBossOrUnique
                && elapsedMs <= 2400f
                && (!isMappedSkill || elapsedMs > startupMs + activeMs + recoveryMs);
            var phase = elapsedMs < startupMs
                ? ActorActionPhase.Startup
                : (elapsedMs < startupMs + activeMs || isUncalibratedLongCast)
                    ? ActorActionPhase.Active
                    : ActorActionPhase.Recovery;

            var skillName = skillId > 0
                ? $"skill_{skillId}"
                : (actionSeq != 0 ? $"action_{actionSeq & 0xFFFFu}" : "boss_action");

            return new EntityActionState(
                SkillName: skillName,
                SkillId: skillId,
                Phase: phase,
                ElapsedMs: elapsedMs,
                StartupMs: startupMs,
                ActiveMs: activeMs,
                RecoveryMs: recoveryMs,
                DestinationGrid: null,
                ShapeHint: isBossOrUnique ? profile.ShapeHint : "",
                Range: isBossOrUnique ? profile.Range : 14f,
                WidthOrRadius: isBossOrUnique ? profile.WidthOrRadius : 12f,
                HalfAngleDeg: isBossOrUnique ? profile.HalfAngleDeg : 0f);
        }

        // Casting flag (0x0080) is clear: transition into brief post-cast Recovery grace for Whiff Punish
        // ONLY if the observed cast actually progressed through a real windup/swing (never emit fake
        // Recovery at 630ms after a short 99-264ms step-in/multi-stage blip like Lachlann skill_58175/22210!).
        if (track.WasCasting)
        {
            track.WasCasting = false;
            var minCompletedCastMs = MathF.Max(300f, MathF.Min(startupMs + activeMs * 0.5f, 750f));
            if (track.PeakElapsedMs >= minCompletedCastMs)
            {
                track.CastEndedUtc = nowUtc;
                track.RecoveryWindowMs = PostCastRecoveryGraceMs;
            }
            else
            {
                track.CastEndedUtc = DateTime.MinValue;
            }
        }

        track.LastElapsedSec = elapsedValid ? rawElapsedSec : 0f;

        if (track.CastEndedUtc != DateTime.MinValue)
        {
            var sinceEndMs = (float)(nowUtc - track.CastEndedUtc).TotalMilliseconds;
            if (sinceEndMs >= 0f && sinceEndMs <= track.RecoveryWindowMs)
            {
                var recSkillId = track.LastSkillId;
                var recName = recSkillId > 0
                    ? $"skill_{recSkillId}"
                    : (track.LastActionSeq != 0 ? $"action_{track.LastActionSeq & 0xFFFFu}" : "boss_action");
                return new EntityActionState(
                    SkillName: recName,
                    SkillId: recSkillId,
                    Phase: ActorActionPhase.Recovery,
                    ElapsedMs: startupMs + activeMs + sinceEndMs,
                    StartupMs: startupMs,
                    ActiveMs: activeMs,
                    RecoveryMs: MathF.Max(recoveryMs, track.RecoveryWindowMs),
                    DestinationGrid: null,
                    ShapeHint: isBossOrUnique ? "Cone" : "",
                    Range: isBossOrUnique ? 22f : 14f,
                    WidthOrRadius: isBossOrUnique ? 14f : 12f,
                    HalfAngleDeg: isBossOrUnique ? 45f : 0f);
            }

            track.CastEndedUtc = DateTime.MinValue;
        }

        return null;
    }

    private string? TryReadSkillName(nint skillPtr)
    {
        var u = (ulong)skillPtr;
        if (u <= 0x10000UL || u >= 0x7FFFFFFFFFFFUL) return null;

        // Safely probe a direct UTF-16 identifier pointer at common ActiveSkill/GrantedEffect offsets.
        ReadOnlySpan<int> offsets = [0x00, 0x08, 0x10, 0x18];
        for (var i = 0; i < offsets.Length; i++)
        {
            var strPtr = Ptr(skillPtr + offsets[i]);
            if (strPtr == 0 || ((ulong)strPtr & 1UL) != 0) continue;
            var candidate = _reader.ReadStringUtf16(strPtr, 64);
            if (IsPlausibleSkillIdentifier(candidate))
                return candidate;
        }
        return null;
    }

    private static bool IsPlausibleSkillIdentifier(string value)
    {
        if (value.Length is < 3 or > 64) return false;
        if (!char.IsAsciiLetter(value[0])) return false;
        for (var i = 1; i < value.Length; i++)
        {
            var c = value[i];
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '/' or ' '))
                return false;
        }
        return true;
    }

    private (int cur, int max) ReadHp(nint entity)
    {
        if (!_lifeAddr.TryGetValue(entity, out var life))
        {
            life = ResolveComponent(entity, "Life");
            _lifeAddr[entity] = life;
        }
        if (life == 0) return (0, 0);
        if (!_reader.TryReadStruct<VitalStruct>(life + _healthOff, out var v)) return (0, 0);
        return (v.Current, v.Max);
    }

    private List<Landmark>? _landmarks;
    private nint _landmarksKey = -1;
    private List<TilePathEntry>? _tilePaths;
    private nint _tilePathsKey = -1;

    /// <summary>
    /// Static tile-based landmarks for the area (boss arenas, treasure, waypoints, mechanics…).
    /// Scans the terrain tile grid once per area (cached): each tile's TgtPath, grouped by path
    /// for "interesting" features, with the grid centroid of each group. This is the pre-explored
    /// "X is over here" layer — terrain-feature granularity, not a per-monster spawn table.
    /// </summary>
    public IReadOnlyList<Landmark> Landmarks(nint areaInstance)
    {
        if (areaInstance == _landmarksKey && _landmarks is not null) return _landmarks;
        _landmarksKey = areaInstance;
        _landmarks = ScanLandmarks(areaInstance);
        return _landmarks;
    }

    private List<Landmark> ScanLandmarks(nint areaInstance)
    {
        var result = new List<Landmark>();
        var terrain = areaInstance + Poe2.AreaInstance.TerrainMetadata;
        if (!_reader.TryReadStruct<long>(terrain + Poe2.Terrain.TotalTiles, out var tilesX) || tilesX <= 0) return result;
        var first = Ptr(terrain + Poe2.Terrain.TileDetailsPtr);
        if (!_reader.TryReadStruct<nint>(terrain + Poe2.Terrain.TileDetailsPtr + 8, out var last) || first == 0) return result;
        var totalTiles = ((long)last - (long)first) / Poe2.TileStructureSize;
        if (totalTiles is <= 0 or > 1_000_000) return result;

        var ac = AreaCode(areaInstance);
        var pathCache = new Dictionary<nint, string?>();
        var tilePointsByPath = new Dictionary<string, List<(int X, int Y)>>();
        var customLabels = new Dictionary<string, string>();

        for (long i = 0; i < totalTiles; i++)
        {
            var tile = first + (nint)(i * Poe2.TileStructureSize);
            var tgtFile = Ptr(tile + Poe2.TileStructure.TgtFilePtr);
            if (tgtFile == 0) continue;
            if (!pathCache.TryGetValue(tgtFile, out var p))
            {
                p = ReadStdWString(tgtFile + Poe2.TgtFileStruct.TgtPath);
                if (string.IsNullOrEmpty(p)) p = null;
                pathCache[tgtFile] = p;
            }
            if (p is null) continue;

            if (!customLabels.ContainsKey(p))
            {
                var label = CustomLandmarkData.TryMatch(ac, p);
                if (label != null) customLabels[p] = label;
            }
            if (!customLabels.ContainsKey(p) && !IsInterestingLandmark(p))
                continue;

            var gx = (int)((i % tilesX) * Poe2.Terrain.TileGridCells);
            var gy = (int)((i / tilesX) * Poe2.Terrain.TileGridCells);
            if (!tilePointsByPath.TryGetValue(p, out var pts))
            {
                pts = new List<(int X, int Y)>(16);
                tilePointsByPath[p] = pts;
            }
            pts.Add((gx, gy));
        }

        foreach (var (path, pts) in tilePointsByPath)
        {
            var name = customLabels.TryGetValue(path, out var custom) ? custom : LandmarkName(path);
            var clusters = ClusterLandmarkTiles(pts, maxNeighborDist: 92f);
            for (int c = 0; c < clusters.Count; c++)
                result.Add(new Landmark(name, path, clusters[c].Centroid, clusters[c].TileCount));
        }
        return result;
    }

    public static List<(System.Numerics.Vector2 Centroid, int TileCount)> ClusterLandmarkTiles(
        IReadOnlyList<(int X, int Y)> points,
        float maxNeighborDist = 92f)
    {
        var clusters = new List<(System.Numerics.Vector2 Centroid, int TileCount)>();
        if (points.Count == 0)
            return clusters;

        var visited = new bool[points.Count];
        var maxDistSq = maxNeighborDist * maxNeighborDist;
        var queue = new Queue<int>();

        for (int i = 0; i < points.Count; i++)
        {
            if (visited[i]) continue;
            visited[i] = true;
            queue.Enqueue(i);
            double sumX = 0;
            double sumY = 0;
            var count = 0;

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                var p = points[cur];
                sumX += p.X;
                sumY += p.Y;
                count++;

                for (int j = 0; j < points.Count; j++)
                {
                    if (visited[j]) continue;
                    var q = points[j];
                    var dx = (float)(p.X - q.X);
                    var dy = (float)(p.Y - q.Y);
                    if (dx * dx + dy * dy <= maxDistSq)
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }

            clusters.Add((new System.Numerics.Vector2((float)(sumX / count), (float)(sumY / count)), count));
        }
        return clusters;
    }

    private static readonly string[] _interestingKeywords = [
        "Arena", "Boss", "Treasure", "Waypoint", "Encounter", "Ritual",
        "Vault", "Reward", "Checkpoint", "Altar", "Shrine",
        "AreaTransition", "Landmark", "Entrance_", "BossRoom",
        "Medallion", "Sinkhole", "StairsUp", "StairsDown",
        "Market", "Well_", "Blacksmith", "StoryGlyph", "Courtyard",
        "Gallows", "GrandEntrance", "Spire", "Clearing", "Dolmen",
        "Strongbox", "Monolith", "HealingWell",
    ];

    private static bool IsInterestingLandmark(string p)
    {
        if (string.IsNullOrEmpty(p)) return false;
        foreach (var kw in _interestingKeywords)
            if (p.Contains(kw, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly string[] _boringPatterns = [
        "Blank", "forced_blank", "Fill_", "Fill.", "Groundfill",
        "Fields_0", "Fields_st_", "FieldsFence", "Fields_nocrop",
        "Hut_Cv_", "Hut_St_", "Hut_Cc_", "Hut_Intact",
        "Yurt_", "YurtCv_", "YurtCc_", "YurtSt_", "YurtX_",
        "Wall_", "WallHut_", "WallMarket_", "WallScaffold_", "WallInside",
        "OuterWall", "Fence", "Road_", "RoadEdge", "RoadOpen",
        "Slash/St", "Slash/Cc", "Slash/Cv", "Slash/Fill",
        "SlashRockpile", "Slash_Rockpile", "RiverSlash",
        "Rockpile/St", "Rockpile/Cc", "WideRiver",
        "Outer/Fields", "Outer/St_", "Outer/Cv_", "Outer/Cc_",
        "Outer_Burned", "NoCrop/Blank", "Encampment_0",
        "LightController", "EnableRendering", "DisableRendering",
        "ManorFill", "_divider",
    ];

    public static bool IsBoringTilePath(string p) => IsBoringTile(p);

    private static bool IsBoringTile(string p)
    {
        if (string.IsNullOrEmpty(p)) return true;
        foreach (var pat in _boringPatterns)
            if (p.Contains(pat, StringComparison.Ordinal)) return true;
        return false;
    }

    private static string LandmarkName(string path)
    {
        var slash = path.LastIndexOf('/');
        var name = slash >= 0 ? path[(slash + 1)..] : path;
        return name.EndsWith(".tdt", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>All unique tile paths in the area, unfiltered. For discovery / debugging.</summary>
    public IReadOnlyList<TilePathEntry> TilePaths(nint areaInstance)
    {
        if (areaInstance == _tilePathsKey && _tilePaths is not null) return _tilePaths;
        _tilePathsKey = areaInstance;
        _tilePaths = ScanAllTilePaths(areaInstance);
        return _tilePaths;
    }

    private List<TilePathEntry> ScanAllTilePaths(nint areaInstance)
    {
        var result = new List<TilePathEntry>();
        var terrain = areaInstance + Poe2.AreaInstance.TerrainMetadata;
        if (!_reader.TryReadStruct<long>(terrain + Poe2.Terrain.TotalTiles, out var tilesX) || tilesX <= 0) return result;
        var first = Ptr(terrain + Poe2.Terrain.TileDetailsPtr);
        if (!_reader.TryReadStruct<nint>(terrain + Poe2.Terrain.TileDetailsPtr + 8, out var last) || first == 0) return result;
        var count = ((long)last - (long)first) / Poe2.TileStructureSize;
        if (count is <= 0 or > 1_000_000) return result;

        var pathCache = new Dictionary<nint, string?>();
        var sumX = new Dictionary<string, double>();
        var sumY = new Dictionary<string, double>();
        var num = new Dictionary<string, int>();

        for (long i = 0; i < count; i++)
        {
            var tile = first + (nint)(i * Poe2.TileStructureSize);
            var tgtFile = Ptr(tile + Poe2.TileStructure.TgtFilePtr);
            if (tgtFile == 0) continue;
            if (!pathCache.TryGetValue(tgtFile, out var p))
            {
                p = ReadStdWString(tgtFile + Poe2.TgtFileStruct.TgtPath);
                pathCache[tgtFile] = string.IsNullOrEmpty(p) ? null : p;
            }
            if (p is null) continue;

            var gx = (i % tilesX) * Poe2.Terrain.TileGridCells;
            var gy = (i / tilesX) * Poe2.Terrain.TileGridCells;
            sumX[p] = sumX.GetValueOrDefault(p) + gx;
            sumY[p] = sumY.GetValueOrDefault(p) + gy;
            num[p] = num.GetValueOrDefault(p) + 1;
        }

        foreach (var (path, n) in num)
            result.Add(new TilePathEntry(path, new System.Numerics.Vector2((float)(sumX[path] / n), (float)(sumY[path] / n)), n));

        return result;
    }

    /// <summary>Read the packed walkable grid (one nibble per cell, 2 cells/byte) into a flat clearance array.</summary>
    public TerrainData? Terrain(nint areaInstance)
    {
        byte[]? raw = null;
        return TryRefreshTerrain(areaInstance, current: null, ref raw, out var updated) ? updated : null;
    }

    /// <summary>
    /// Reads the live packed <c>GridWalkableData</c> buffer and compares it byte-for-byte against
    /// <paramref name="previousRaw"/>. Returns <c>true</c> with an incremented <see cref="TerrainData.Revision"/>
    /// whenever dynamic doors, caravan gates, or bridges mutate walkability in memory; returns <c>false</c>
    /// without unpacking or invalidating caches when the map is unchanged.
    /// </summary>
    public bool TryRefreshTerrain(
        nint areaInstance,
        TerrainData? current,
        ref byte[]? previousRaw,
        out TerrainData? updated)
    {
        updated = current;
        var terrain = areaInstance + Poe2.AreaInstance.TerrainMetadata;
        var first = Ptr(terrain + Poe2.Terrain.GridWalkableData);
        if (!_reader.TryReadStruct<nint>(terrain + Poe2.Terrain.GridWalkableData + 8, out var last) || last == 0) return false;
        if (!_reader.TryReadStruct<int>(terrain + Poe2.Terrain.BytesPerRow, out var bytesPerRow) || bytesPerRow <= 0 || bytesPerRow > 65536) return false;
        var totalBytes = (long)last - (long)first;
        if (first == 0 || totalBytes <= 0 || totalBytes > 64 * 1024 * 1024) return false;

        var rows = (int)(totalBytes / bytesPerRow);
        var width = bytesPerRow * 2;
        if (rows <= 0 || rows > 65536) return false;

        var raw = new byte[totalBytes];
        if (_reader.TryReadBytes(first, raw) != raw.Length) return false;

        if (current is not null
            && current.Width == width
            && current.Height == rows
            && previousRaw is not null
            && previousRaw.Length == raw.Length
            && raw.AsSpan().SequenceEqual(previousRaw))
        {
            return false;
        }

        var walk = UnpackWalkableNibbles(raw, bytesPerRow, rows);
        previousRaw = raw;
        var nextRev = current is null ? 1 : current.Revision + 1;
        updated = new TerrainData(walk, width, rows, nextRev);
        return true;
    }

    private static byte[] UnpackWalkableNibbles(byte[] raw, int bytesPerRow, int rows)
    {
        var width = bytesPerRow * 2;
        var walk = new byte[width * rows];
        for (var y = 0; y < rows; y++)
        {
            var rowBase = (long)y * bytesPerRow;
            var dstRow = y * width;
            for (var x = 0; x < width; x++)
            {
                var b = raw[rowBase + (x >> 1)];
                var nibble = (x & 1) == 0 ? (b & 0x0F) : (b >> 4);
                // Preserve native PoE2 clearance nibble (0 = wall, 1..5 = distance-to-wall walkability).
                walk[dstRow + x] = (byte)nibble;
            }
        }
        return walk;
    }

    private readonly List<nint> _mapEls = new();
    private readonly HashSet<nint> _everHidden = new();  // elements observed with visible-bit clear
    private readonly HashSet<nint> _everVisible = new(); // elements observed with visible-bit set
    private nint _mapCacheKey = -1;

    /// <summary>
    /// Large-map UI state. The two MapUiElements (DefaultShift=(0,-20)) are discovered once per
    /// area and cached — per frame we only read their flags/shift/zoom (cheap). The element whose
    /// visible bit actually toggles is the "open the map" signal we gate on; the always-on minimap
    /// element stays visible. Until a toggle is observed, "2 of 2 visible" is treated as open.
    /// </summary>
    private MinimapUi _lastMinimap;

    public MinimapUi GameMinimap => _lastMinimap;

    public MapUi ReadMap(nint inGameState, nint areaInstance)
    {
        if (areaInstance != _mapCacheKey || _mapEls.Count == 0)
        {
            _mapCacheKey = areaInstance;
            _mapEls.Clear();
            _everHidden.Clear();
            _everVisible.Clear();
            DiscoverMapElements(inGameState);
        }

        var visibleCount = 0;
        var any = false; MapUi anyUi = default;
        var sawToggler = false; var togglerVisible = false; var haveTogglerUi = false; MapUi togglerUi = default;
        foreach (var el in _mapEls)
        {
            if (!TryReadMapElement(el, out var vis, out var sx, out var sy, out var zoom)) continue;
            if (vis) { _everVisible.Add(el); visibleCount++; } else _everHidden.Add(el);
            if (!any) { any = true; anyUi = new MapUi(vis, sx, sy, zoom); }

            // A genuine toggler has been seen in BOTH states; permanently-on/off elements never qualify.
            if (_everVisible.Contains(el) && _everHidden.Contains(el))
            {
                sawToggler = true;
                if (vis) togglerVisible = true;
                if (vis || !haveTogglerUi) { togglerUi = new MapUi(vis, sx, sy, zoom); haveTogglerUi = true; }
            }
            else if (!_everHidden.Contains(el))
            {
                _lastMinimap = new MinimapUi(true, sx, sy, zoom);
            }
        }
        if (!any) return default;

        if (sawToggler)
            return new MapUi(togglerVisible, togglerUi.ShiftX, togglerUi.ShiftY, togglerUi.Zoom);

        return new MapUi(visibleCount >= 2, anyUi.ShiftX, anyUi.ShiftY, anyUi.Zoom);
    }

    private void DiscoverMapElements(nint inGameState)
    {
        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return;
        var queue = new Queue<nint>(); queue.Enqueue(uiRoot);
        var visited = new HashSet<nint>();
        var body = new byte[Poe2.MapUiElement.Zoom + 8];
        while (queue.Count > 0 && visited.Count < 30000)
        {
            var el = queue.Dequeue();
            if (el == 0 || !visited.Add(el)) continue;

            var first = Ptr(el + Poe2.UiElement.Children);
            if (first != 0 && _reader.TryReadStruct<nint>(el + Poe2.UiElement.Children + 8, out var lastC))
            {
                var n = ((long)lastC - (long)first) / 8;
                if (n is > 0 and <= 8192)
                    for (long k = 0; k < n; k++) queue.Enqueue(Ptr(first + (nint)(k * 8)));
            }

            if (_reader.TryReadBytes(el, body) < body.Length) continue;
            if (BitConverter.ToSingle(body, Poe2.MapUiElement.DefaultShift) != 0f) continue;
            if (BitConverter.ToSingle(body, Poe2.MapUiElement.DefaultShift + 4) != -20f) continue;
            var zoom = BitConverter.ToSingle(body, Poe2.MapUiElement.Zoom);
            if (zoom is <= 0.05f or >= 8f) continue;
            _mapEls.Add(el);
        }
    }

    private bool TryReadMapElement(nint el, out bool visible, out float shiftX, out float shiftY, out float zoom)
    {
        visible = false; shiftX = shiftY = zoom = 0;
        if (!_reader.TryReadStruct<float>(el + Poe2.MapUiElement.DefaultShift + 4, out var dsy) || dsy != -20f) return false;
        _reader.TryReadStruct<float>(el + Poe2.MapUiElement.Shift, out shiftX);
        _reader.TryReadStruct<float>(el + Poe2.MapUiElement.Shift + 4, out shiftY);
        _reader.TryReadStruct<float>(el + Poe2.MapUiElement.Zoom, out zoom);
        visible = IsVisible(el);
        return true;
    }

    /// <summary>Element's own visibility bit (0x0B of Flags). Note: full visibility is hierarchical.</summary>
    public bool IsVisible(nint element)
    {
        if (!_reader.TryReadStruct<uint>(element + Poe2.UiElement.Flags, out var flags)) return false;
        return (flags & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;
    }

    public bool IsNpcDialogReaderCalibrated =>
        Poe2.UiElementTextAndRect.TextStdWString > 0
        && Poe2.UiElementTextAndRect.Width > 0
        && Poe2.UiElementTextAndRect.NpcDialogPanelIndex >= 0;

    public bool IsQuestReaderCalibrated =>
        Poe2.QuestStateOffsets.ServerDataQuestStatesMap > 0
        || (Poe2.UiElementTextAndRect.TextStdWString > 0
            && Poe2.UiElementTextAndRect.QuestTrackerPanelIndex >= 0);

    public NpcDialogInfo ReadNpcDialog(nint inGameState)
    {
        if (!IsNpcDialogReaderCalibrated || inGameState == 0) return NpcDialogInfo.Closed;
        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return NpcDialogInfo.Closed;
        var panel = GetUiChild(uiRoot, Poe2.UiElementTextAndRect.NpcDialogPanelIndex);
        if (panel == 0 || !IsVisible(panel)) return NpcDialogInfo.Closed;

        var nodes = CollectVisibleUiTextNodes(panel, maxNodes: 512, maxDepth: 12);
        string title = "";
        var options = new List<UiNode>(nodes.Count);
        foreach (var node in nodes)
        {
            var elName = ReadUiStdWString(node.Address + Poe2.UiElement.ElementName);
            if (string.Equals(elName, "name_label", StringComparison.OrdinalIgnoreCase) && title.Length == 0)
            {
                title = node.Text;
                continue;
            }
            options.Add(node);
        }
        if (title.Length == 0 && nodes.Count > 0) title = nodes[0].Text;

        var (canvasW, canvasH) = ReadUiCanvasSize(uiRoot);
        return new NpcDialogInfo(true, title, options, canvasW, canvasH);
    }

    private static readonly string[] ResurrectDetectKeywords =
    [
        "Resurrect", "Respawn", "復活", "复活", "在記錄點重生", "在记录点重生", "重生", "記錄點", "记录点",
        "You have died", "你已死亡", "已死亡"
    ];

    private static readonly string[] ResurrectButtonKeywords =
    [
        "Resurrect", "Respawn", "復活", "复活", "重生",
        "Checkpoint", "檢查點", "检查点", "記錄點", "记录点", "復活點", "复活点",
        "Town", "城鎮", "城镇",
        "Hideout", "藏身處", "藏身处"
    ];

    private static readonly string[] DeathBannerKeywords =
    [
        "You have died", "你已死亡", "已死亡", "死亡畫面可見", "死亡画面可见"
    ];

    public ResurrectDialogInfo ReadResurrectDialog(nint inGameState, bool playerIsDead)
    {
        int textOff = Poe2.UiElementTextAndRect.TextStdWString;
        if (!playerIsDead || inGameState == 0 || textOff <= 0)
            return ResurrectDialogInfo.Closed;

        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return ResurrectDialogInfo.Closed;

        var (canvasW, canvasH) = ReadUiCanvasSize(uiRoot);

        int pinnedIdx = Poe2.UiElementTextAndRect.ResurrectPanelIndex;
        if (pinnedIdx >= 0)
        {
            var pinned = GetUiChild(uiRoot, pinnedIdx);
            if (pinned != 0 && IsVisible(pinned)
                && TryExtractResurrectButtons(pinned, out var pinnedButtons, out _))
            {
                return new ResurrectDialogInfo(true, pinnedButtons, canvasW, canvasH);
            }
        }

        var first = Ptr(uiRoot + Poe2.UiElement.Children);
        if (first == 0 || !_reader.TryReadStruct<nint>(uiRoot + Poe2.UiElement.Children + 8, out var last))
            return ResurrectDialogInfo.Closed;

        var count = ((long)last - (long)first) / 8;
        if (count <= 0 || count > 8192)
            return ResurrectDialogInfo.Closed;

        var limit = (int)Math.Min(count, 256);
        for (var i = 0; i < limit; i++)
        {
            var child = Ptr(first + (nint)(i * 8));
            if (child == 0 || !IsVisible(child)) continue;

            var elName = ReadUiStdWString(child + Poe2.UiElement.ElementName);
            if (!string.Equals(elName, "death_screen", StringComparison.OrdinalIgnoreCase)) continue;

            if (TryExtractResurrectButtons(child, out var deathButtons, out _, isDeathScreen: true))
                return new ResurrectDialogInfo(true, deathButtons, canvasW, canvasH);
        }

        ResurrectDialogInfo? bannerFallback = null;
        for (var i = 0; i < limit; i++)
        {
            if (i == pinnedIdx) continue;
            var child = Ptr(first + (nint)(i * 8));
            if (child == 0 || !IsVisible(child)) continue;

            if (TryExtractResurrectButtons(child, out var buttons, out var hasActionButtons))
            {
                var info = new ResurrectDialogInfo(true, buttons, canvasW, canvasH);
                if (hasActionButtons)
                    return info;
                bannerFallback ??= info;
            }
        }

        return bannerFallback ?? ResurrectDialogInfo.Closed;
    }

    private bool TryExtractResurrectButtons(nint panel, out List<UiNode> buttons, out bool hasActionButtons, bool isDeathScreen = false)
    {
        buttons = new List<UiNode>();
        hasActionButtons = false;

        var nodes = CollectVisibleUiTextNodes(panel, maxNodes: 96, maxDepth: 10);
        if (nodes.Count == 0) return false;

        var detected = isDeathScreen;
        if (!detected)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                if (ContainsAnyKeyword(nodes[i].Text, ResurrectDetectKeywords))
                {
                    detected = true;
                    break;
                }
            }
        }
        if (!detected) return false;

        var sizedAction = new List<UiNode>();
        var anyAction = new List<UiNode>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            if (ContainsAnyKeyword(n.Text, DeathBannerKeywords)) continue;
            if (!ContainsAnyKeyword(n.Text, ResurrectButtonKeywords)) continue;

            anyAction.Add(n);
            if (n.Width > 10f && n.Height > 8f)
                sizedAction.Add(n);
        }

        if (sizedAction.Count > 0)
        {
            buttons = sizedAction;
            hasActionButtons = true;
            return true;
        }

        if (anyAction.Count > 0)
        {
            buttons = anyAction;
            hasActionButtons = true;
            return true;
        }

        var nonBanner = new List<UiNode>();
        for (var i = 0; i < nodes.Count; i++)
        {
            if (!ContainsAnyKeyword(nodes[i].Text, DeathBannerKeywords))
                nonBanner.Add(nodes[i]);
        }

        buttons = nonBanner;
        return true;
    }

    private static readonly string[] ModalSkipElementNames =
    [
        "hud", "quest", "chat", "ground_label", "item_label", "death_screen",
        "overlay", "minimap", "buff", "debuff", "status_icons",
        "bottom_icons_layout", "top_layout", "full_description_fixture",
        "icons_layout", "description_fixture",
        "flask", "life", "mana", "skill_bar",
        "tooltip", "cursor", "health", "boss_bar", "monster_bar",
        "inventory", "npcbuywindow", "vendor", "purchase"
    ];

    private static readonly string[] ModalHardDeathExclusions =
    [
        "death_screen", "You have died", "你已死亡", "已死亡"
    ];

    private static readonly string[] ModalSoftDeathExclusions =
    [
        "Resurrect", "Respawn", "復活", "复活", "重生"
    ];

    private static readonly string[] ModalCheckpointKeywords =
    [
        "checkpoint", "记忆点", "記憶點", "記錄點", "记录点", "檢查點", "检查点"
    ];

    private static readonly string[] ModalWaypointKeywords =
    [
        "waypoint", "world_map", "worldmap", "worldscreen", "world_screen", "world_panel",
        "teleport", "travel_to", "atlas", "atlasscreen",
        "傳送點", "传送点", "傳送到", "传送到", "選擇目的地", "选择目的地",
        "世界地圖", "世界地图"
    ];

    private static readonly string[] ModalConfirmKeywords =
    [
        "請問要摧毀", "请问要摧毁", "Would you like to destroy", "destroy this item"
    ];

    private static readonly string[] ModalRespawnConfirmKeywords =
    [
        "你確定要在上一個儲存點復活嗎", "你确定要在上一个储存点复活吗",
        "respawn at the last checkpoint", "區域進度將會重置", "区域进度将会重置"
    ];

    private static readonly string[] ModalQuestRewardKeywords =
    [
        "請選擇一個獎勵", "请选择一个奖励", "Select One Reward", "Select a Reward", "Choose a Reward"
    ];

    private static readonly string[] ModalSanctumFailedKeywords =
    [
        "絲克瑪試煉失敗", "丝克玛试炼失败", "塞赫玛试炼失败", "Trial of the Sekhemas Failed", "Trial Failed"
    ];

    private static readonly string[] ModalSanctumRelicAltarKeywords =
    [
        "聖物祭壇", "圣物祭坛", "Relic Altar"
    ];

    private static readonly string[] ModalSanctumEnterKeywords =
    [
        "Test of Strength", "Test of Will", "Test of Cunning", "Test of Time",
        "力量試煉", "意志試煉", "狡詐試煉", "時間試煉"
    ];

    private static readonly string[] ModalAscendancySelectKeywords =
    [
        "Choose your Ascendancy Class", "選擇你的昇華職業", "选择你的升华职业"
    ];

    /// <summary>
    /// Optional persistent self-learning registry for unfamiliar UI overlays discovered during live scans.
    /// </summary>
    public UiOverlayKnowledgeBase? UiKnowledge { get; set; }

    private static readonly string[] ModalRespawnCheckpointButtonKeywords =
    [
        "在記錄點重生", "在记录点重生", "Respawn at Checkpoint"
    ];

    private static bool IsModalConfirmButtonText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        return t.Equals("確認", StringComparison.OrdinalIgnoreCase)
            || t.Equals("确认", StringComparison.OrdinalIgnoreCase)
            || t.Equals("確定", StringComparison.OrdinalIgnoreCase)
            || t.Equals("确定", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Confirm", StringComparison.OrdinalIgnoreCase)
            || t.Equals("OK", StringComparison.OrdinalIgnoreCase)
            || t.Equals("Accept", StringComparison.OrdinalIgnoreCase);
    }

    private static readonly string[] ModalPauseMenuKeywords =
    [
        "escape_menu", "pause_menu", "options_panel", "settings_window",
        "遊戲已暫停", "游戏已暂停", "Game Paused",
        "繼續遊戲", "继续游戏", "返回角色選擇", "返回角色选择",
        "返回登入畫面", "返回登录界面", "離開遊戲", "离开游戏",
        "Exit to Character Selection", "Exit to Log In", "Exit Path of Exile", "Resume Game"
    ];

    /// <summary>
    /// Pure classifier for Pause/Escape menu overlays embedded inside UiRoot[103] (HUD).
    /// Matches ONLY strict PauseMenu keywords (never Checkpoint/Waypoint/HUD chrome) and
    /// excludes active death screens.
    /// </summary>
    public static ModalOverlayInfo ClassifyHudPauseOverlay(
        IReadOnlyList<string> visibleTexts,
        int rootChildIndex = 103)
    {
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalHardDeathExclusions))
                return ModalOverlayInfo.Closed;
        }

        for (var i = 0; i < visibleTexts.Count; i++)
        {
            var txt = visibleTexts[i];
            if (ContainsAnyKeyword(txt, ModalPauseMenuKeywords))
                return new ModalOverlayInfo(true, txt, "PauseMenu", rootChildIndex);
        }

        return ModalOverlayInfo.Closed;
    }

    /// <summary>
    /// Pure classifier for top-level UiRoot modal panel candidates (Checkpoint travel, Waypoint/WorldMap,
    /// Pause/Escape menu). Checks death-screen exclusions BEFORE checkpoint keywords because PoE2's
    /// death-screen resurrect button also mentions "Checkpoint" / "記錄點".
    /// </summary>
    public static ModalOverlayInfo ClassifyModalOverlayCandidate(
        string elementName,
        IReadOnlyList<string> visibleTexts,
        int rootChildIndex = -1)
    {
        var name = elementName ?? "";
        if (ContainsAnyKeyword(name, ModalHardDeathExclusions))
            return ModalOverlayInfo.Closed;

        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalHardDeathExclusions))
                return ModalOverlayInfo.Closed;
        }

        if (ContainsAnyKeyword(name, ModalSkipElementNames))
            return ModalOverlayInfo.Closed;

        var labelName = name.Length > 0 ? name : (visibleTexts.Count > 0 ? visibleTexts[0] : $"ui_{rootChildIndex}");

        if (ContainsAnyKeyword(name, ModalConfirmKeywords))
            return new ModalOverlayInfo(true, labelName, "ConfirmDialog", rootChildIndex);
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalConfirmKeywords))
                return new ModalOverlayInfo(true, labelName, "ConfirmDialog", rootChildIndex);
        }

        if (ContainsAnyKeyword(name, ModalRespawnConfirmKeywords))
            return new ModalOverlayInfo(true, labelName, "RespawnConfirmDialog", rootChildIndex);
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalRespawnConfirmKeywords))
                return new ModalOverlayInfo(true, labelName, "RespawnConfirmDialog", rootChildIndex);
        }

        if (ContainsAnyKeyword(name, ModalQuestRewardKeywords))
            return new ModalOverlayInfo(true, labelName, "QuestReward", rootChildIndex);
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalQuestRewardKeywords))
                return new ModalOverlayInfo(true, labelName, "QuestReward", rootChildIndex);
        }

        if (rootChildIndex == Poe2.UiElementTextAndRect.SanctumTrialResultPanelIndex
            || ContainsAnyKeyword(name, ModalSanctumFailedKeywords)
            || visibleTexts.Any(t => ContainsAnyKeyword(t, ModalSanctumFailedKeywords)))
            return new ModalOverlayInfo(true, labelName, "SanctumTrialFailed", rootChildIndex);

        if (rootChildIndex == Poe2.UiElementTextAndRect.SanctumRelicAltarPanelIndex
            || ContainsAnyKeyword(name, ModalSanctumRelicAltarKeywords)
            || visibleTexts.Any(t => ContainsAnyKeyword(t, ModalSanctumRelicAltarKeywords)))
            return new ModalOverlayInfo(true, labelName, "SanctumRelicAltar", rootChildIndex);

        if (rootChildIndex == Poe2.UiElementTextAndRect.SanctumEnterPanelIndex
            || ContainsAnyKeyword(name, ModalSanctumEnterKeywords)
            || visibleTexts.Any(t => ContainsAnyKeyword(t, ModalSanctumEnterKeywords)))
            return new ModalOverlayInfo(true, labelName, "SanctumEnterPanel", rootChildIndex);

        if (rootChildIndex == Poe2.UiElementTextAndRect.AscendancySelectPanelIndex
            || ContainsAnyKeyword(name, ModalAscendancySelectKeywords)
            || visibleTexts.Any(t => ContainsAnyKeyword(t, ModalAscendancySelectKeywords)))
            return new ModalOverlayInfo(true, labelName, "AscendancySelectPanel", rootChildIndex);

        if (ContainsAnyKeyword(name, ModalPauseMenuKeywords))
            return new ModalOverlayInfo(true, labelName, "PauseMenu", rootChildIndex);
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalPauseMenuKeywords))
                return new ModalOverlayInfo(true, labelName, "PauseMenu", rootChildIndex);
        }

        if (ContainsAnyKeyword(name, ModalSoftDeathExclusions))
            return ModalOverlayInfo.Closed;
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalSoftDeathExclusions))
                return ModalOverlayInfo.Closed;
        }

        if (ContainsAnyKeyword(name, ModalCheckpointKeywords))
            return new ModalOverlayInfo(true, labelName, "Checkpoint", rootChildIndex);
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalCheckpointKeywords))
                return new ModalOverlayInfo(true, labelName, "Checkpoint", rootChildIndex);
        }

        if (ContainsAnyKeyword(name, ModalWaypointKeywords))
            return new ModalOverlayInfo(true, labelName, "Waypoint", rootChildIndex);
        for (var i = 0; i < visibleTexts.Count; i++)
        {
            if (ContainsAnyKeyword(visibleTexts[i], ModalWaypointKeywords))
                return new ModalOverlayInfo(true, labelName, "Waypoint", rootChildIndex);
        }

        return ModalOverlayInfo.Closed;
    }

    private static readonly System.Text.RegularExpressions.Regex SanctumHonourRegex =
        new(@"(?:Honour|Honor|榮譽|荣誉)[^\d]{0,32}(\d{1,6})\s*/\s*(\d{1,6})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex SanctumWaterRegex =
        new(@"(?:Sacred\s*Water|聖水|圣水)[^\d]{0,24}(\d{1,6})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex SanctumKeyCountRegex =
        new(@"(\d{1,3})\s*(?:x|×)?\s*(Bronze|Silver|Gold|青銅|青铜|白銀|白银|黃金|黄金)\s*(?:Key|Keys|鑰匙|钥匙)?|(Bronze|Silver|Gold|青銅|青铜|白銀|白银|黃金|黄金)\s*(?:Key|Keys|鑰匙|钥匙)[^\d]{0,16}(\d{1,3})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Pure parser for Trial of the Sekhemas HUD (<c>UiRoot[13]</c>) visible text strings.
    /// Supports both live-observed ZH-TW (<c>[Honour|榮譽]：&lt;white&gt;{500/691}</c>) and EN (<c>Honour: 44/727</c>) formats.
    /// </summary>
    public static SanctumHudSnapshot ParseSanctumHudTexts(IReadOnlyList<string>? visibleTexts)
    {
        if (visibleTexts is null || visibleTexts.Count == 0)
            return SanctumHudSnapshot.Empty;

        int honourCur = 0, honourMax = 0;
        bool hasHonour = false;
        int sacredWater = 0;
        bool hasWater = false;
        int bronzeKeys = 0, silverKeys = 0, goldKeys = 0;
        var afflictions = new List<string>();
        var rawTexts = new List<string>(visibleTexts.Count);
        var seenAfflictions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < visibleTexts.Count; i++)
        {
            var raw = visibleTexts[i]?.Trim();
            if (string.IsNullOrEmpty(raw)) continue;
            rawTexts.Add(raw);

            var hm = SanctumHonourRegex.Match(raw);
            if (hm.Success
                && int.TryParse(hm.Groups[1].Value, out var cur)
                && int.TryParse(hm.Groups[2].Value, out var max)
                && max > 0)
            {
                honourCur = cur;
                honourMax = max;
                hasHonour = true;
                continue;
            }

            var wm = SanctumWaterRegex.Match(raw);
            if (wm.Success && int.TryParse(wm.Groups[1].Value, out var water))
            {
                sacredWater = water;
                hasWater = true;
                continue;
            }

            var km = SanctumKeyCountRegex.Match(raw);
            if (km.Success)
            {
                var tier = !string.IsNullOrEmpty(km.Groups[2].Value) ? km.Groups[2].Value : km.Groups[3].Value;
                var cntStr = !string.IsNullOrEmpty(km.Groups[1].Value) ? km.Groups[1].Value : km.Groups[4].Value;
                if (int.TryParse(cntStr, out var cnt))
                {
                    if (tier.StartsWith("Bronze", StringComparison.OrdinalIgnoreCase) || tier.Contains('青'))
                        bronzeKeys = cnt;
                    else if (tier.StartsWith("Silver", StringComparison.OrdinalIgnoreCase) || tier.Contains('銀') || tier.Contains('银'))
                        silverKeys = cnt;
                    else if (tier.StartsWith("Gold", StringComparison.OrdinalIgnoreCase) || tier.Contains('金'))
                        goldKeys = cnt;
                    continue;
                }
            }

            // Skip bare numeric HUD badges (e.g. "125") and collect readable affliction/boon descriptors
            if (raw.Length >= 2 && !raw.All(c => char.IsDigit(c) || c == '/' || c == '%' || c == ' '))
            {
                if (seenAfflictions.Add(raw))
                    afflictions.Add(raw);
            }
        }

        if (!hasHonour && !hasWater && bronzeKeys == 0 && silverKeys == 0 && goldKeys == 0 && afflictions.Count == 0)
            return SanctumHudSnapshot.Empty;

        var pct = hasHonour && honourMax > 0
            ? Math.Round(honourCur * 100.0 / honourMax, 1)
            : 0.0;

        return new SanctumHudSnapshot(
            HasData: hasHonour || hasWater || bronzeKeys > 0 || silverKeys > 0 || goldKeys > 0 || afflictions.Count > 0,
            HonourCur: honourCur,
            HonourMax: honourMax,
            HonourPct: pct,
            SacredWater: sacredWater,
            BronzeKeys: bronzeKeys,
            SilverKeys: silverKeys,
            GoldKeys: goldKeys,
            Afflictions: afflictions,
            RawTexts: rawTexts);
    }

    /// <summary>
    /// Strictly read-only memory reader for the Trial of the Sekhemas HUD (<c>UiRoot[13]</c>).
    /// Exposes live Honour, Sacred Water, Keys, and active Afflictions without any writes or hooks.
    /// </summary>
    public SanctumHudSnapshot ReadSanctumHud(nint inGameState)
    {
        if (inGameState == 0 || Poe2.UiElementTextAndRect.TextStdWString <= 0)
            return SanctumHudSnapshot.Empty;

        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return SanctumHudSnapshot.Empty;

        var rootKids = ReadUiChildPtrs(uiRoot, 64);
        var idx = Poe2.UiElementTextAndRect.SanctumHudPanelIndex;
        if (idx < 0 || idx >= rootKids.Count)
            return SanctumHudSnapshot.Empty;

        var panel = rootKids[idx];
        if (panel == 0 || !IsVisible(panel))
            return SanctumHudSnapshot.Empty;

        var nodes = CollectVisibleUiTextNodes(panel, maxNodes: 64, maxDepth: 7);
        if (nodes.Count == 0)
            return SanctumHudSnapshot.Empty;

        var texts = new string[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
            texts[i] = nodes[i].Text;

        return ParseSanctumHudTexts(texts);
    }

    /// <summary>
    /// Scans visible top-level UiRoot children for blocking non-combat modal overlays (Checkpoint travel,
    /// Waypoint/WorldMap, Pause/Escape menu) so combat can dismiss them via closed-loop Esc instead of
    /// clicking blindly into modal-captured UI.
    /// </summary>
    public ModalOverlayInfo ReadModalOverlay(nint inGameState, string areaCode = "")
    {
        if (inGameState == 0 || Poe2.UiElementTextAndRect.TextStdWString <= 0)
            return ModalOverlayInfo.Closed;

        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return ModalOverlayInfo.Closed;

        var rootKids = ReadUiChildPtrs(uiRoot, 256);
        var count = rootKids.Count;
        if (count == 0) return ModalOverlayInfo.Closed;

        var limit = count;
        var npcIdx = Poe2.UiElementTextAndRect.NpcDialogPanelIndex;
        var questIdx = Poe2.UiElementTextAndRect.QuestTrackerPanelIndex;
        var resIdx = Poe2.UiElementTextAndRect.ResurrectPanelIndex;
        var invIdx = Poe2.UiElementTextAndRect.InventoryPanelIndex;
        var vendorIdx = Poe2.UiElementTextAndRect.NpcBuyWindowIndex;
        var vendorSellIdx = Poe2.UiElementTextAndRect.VendorSellWindowIndex;
        var worldScreenIdx = Poe2.UiElementTextAndRect.WorldScreenPanelIndex;
        var hudIdx = Poe2.UiElementTextAndRect.HudPanelIndex;
        var sanctumHudIdx = Poe2.UiElementTextAndRect.SanctumHudPanelIndex;
        var achievementToastIdx = Poe2.UiElementTextAndRect.AchievementToastPanelIndex;
        var treeIdx = Poe2.UiElementTextAndRect.PassiveTreePanelIndex;
        var skillsIdx = Poe2.UiElementTextAndRect.SkillsPanelIndex;
        var gemSkillIdx = Poe2.UiElementTextAndRect.GemCutSkillPanelIndex;
        var gemSupportIdx = Poe2.UiElementTextAndRect.GemCutSupportPanelIndex;
        var gemSpiritIdx = Poe2.UiElementTextAndRect.GemCutSpiritPanelIndex;

        var canvasW = ReadFiniteFloat(uiRoot + Poe2.UiElementTextAndRect.Width);
        if (canvasW is < 400f or > 12000f) canvasW = 2560f;
        var canvasH = ReadFiniteFloat(uiRoot + Poe2.UiElementTextAndRect.Height);
        if (canvasH is < 200f or > 8000f) canvasH = 1600f;

        var visibleCandidates = new List<(int Idx, nint Child, string Name)>(16);
        ulong visSig = 14695981039346656037UL;
        for (var i = 0; i < limit; i++)
        {
            if (i == 8 || i == 103 || i == hudIdx || i == sanctumHudIdx || i == achievementToastIdx || i == npcIdx || i == questIdx || i == resIdx
                || i == invIdx || i == vendorIdx || i == vendorSellIdx || i == treeIdx || i == skillsIdx
                || i == gemSkillIdx || i == gemSupportIdx || i == gemSpiritIdx)
                continue;

            var child = rootKids[i];
            if (child == 0 || _uiModalSkipElements.Contains(child) || !IsVisible(child)) continue;

            var elName = GetCachedUiElementName(child);
            if (ContainsAnyKeyword(elName, ModalSkipElementNames))
            {
                _uiModalSkipElements.Add(child);
                continue;
            }

            visSig ^= (ulong)child ^ ((ulong)i << 48);
            visSig *= 1099511628211UL;
            visibleCandidates.Add((i, child, elName));
        }

        var nowUtc = DateTime.UtcNow;
        bool skipUnchangedStatic = uiRoot == _cachedModalUiRoot
            && visSig == _cachedModalVisSig
            && (nowUtc - _cachedModalFullAt).TotalMilliseconds < 350.0;

        (int Idx, string Name, List<UiNode> Nodes)? unknownCandidate = null;

        if (!skipUnchangedStatic)
        {
            for (var ci = 0; ci < visibleCandidates.Count; ci++)
            {
                var (i, child, elName) = visibleCandidates[ci];
                var nodes = CollectVisibleUiTextNodes(child, maxNodes: 64, maxDepth: 7);
                if (nodes.Count == 0 && elName.Length == 0 && i != worldScreenIdx)
                    continue;

                var texts = new string[nodes.Count];
                for (var n = 0; n < nodes.Count; n++)
                    texts[n] = nodes[n].Text;

                var candidateName = elName.Length > 0 ? elName : (i == worldScreenIdx ? "WorldScreen" : $"ui_{i}");
                var classified = ClassifyModalOverlayCandidate(candidateName, texts, i);
                if (classified.IsOpen)
                {
                    _cachedModalUiRoot = 0;
                    if (string.Equals(classified.Kind, "PauseMenu", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(classified.Kind, "ConfirmDialog", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(classified.Kind, "RespawnConfirmDialog", StringComparison.OrdinalIgnoreCase))
                    {
                        UiRect? respawnBtn = null;
                        UiRect? confirmBtn = null;
                        for (var n = 0; n < nodes.Count; n++)
                        {
                            if (nodes[n].Width <= 10f || nodes[n].Height <= 8f)
                                continue;
                            if (respawnBtn is null && ContainsAnyKeyword(nodes[n].Text, ModalRespawnCheckpointButtonKeywords))
                                respawnBtn = new UiRect(nodes[n].X, nodes[n].Y, nodes[n].Width, nodes[n].Height);
                            if (confirmBtn is null && IsModalConfirmButtonText(nodes[n].Text))
                                confirmBtn = new UiRect(nodes[n].X, nodes[n].Y, nodes[n].Width, nodes[n].Height);
                        }
                        return classified with { RespawnCheckpointButton = respawnBtn, CanvasHeight = canvasH, ConfirmButton = confirmBtn };
                    }
                    if (string.Equals(classified.Kind, "QuestReward", StringComparison.OrdinalIgnoreCase))
                    {
                        float? centerX = null;
                        float? subHeaderY = null;
                        for (var n = 0; n < nodes.Count; n++)
                        {
                            var t = nodes[n].Text?.Trim() ?? "";
                            if (t.Equals("獎勵", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("奖励", StringComparison.OrdinalIgnoreCase)
                                || t.Equals("Reward", StringComparison.OrdinalIgnoreCase))
                            {
                                if (nodes[n].Width > 100f)
                                    centerX = nodes[n].X + nodes[n].Width * 0.5f;
                            }
                            if (ContainsAnyKeyword(t, ModalQuestRewardKeywords))
                            {
                                centerX ??= nodes[n].X + nodes[n].Width * 0.5f;
                                subHeaderY = nodes[n].Y;
                            }
                        }
                        UiRect? rewardBtn = null;
                        if (centerX.HasValue && subHeaderY.HasValue)
                            rewardBtn = new UiRect(centerX.Value - 48f, subHeaderY.Value + 92f, 96f, 96f);
                        return classified with { CanvasHeight = canvasH, ActionButton = rewardBtn, ActionButtonText = "QuestRewardItem" };
                    }
                    return classified;
                }

                if (unknownCandidate is null && UiKnowledge is not null && i != worldScreenIdx
                    && UiOverlayKnowledgeBase.LooksLikeBlockingModalCandidate(i, candidateName, nodes, canvasW, canvasH))
                {
                    unknownCandidate = (i, candidateName, nodes);
                }
            }
        }

        if (hudIdx >= 0 && hudIdx < count)
        {
            var hudChild = rootKids[hudIdx];
            var hudPause = ReadHudPauseOverlay(hudChild, hudIdx, canvasH);
            if (hudPause.IsOpen)
            {
                _cachedModalUiRoot = 0;
                return hudPause;
            }
        }

        if (unknownCandidate is { } unk && UiKnowledge is not null)
        {
            var match = UiKnowledge.ObserveAndMatch(unk.Idx, unk.Name, unk.Nodes, canvasW, canvasH, areaCode);
            if (match.ShouldEmitModal)
            {
                _cachedModalUiRoot = 0;
                return new ModalOverlayInfo(
                    IsOpen: true,
                    PanelName: unk.Name,
                    Kind: match.LearnedAction == UiOverlayActionKind.Unknown ? "UnknownModal" : "LearnedModal",
                    RootChildIndex: unk.Idx,
                    CanvasHeight: canvasH,
                    SignatureKey: match.SignatureKey,
                    LearnedAction: match.LearnedAction,
                    DetectedButtons: match.DetectedButtons,
                    ActionButton: match.ResolvedActionButton,
                    ActionButtonText: match.ResolvedActionButtonText);
            }
        }

        if (!skipUnchangedStatic)
        {
            _cachedModalUiRoot = uiRoot;
            _cachedModalVisSig = visSig;
            _cachedModalFullAt = nowUtc;
        }
        return ModalOverlayInfo.Closed;
    }

    private ModalOverlayInfo ReadHudPauseOverlay(nint hudChild, int rootChildIndex, float canvasH = 1600f)
    {
        if (hudChild == 0 || !IsVisible(hudChild))
            return ModalOverlayInfo.Closed;

        int textOff = Poe2.UiElementTextAndRect.TextStdWString;
        if (textOff <= 0)
            return ModalOverlayInfo.Closed;

        var directKids = ReadUiChildPtrs(hudChild, 64);
        ulong visMask = 14695981039346656037UL ^ (ulong)directKids.Count;
        for (int i = 0; i < directKids.Count; i++)
        {
            if (IsVisible(directKids[i]))
            {
                visMask ^= (ulong)directKids[i] ^ ((ulong)i << 48);
                visMask *= 1099511628211UL;
            }
        }
        var nowUtc = DateTime.UtcNow;
        if (hudChild == _cachedHudPauseRoot
            && visMask == _cachedHudPauseVisSig
            && !_cachedHudPauseResult.IsOpen
            && (nowUtc - _cachedHudPauseAt).TotalMilliseconds < 500.0)
        {
            return _cachedHudPauseResult;
        }

        var texts = new List<string>(64);
        UiRect? respawnBtn = null;
        UiRect? confirmBtn = null;
        var queue = new Queue<(nint Addr, int Depth, float ParentAbsX, float ParentAbsY)>();
        var visited = new HashSet<nint>();
        queue.Enqueue((hudChild, 0, 0f, 0f));

        const int maxVisited = 1536;
        const int maxDepth = 7;
        Span<byte> elBuf = stackalloc byte[0x380];

        while (queue.Count > 0 && visited.Count < maxVisited)
        {
            var (el, depth, parentAbsX, parentAbsY) = queue.Dequeue();
            if (el == 0 || !visited.Add(el))
                continue;
            if (_reader.TryReadBytes(el, elBuf) < elBuf.Length)
                continue;
            if ((BitConverter.ToUInt32(elBuf.Slice(Poe2.UiElement.Flags, 4)) & (1u << Poe2.UiElement.FlagVisibleBit)) == 0)
                continue;

            var px = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.PosX, 4));
            var py = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.PosY, 4));
            var absX = parentAbsX + (float.IsFinite(px) ? px : 0f);
            var absY = parentAbsY + (float.IsFinite(py) ? py : 0f);

            var text = DecodeStdWStringFromSpan(elBuf, textOff).Trim();
            if (text.Length > 0)
            {
                texts.Add(text);
                var w = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.Width, 4));
                var h = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.Height, 4));
                if (float.IsFinite(w) && float.IsFinite(h) && w > 10f && h > 8f)
                {
                    if (respawnBtn is null && ContainsAnyKeyword(text, ModalRespawnCheckpointButtonKeywords))
                        respawnBtn = new UiRect(absX, absY, w, h);
                    if (confirmBtn is null && IsModalConfirmButtonText(text))
                        confirmBtn = new UiRect(absX, absY, w, h);
                }
            }

            if (depth is >= 1 and <= 2)
            {
                var elName = DecodeStdWStringFromSpan(elBuf, Poe2.UiElement.ElementName).Trim();
                if (elName.Length > 0 && ContainsAnyKeyword(elName, ModalPauseMenuKeywords))
                    texts.Add(elName);
            }

            if (depth >= maxDepth)
                continue;

            var cFirst = (nint)BitConverter.ToInt64(elBuf.Slice(Poe2.UiElement.Children, 8));
            var cLast = (nint)BitConverter.ToInt64(elBuf.Slice(Poe2.UiElement.Children + 8, 8));
            var kids = ReadUiChildPtrsFromBounds(cFirst, cLast, 256);
            for (int k = 0; k < kids.Count; k++)
                queue.Enqueue((kids[k], depth + 1, absX, absY));
        }

        var result = texts.Count == 0
            ? ModalOverlayInfo.Closed
            : ClassifyHudPauseOverlay(texts, rootChildIndex);
        if (result.IsOpen)
            result = result with { RespawnCheckpointButton = respawnBtn, CanvasHeight = canvasH, ConfirmButton = confirmBtn };

        _cachedHudPauseRoot = hudChild;
        _cachedHudPauseVisSig = visMask;
        _cachedHudPauseAt = nowUtc;
        _cachedHudPauseResult = result;
        return result;
    }

    /// <summary>
    /// Reads visible ground item / chest / interactable labels from UiRoot[8]
    /// (verified live on PoE2 1.0.0c: element name at +0x98, localized display text at +0x358,
    /// parent-relative position at +0x100/+0x104, size at +0x270/+0x274 on 1600p virtual canvas).
    /// </summary>
    public IReadOnlyList<GroundLabelInfo> ReadGroundLabels(nint inGameState, int maxLabels = 96)
    {
        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return Array.Empty<GroundLabelInfo>();

        var first = Ptr(uiRoot + Poe2.UiElement.Children);
        var last = Ptr(uiRoot + Poe2.UiElement.Children + 8);
        if (first == 0 || last <= first) return Array.Empty<GroundLabelInfo>();

        var count = (long)(last - first) / 8;
        if (count <= 8 || count > 256) return Array.Empty<GroundLabelInfo>();

        var canvasH = 1600f;
        if (_reader.TryReadStruct<float>(uiRoot + Poe2.UiElementTextAndRect.Height, out var rh) && rh is >= 400f and <= 8192f)
            canvasH = rh;

        var labelRoot = Ptr(first + 8 * 8);
        if (labelRoot == 0 || !IsVisible(labelRoot)) return Array.Empty<GroundLabelInfo>();

        var results = new List<GroundLabelInfo>();
        var queue = new Queue<(nint Addr, int Depth, float AbsX, float AbsY)>();
        var visited = new HashSet<nint>();
        queue.Enqueue((labelRoot, 0, 0f, 0f));
        visited.Add(labelRoot);

        Span<byte> elBuf = stackalloc byte[0x380];
        while (queue.Count > 0 && visited.Count <= 600 && results.Count < maxLabels)
        {
            var (el, depth, parentX, parentY) = queue.Dequeue();
            if (_reader.TryReadBytes(el, elBuf) < elBuf.Length) continue;
            if ((BitConverter.ToUInt32(elBuf.Slice(Poe2.UiElement.Flags, 4)) & (1u << Poe2.UiElement.FlagVisibleBit)) == 0)
                continue;

            var rx = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.PosX, 4));
            var ry = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.PosY, 4));
            var absX = parentX + (float.IsFinite(rx) ? rx : 0f);
            var absY = parentY + (float.IsFinite(ry) ? ry : 0f);

            var rw = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.Width, 4));
            var rhh = BitConverter.ToSingle(elBuf.Slice(Poe2.UiElementTextAndRect.Height, 4));
            var w = float.IsFinite(rw) ? rw : 0f;
            var h = float.IsFinite(rhh) ? rhh : 0f;

            if (depth >= 2 && w >= 12f && h >= 10f)
            {
                var meta = DecodeStdWStringFromSpan(elBuf, Poe2.UiElement.ElementName);
                var text = DecodeStdWStringFromSpan(elBuf, Poe2.UiElementTextAndRect.TextStdWString);
                if ((!string.IsNullOrWhiteSpace(text) || meta.Contains("/Items/", StringComparison.OrdinalIgnoreCase) || meta.Contains("WorldItem", StringComparison.OrdinalIgnoreCase))
                    && !string.Equals(text, "Noto Sans CJK TC", StringComparison.Ordinal)
                    && !string.Equals(text, "Fontin", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new GroundLabelInfo(el, meta, text, absX, absY, w, h, canvasH));
                }
            }

            if (depth >= 7) continue;
            var cf = (nint)BitConverter.ToInt64(elBuf.Slice(Poe2.UiElement.Children, 8));
            var cl = (nint)BitConverter.ToInt64(elBuf.Slice(Poe2.UiElement.Children + 8, 8));
            var kids = ReadUiChildPtrsFromBounds(cf, cl, 128);
            for (var i = 0; i < kids.Count; i++)
            {
                if (visited.Add(kids[i]))
                    queue.Enqueue((kids[i], depth + 1, absX, absY));
            }
        }

        return results;
    }

    private static readonly string[] PassivePointsLabelKeywords =
    [
        "天賦點數", "天赋点数", "可用天賦", "可用天赋", "Passive Skill Points", "Skill Points"
    ];

    private static readonly string[] PassivePointsExcludeKeywords =
    [
        "昇華", "升华", "Ascendancy", "重置", "Reset", "武器", "Weapon"
    ];

    private static readonly string[] PassiveApplyKeywords =
    [
        "套用", "應用", "应用", "確認", "确认", "Apply", "Confirm"
    ];

    private static readonly string[] PassiveApplyExcludeKeywords =
    [
        "重置", "Reset", "取消", "Cancel"
    ];

    /// <summary>
    /// Reads live PoE2 progression UI state (HUD <c>UiRoot[103] -> available_points_button/num_points</c>,
    /// Passive Skill Tree panel <c>UiRoot[25]</c> + <c>top_points_layout</c> + 2D viewport canvas <c>UiRoot[25].2</c>,
    /// Skills panel <c>UiRoot[50/51]</c>, Gemcutting panel <c>UiRoot[57/59]</c>) in read-only fashion.
    /// </summary>
    public ProgressionUiInfo ReadProgressionUi(nint inGameState)
    {
        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return ProgressionUiInfo.Empty;

        var first = Ptr(uiRoot + Poe2.UiElement.Children);
        var last = Ptr(uiRoot + Poe2.UiElement.Children + 8);
        if (first == 0 || last <= first) return ProgressionUiInfo.Empty;

        var count = (long)(last - first) / 8;
        if (count <= 0 || count > 256) return ProgressionUiInfo.Empty;

        var canvasH = 1600f;
        if (_reader.TryReadStruct<float>(uiRoot + Poe2.UiElementTextAndRect.Height, out var rh) && rh is >= 400f and <= 8192f)
            canvasH = rh;

        bool passiveTreeOpen = false;
        int treeUnspentPoints = 0;
        int hudUnspentPoints = 0;
        int unconfirmed = 0;
        UiNode? applyBtn = null;
        bool skillsOpen = false;
        bool gemCutOpen = false;
        bool hasUnspentHud = false;
        UiNode? passiveHudBtn = null;
        PassiveTreeViewportInfo? viewportInfo = null;

        var nowUtc = DateTime.UtcNow;
        if (count > Poe2.UiElementTextAndRect.PassiveTreePanelIndex)
        {
            var treeEl = Ptr(first + Poe2.UiElementTextAndRect.PassiveTreePanelIndex * 8);
            if (treeEl != 0)
            {
                passiveTreeOpen = IsVisible(treeEl);
                if (passiveTreeOpen || treeEl != _cachedClosedTreeEl || (nowUtc - _cachedClosedTreeAt).TotalMilliseconds >= 1500.0)
                {
                    var nodes = CollectUiTextNodesIncludingHidden(treeEl, maxNodes: 160, maxDepth: 6, maxVisit: 600);
                    for (int i = 0; i < nodes.Count; i++)
                    {
                        var n = nodes[i];
                        if (ContainsAnyKeyword(n.Text, PassivePointsLabelKeywords)
                            && !ContainsAnyKeyword(n.Text, PassivePointsExcludeKeywords))
                        {
                            if (TryExtractFirstInt(n.Text, out var parsed))
                                treeUnspentPoints = Math.Max(treeUnspentPoints, parsed);
                            else if (i + 1 < nodes.Count && TryExtractFirstInt(nodes[i + 1].Text, out var nextParsed))
                                treeUnspentPoints = Math.Max(treeUnspentPoints, nextParsed);
                        }
                        else if (n.Text.Contains("未確認", StringComparison.Ordinal)
                                 || n.Text.Contains("未确认", StringComparison.Ordinal)
                                 || n.Text.Contains("unconfirmed", StringComparison.OrdinalIgnoreCase))
                        {
                            if (TryExtractFirstInt(n.Text, out var unc))
                                unconfirmed = unc;
                        }
                        else if (passiveTreeOpen
                                 && applyBtn is null
                                 && n.Visible
                                 && n.Width > 30f
                                 && n.Height > 16f
                                 && ContainsAnyKeyword(n.Text, PassiveApplyKeywords)
                                 && !ContainsAnyKeyword(n.Text, PassiveApplyExcludeKeywords))
                        {
                            applyBtn = n;
                        }
                    }

                    if (!passiveTreeOpen)
                    {
                        _cachedClosedTreeEl = treeEl;
                        _cachedClosedTreePoints = treeUnspentPoints;
                        _cachedClosedTreeAt = nowUtc;
                    }
                }
                else
                {
                    treeUnspentPoints = _cachedClosedTreePoints;
                }

                if (passiveTreeOpen)
                    viewportInfo = ReadPassiveTreeViewport(treeEl, true);
            }
        }

        nint skillsPanelEl = 0;
        if (count > Poe2.UiElementTextAndRect.SkillsPanelIndex)
        {
            skillsPanelEl = Ptr(first + Poe2.UiElementTextAndRect.SkillsPanelIndex * 8);
            skillsOpen = skillsPanelEl != 0 && IsVisible(skillsPanelEl);
        }
        if (!skillsOpen && count > 51)
        {
            var sk51 = Ptr(first + 51 * 8);
            skillsOpen = sk51 != 0 && IsVisible(sk51);
        }

        nint hudEl = 0;
        if (count > Poe2.UiElementTextAndRect.HudPanelIndex)
        {
            hudEl = Ptr(first + Poe2.UiElementTextAndRect.HudPanelIndex * 8);
            if (hudEl != 0 && IsVisible(hudEl))
            {
                if (hudEl != _cachedHudRoot)
                {
                    _cachedHudRoot = hudEl;
                    _cachedHudAvailPtsBtn = 0;
                    _cachedHudPassiveBtn = 0;
                    _cachedHudPortalBtn = 0;
                    _cachedHudSpiritTextEl = 0;
                    _cachedHudBtnScanAt = DateTime.MinValue;
                    _cachedHudPortalScanAt = DateTime.MinValue;
                }

                bool resolvedFromCache = false;
                if (_cachedHudAvailPtsBtn != 0 && IsVisible(_cachedHudAvailPtsBtn))
                {
                    hasUnspentHud = true;
                    passiveHudBtn = _cachedHudAvailPtsNode;
                    if (TryReadChildNumPoints(_cachedHudAvailPtsBtn, out var availPts))
                        hudUnspentPoints = Math.Max(hudUnspentPoints, availPts);
                    resolvedFromCache = true;
                }
                else if (_cachedHudPassiveBtn != 0 && IsVisible(_cachedHudPassiveBtn)
                    && TryReadChildNumPoints(_cachedHudPassiveBtn, out var menuPts) && menuPts > 0)
                {
                    hasUnspentHud = true;
                    passiveHudBtn = _cachedHudPassiveNode;
                    hudUnspentPoints = Math.Max(hudUnspentPoints, menuPts);
                    resolvedFromCache = true;
                }

                if (!resolvedFromCache && (nowUtc - _cachedHudBtnScanAt).TotalMilliseconds >= 750.0)
                {
                    _cachedHudBtnScanAt = nowUtc;
                    if (TryFindVisibleElementByName(hudEl, "available_points_button", maxDepth: 5, maxVisit: 600, out var availBtn))
                    {
                        _cachedHudAvailPtsBtn = availBtn.Address;
                        _cachedHudAvailPtsNode = availBtn;
                        hasUnspentHud = true;
                        passiveHudBtn = availBtn;
                        if (TryReadChildNumPoints(availBtn.Address, out var availPts))
                            hudUnspentPoints = Math.Max(hudUnspentPoints, availPts);
                    }
                    else if (TryFindVisibleElementByName(hudEl, "passiveButton", maxDepth: 6, maxVisit: 600, out var menuBtn))
                    {
                        _cachedHudPassiveBtn = menuBtn.Address;
                        _cachedHudPassiveNode = menuBtn;
                        if (TryReadChildNumPoints(menuBtn.Address, out var menuPts) && menuPts > 0)
                        {
                            hasUnspentHud = true;
                            passiveHudBtn = menuBtn;
                            hudUnspentPoints = Math.Max(hudUnspentPoints, menuPts);
                        }
                    }
                }
            }
        }

        var skillsPanelUi = ReadSkillsPanelUi(skillsPanelEl, hudEl, canvasH);
        var gemCuttingUi = ReadGemCuttingUi(first, count, canvasH);
        gemCutOpen = gemCuttingUi.IsOpen;
        var pickerLiveVisible = _cachedSkillsListEl != 0 && IsVisible(_cachedSkillsListEl);
        if (skillsOpen || gemCutOpen || _cachedSkillBar.IsPickerOpen || pickerLiveVisible || _cachedSkillBar.Slots.Count == 0 || (nowUtc - _cachedSkillBarAt).TotalMilliseconds >= 500.0)
        {
            _cachedSkillBar = ReadSkillBarUi(hudEl, canvasH);
            _cachedSkillBarAt = nowUtc;
        }
        var skillBarUi = _cachedSkillBar;

        var unspentPoints = Math.Max(treeUnspentPoints, hudUnspentPoints);
        return new ProgressionUiInfo(
            HasUnspentPassiveIndicator: hasUnspentHud || unspentPoints > 0,
            IsPassiveTreeOpen: passiveTreeOpen,
            UnspentPassivePoints: unspentPoints,
            UnconfirmedPassiveChanges: unconfirmed,
            IsSkillsPanelOpen: skillsOpen,
            IsGemCutPanelOpen: gemCutOpen,
            PassiveApplyButton: applyBtn,
            PassiveHudButton: passiveHudBtn,
            CanvasHeight: canvasH,
            PassiveViewport: viewportInfo,
            SkillsPanel: skillsPanelUi,
            SkillBar: skillBarUi,
            GemCutting: gemCuttingUi);
    }

    private string ReadUiImagePath(nint el)
    {
        if (el == 0) return "";
        if (!_reader.TryReadStruct<nint>(el + Poe2.UiElementTextAndRect.UiImageIconHolderOff, out var pHolder)
            || pHolder < 0x10000 || pHolder > 0x7FFFFFFFFFFF)
            return "";
        if (!_reader.TryReadStruct<nint>(pHolder + Poe2.UiElementTextAndRect.UiImagePathPtrOff, out var strPtr)
            || strPtr < 0x10000 || strPtr > 0x7FFFFFFFFFFF)
            return "";
        var path = _reader.ReadStringUtf16(strPtr, 120);
        if (string.IsNullOrEmpty(path)) return "";
        var pipe = path.IndexOf('|');
        return pipe > 0 ? path[..pipe] : path;
    }

    private UiRect ReadUiElementRect(nint el, float parentAbsX, float parentAbsY)
    {
        var px = ReadFiniteFloat(el + Poe2.UiElementTextAndRect.PosX);
        var py = ReadFiniteFloat(el + Poe2.UiElementTextAndRect.PosY);
        var w = ReadFiniteFloat(el + Poe2.UiElementTextAndRect.Width);
        var h = ReadFiniteFloat(el + Poe2.UiElementTextAndRect.Height);
        return new UiRect(parentAbsX + px, parentAbsY + py, w, h);
    }

    private (int Available, int Max) ReadHudSpiritCounter(nint hudEl)
    {
        if (hudEl == 0) return (0, 0);
        if (hudEl == _cachedHudRoot && _cachedHudSpiritTextEl != 0)
        {
            var cachedTxt = ReadUiStdWString(_cachedHudSpiritTextEl + Poe2.UiElementTextAndRect.TextStdWString);
            if (TryParseSlashPair(cachedTxt, out var ca, out var cm))
                return (ca, cm);
            _cachedHudSpiritTextEl = 0;
        }
        var hudKids = ReadUiChildPtrs(hudEl, 16);
        if (hudKids.Count <= 5) return (0, 0);
        var c5 = hudKids[5];
        var c50 = ReadUiChildPtrs(c5, 4);
        if (c50.Count == 0) return (0, 0);
        var c500 = ReadUiChildPtrs(c50[0], 4);
        if (c500.Count == 0) return (0, 0);
        var meters = ReadUiChildPtrs(c500[0], 12);
        for (int i = 0; i < meters.Count; i++)
        {
            var pair = ReadUiChildPtrs(meters[i], 4);
            if (pair.Count < 2) continue;
            var label = ReadUiStdWString(pair[0] + Poe2.UiElementTextAndRect.TextStdWString);
            if (!label.Contains("精魂", StringComparison.Ordinal)
                && !label.Contains("Spirit", StringComparison.OrdinalIgnoreCase))
                continue;
            var valTxt = ReadUiStdWString(pair[1] + Poe2.UiElementTextAndRect.TextStdWString);
            if (TryParseSlashPair(valTxt, out var avail, out var max))
            {
                if (hudEl == _cachedHudRoot)
                    _cachedHudSpiritTextEl = pair[1];
                return (avail, max);
            }
        }
        if (meters.Count > 5)
        {
            var pair = ReadUiChildPtrs(meters[5], 4);
            if (pair.Count >= 2
                && TryParseSlashPair(ReadUiStdWString(pair[1] + Poe2.UiElementTextAndRect.TextStdWString), out var avail, out var max))
            {
                if (hudEl == _cachedHudRoot)
                    _cachedHudSpiritTextEl = pair[1];
                return (avail, max);
            }
        }
        return (0, 0);
    }

    private static bool TryParseSlashPair(string text, out int first, out int second)
    {
        first = 0;
        second = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var slash = text.IndexOf('/');
        if (slash <= 0 || slash >= text.Length - 1) return false;
        var left = new string(text[..slash].Where(char.IsDigit).ToArray());
        var right = new string(text[(slash + 1)..].Where(char.IsDigit).ToArray());
        return int.TryParse(left, out first) && int.TryParse(right, out second);
    }

    private static void ParseSupportCapacityText(
        string text,
        out int strUsed, out int strMax,
        out int dexUsed, out int dexMax,
        out int intUsed, out int intMax)
    {
        strUsed = strMax = dexUsed = dexMax = intUsed = intMax = 0;
        if (string.IsNullOrWhiteSpace(text)) return;

        // Example: "輔助寶石容量：\n<valuedefault>{力量} <bracketvalues>{(0/1)}、<valuedefault>{敏捷} <bracketvalues>{(0/1)}、<valuedefault>{智慧} <bracketvalues>{(0/7)}"
        var matches = System.Text.RegularExpressions.Regex.Matches(text, @"\((\d+)\s*/\s*(\d+)\)");
        if (matches.Count >= 3)
        {
            int.TryParse(matches[0].Groups[1].Value, out strUsed);
            int.TryParse(matches[0].Groups[2].Value, out strMax);
            int.TryParse(matches[1].Groups[1].Value, out dexUsed);
            int.TryParse(matches[1].Groups[2].Value, out dexMax);
            int.TryParse(matches[2].Groups[1].Value, out intUsed);
            int.TryParse(matches[2].Groups[2].Value, out intMax);
        }
    }

    /// <summary>
    /// Reads live PoE2 Skills panel (<c>UiRoot[50]</c>) rows, support sockets, minion spirit +/- buttons,
    /// empty skill gem slots, support attribute capacity, and live Spirit counter (<c>UiRoot[103].5.0.0.5.1</c>).
    /// </summary>
    private SkillsPanelUiInfo ReadSkillsPanelUi(nint skillsEl, nint hudEl, float canvasH)
    {
        var (spiritAvail, spiritMax) = ReadHudSpiritCounter(hudEl);
        if (skillsEl == 0)
            return new SkillsPanelUiInfo(false, spiritAvail, spiritMax, 0, 0, 0, 0, 0, 0, Array.Empty<SkillPanelRowInfo>(), Array.Empty<UiRect>(), canvasH);

        var isOpen = IsVisible(skillsEl);
        var sx = ReadFiniteFloat(skillsEl + Poe2.UiElementTextAndRect.PosX);
        var sy = ReadFiniteFloat(skillsEl + Poe2.UiElementTextAndRect.PosY);
        var k50 = ReadUiChildPtrs(skillsEl, 12);
        if (k50.Count <= 2)
            return new SkillsPanelUiInfo(isOpen, spiritAvail, spiritMax, 0, 0, 0, 0, 0, 0, Array.Empty<SkillPanelRowInfo>(), Array.Empty<UiRect>(), canvasH);

        var c2 = k50[2];
        var c2x = sx + ReadFiniteFloat(c2 + Poe2.UiElementTextAndRect.PosX);
        var c2y = sy + ReadFiniteFloat(c2 + Poe2.UiElementTextAndRect.PosY);
        var k2 = ReadUiChildPtrs(c2, 8);
        if (k2.Count == 0)
            return new SkillsPanelUiInfo(isOpen, spiritAvail, spiritMax, 0, 0, 0, 0, 0, 0, Array.Empty<SkillPanelRowInfo>(), Array.Empty<UiRect>(), canvasH);

        var c20 = k2[0];
        var c20x = c2x + ReadFiniteFloat(c20 + Poe2.UiElementTextAndRect.PosX);
        var c20y = c2y + ReadFiniteFloat(c20 + Poe2.UiElementTextAndRect.PosY);
        var k20 = ReadUiChildPtrs(c20, 8);

        int strU = 0, strM = 0, dexU = 0, dexM = 0, intU = 0, intM = 0;
        if (k20.Count > 0)
        {
            var capTxt = ReadUiStdWString(k20[0] + Poe2.UiElementTextAndRect.TextStdWString);
            ParseSupportCapacityText(capTxt, out strU, out strM, out dexU, out dexM, out intU, out intM);
        }

        var rows = new List<SkillPanelRowInfo>();
        var emptySlots = new List<UiRect>();
        UiRect? scrollbarTrackRect = null;
        UiRect? scrollbarThumbRect = null;

        if (k20.Count > 1)
        {
            var c201 = k20[1];
            var c201x = c20x + ReadFiniteFloat(c201 + Poe2.UiElementTextAndRect.PosX);
            var c201y = c20y + ReadFiniteFloat(c201 + Poe2.UiElementTextAndRect.PosY);
            var scrollOffsetY = ReadFiniteFloat(c201 + Poe2.UiElementTextAndRect.ScrollOffsetY);
            if (scrollOffsetY > 0f || scrollOffsetY < -20000f)
                scrollOffsetY = 0f;
            var k201 = ReadUiChildPtrs(c201, 6);
            if (k201.Count > 2 && IsVisible(k201[2]))
            {
                var tr = ReadUiElementRect(k201[2], c201x, c201y);
                if (tr.IsValid)
                {
                    scrollbarTrackRect = tr;
                    var tKids = ReadUiChildPtrs(k201[2], 4);
                    if (tKids.Count > 0 && IsVisible(tKids[0]))
                    {
                        var th = ReadUiElementRect(tKids[0], tr.AbsX, tr.AbsY);
                        if (th.IsValid)
                            scrollbarThumbRect = th;
                    }
                }
            }
            if (k201.Count > 1)
            {
                var c2011 = k201[1];
                var c2011x = c201x + ReadFiniteFloat(c2011 + Poe2.UiElementTextAndRect.PosX);
                var c2011y = c201y + scrollOffsetY + ReadFiniteFloat(c2011 + Poe2.UiElementTextAndRect.PosY);
                var k2011 = ReadUiChildPtrs(c2011, 4);
                if (k2011.Count > 0)
                {
                    var rowContainer = k2011[0];
                    var rcx = c2011x + ReadFiniteFloat(rowContainer + Poe2.UiElementTextAndRect.PosX);
                    var rcy = c2011y + ReadFiniteFloat(rowContainer + Poe2.UiElementTextAndRect.PosY);
                    var allRows = ReadUiChildPtrs(rowContainer, 200);

                    for (int ri = 0; ri < allRows.Count; ri++)
                    {
                        var rEl = allRows[ri];
                        if (!IsVisible(rEl)) continue;

                        var rRect = ReadUiElementRect(rEl, rcx, rcy);
                        var rKids = ReadUiChildPtrs(rEl, 10);
                        if (rKids.Count < 2) continue;

                        var headerEl = rKids[0];
                        var hx = rRect.AbsX + ReadFiniteFloat(headerEl + Poe2.UiElementTextAndRect.PosX);
                        var hy = rRect.AbsY + ReadFiniteFloat(headerEl + Poe2.UiElementTextAndRect.PosY);
                        var hKids = ReadUiChildPtrs(headerEl, 12);

                        var title = hKids.Count > 5 && IsVisible(hKids[5])
                            ? ReadUiStdWString(hKids[5] + Poe2.UiElementTextAndRect.TextStdWString).Trim()
                            : "";

                        var mainSocketEl = rKids[1];
                        var mainSocketRect = ReadUiElementRect(mainSocketEl, rRect.AbsX, rRect.AbsY);

                        if (string.IsNullOrEmpty(title))
                        {
                            // Empty skill gem row (row.0.5 hidden, row.1 visible, row.1.5 has 1 child instead of 2)
                            if (IsVisible(mainSocketEl) && mainSocketRect.IsValid)
                                emptySlots.Add(mainSocketRect);
                            continue;
                        }

                        var gemLevel = 1;
                        if (hKids.Count > 7)
                        {
                            var lvTxt = ReadUiStdWString(hKids[7] + Poe2.UiElementTextAndRect.TextStdWString);
                            if (TryExtractFirstInt(lvTxt, out var parsedLv) && parsedLv >= 1)
                                gemLevel = parsedLv;
                        }

                        // Optional command sub-skill (e.g. Skeletal Sniper -> "號令：毒氣箭矢") at row.0.1.0.1
                        var subSkillTitle = "";
                        if (hKids.Count > 1)
                        {
                            var subWrap = ReadUiChildPtrs(hKids[1], 4);
                            if (subWrap.Count > 0)
                            {
                                var subFields = ReadUiChildPtrs(subWrap[0], 4);
                                if (subFields.Count > 1 && IsVisible(subFields[1]))
                                    subSkillTitle = ReadUiStdWString(subFields[1] + Poe2.UiElementTextAndRect.TextStdWString).Trim();
                            }
                        }

                        // Weapon/item granted skills have row.1.3 ("collapsed") visible and no row.1.5 item container
                        var mainKids = ReadUiChildPtrs(mainSocketEl, 8);
                        var isItemGranted = mainKids.Count < 6 || (mainKids.Count > 3 && IsVisible(mainKids[3]));

                        bool isMinionRow = false;
                        int minionCount = 0;
                        UiRect? plusRect = null;
                        UiRect? minusRect = null;
                        if (hKids.Count > 9 && IsVisible(hKids[9]))
                        {
                            var barEl = hKids[9];
                            var bx = hx + ReadFiniteFloat(barEl + Poe2.UiElementTextAndRect.PosX);
                            var by = hy + ReadFiniteFloat(barEl + Poe2.UiElementTextAndRect.PosY);
                            var bKids = ReadUiChildPtrs(barEl, 8);
                            if (bKids.Count > 4 && (IsVisible(bKids[3]) || IsVisible(bKids[4])))
                            {
                                isMinionRow = true;
                                var r3 = IsVisible(bKids[3]) ? ReadUiElementRect(bKids[3], bx, by) : default;
                                var r4 = IsVisible(bKids[4]) ? ReadUiElementRect(bKids[4], bx, by) : default;
                                if (r3.IsValid && r4.IsValid)
                                {
                                    minusRect = r3.AbsX <= r4.AbsX ? r3 : r4;
                                    plusRect = r3.AbsX <= r4.AbsX ? r4 : r3;
                                }
                                else if (r3.IsValid)
                                {
                                    plusRect = r3;
                                }
                                else if (r4.IsValid)
                                {
                                    plusRect = r4;
                                }
                                var cntTxt = ReadUiStdWString(bKids[2] + Poe2.UiElementTextAndRect.TextStdWString).Trim();
                                if (int.TryParse(cntTxt, out var parsedCnt))
                                    minionCount = parsedCnt;
                            }
                        }

                        var headerIconRect = new UiRect(hx + 76f, hy + 8f, 64f, 64f);

                        // Support Gem sockets at row.2..6 (unlocked sockets are visible; occupied sockets add item child / visible overlay)
                        var supports = new List<SupportSocketUiInfo>();
                        for (int si = 2; si < Math.Min(7, rKids.Count); si++)
                        {
                            var sockEl = rKids[si];
                            if (!IsVisible(sockEl)) continue;
                            var sockRect = ReadUiElementRect(sockEl, rRect.AbsX, rRect.AbsY);
                            if (!sockRect.IsValid) continue;

                            var sKids = ReadUiChildPtrs(sockEl, 8);
                            var sOccupied = sKids.Count >= 5;
                            if (!sOccupied && sKids.Count > 2 && IsVisible(sKids[2])
                                && ReadFiniteFloat(sKids[2] + Poe2.UiElementTextAndRect.Width) > 10f)
                            {
                                sOccupied = true;
                            }
                            if (!sOccupied && sKids.Count > 1 && ReadUiChildPtrs(sKids[1], 4).Count >= 2)
                            {
                                sOccupied = true;
                            }
                            supports.Add(new SupportSocketUiInfo(si - 2, sockRect, sOccupied));
                        }

                        rows.Add(new SkillPanelRowInfo(
                            RowIndex: ri,
                            Title: title,
                            GemLevel: gemLevel,
                            CommandSubSkillTitle: subSkillTitle,
                            IsItemGranted: isItemGranted,
                            IsMinionRow: isMinionRow,
                            MinionCount: minionCount,
                            PlusButtonRect: plusRect,
                            MinusButtonRect: minusRect,
                            MainGemSocketRect: mainSocketRect,
                            SupportSockets: supports,
                            HeaderIconRect: headerIconRect));
                    }
                }
            }
        }

        return new SkillsPanelUiInfo(
            IsOpen: isOpen,
            SpiritAvailable: spiritAvail,
            SpiritMax: spiritMax,
            SupportCapStrUsed: strU,
            SupportCapStrMax: strM,
            SupportCapDexUsed: dexU,
            SupportCapDexMax: dexM,
            SupportCapIntUsed: intU,
            SupportCapIntMax: intM,
            Rows: rows,
            EmptySkillGemSlots: emptySlots,
            CanvasHeight: canvasH,
            ScrollbarTrackRect: scrollbarTrackRect,
            ScrollbarThumbRect: scrollbarThumbRect);
    }

    private static readonly string[] SkillBarKeyNames = ["LMB", "MMB", "RMB", "Q", "W", "E", "R", "T"];

    /// <summary>
    /// Reads live PoE2 HUD skill bar (<c>UiRoot[103].10 -> skills_bar</c>) slots and, when open,
    /// the skill binding picker popup (<c>ElementName == "skills_list"</c>) tiles with language-independent
    /// <c>Art/2DArt/SkillIcons/*.dds</c> icon paths at <c>+0x240 -> +0x08</c>.
    /// </summary>
    private SkillBarUiInfo ReadSkillBarUi(nint hudEl, float canvasH)
    {
        if (hudEl == 0 || !IsVisible(hudEl)) return SkillBarUiInfo.Empty;
        var hx = ReadFiniteFloat(hudEl + Poe2.UiElementTextAndRect.PosX);
        var hy = ReadFiniteFloat(hudEl + Poe2.UiElementTextAndRect.PosY);
        var hudKids = ReadUiChildPtrs(hudEl, 24);
        if (hudKids.Count <= 10) return SkillBarUiInfo.Empty;

        // Locate HUDRight (live index 10; fallback by ElementName)
        nint hudRight = hudKids[10];
        if (!string.Equals(ReadUiStdWString(hudRight + Poe2.UiElement.ElementName), "HUDRight", StringComparison.OrdinalIgnoreCase))
        {
            hudRight = 0;
            for (int i = 0; i < hudKids.Count; i++)
            {
                if (string.Equals(ReadUiStdWString(hudKids[i] + Poe2.UiElement.ElementName), "HUDRight", StringComparison.OrdinalIgnoreCase))
                {
                    hudRight = hudKids[i];
                    break;
                }
            }
        }
        if (hudRight == 0) return SkillBarUiInfo.Empty;

        var rx = hx + ReadFiniteFloat(hudRight + Poe2.UiElementTextAndRect.PosX);
        var ry = hy + ReadFiniteFloat(hudRight + Poe2.UiElementTextAndRect.PosY);
        var rKids = ReadUiChildPtrs(hudRight, 32);

        nint skillsBarEl = 0;
        nint skillsListEl = 0;
        for (int i = 0; i < rKids.Count; i++)
        {
            var nm = ReadUiStdWString(rKids[i] + Poe2.UiElement.ElementName);
            if (string.Equals(nm, "skills_bar", StringComparison.OrdinalIgnoreCase))
                skillsBarEl = rKids[i];
            else if (string.Equals(nm, "skills_list", StringComparison.OrdinalIgnoreCase))
                skillsListEl = rKids[i];
        }
        _cachedSkillsListEl = skillsListEl;

        var slots = new List<SkillBarSlotInfo>(8);
        if (skillsBarEl != 0)
        {
            var bx = rx + ReadFiniteFloat(skillsBarEl + Poe2.UiElementTextAndRect.PosX);
            var by = ry + ReadFiniteFloat(skillsBarEl + Poe2.UiElementTextAndRect.PosY);
            var barKids = ReadUiChildPtrs(skillsBarEl, 16);
            for (int si = 0; si < Math.Min(SkillBarKeyNames.Length, barKids.Count); si++)
            {
                var sEl = barKids[si];
                var rect = ReadUiElementRect(sEl, bx, by);
                var iconPath = ReadUiImagePath(sEl);
                var isBound = iconPath.Contains("SkillIcons/", StringComparison.OrdinalIgnoreCase)
                    && !iconPath.Contains("Empty", StringComparison.OrdinalIgnoreCase);
                slots.Add(new SkillBarSlotInfo(si, SkillBarKeyNames[si], rect, isBound ? iconPath : "", isBound));
            }
        }

        var pickerOpen = skillsListEl != 0 && IsVisible(skillsListEl);
        var pickerTiles = new List<SkillPickerTileInfo>();
        if (pickerOpen)
        {
            var lx = rx + ReadFiniteFloat(skillsListEl + Poe2.UiElementTextAndRect.PosX);
            var ly = ry + ReadFiniteFloat(skillsListEl + Poe2.UiElementTextAndRect.PosY);
            var lKids = ReadUiChildPtrs(skillsListEl, 4);
            if (lKids.Count > 0)
            {
                var body = lKids[0];
                var bodyX = lx + ReadFiniteFloat(body + Poe2.UiElementTextAndRect.PosX);
                var bodyY = ly + ReadFiniteFloat(body + Poe2.UiElementTextAndRect.PosY);
                var sections = ReadUiChildPtrs(body, 8);
                for (int secIdx = 0; secIdx < sections.Count; secIdx++)
                {
                    var sec = sections[secIdx];
                    if (!IsVisible(sec)) continue;
                    var secX = bodyX + ReadFiniteFloat(sec + Poe2.UiElementTextAndRect.PosX);
                    var secY = bodyY + ReadFiniteFloat(sec + Poe2.UiElementTextAndRect.PosY);
                    var secKids = ReadUiChildPtrs(sec, 4);
                    if (secKids.Count < 2) continue;

                    var secName = ReadUiStdWString(secKids[0] + Poe2.UiElementTextAndRect.TextStdWString).Trim();
                    var grid = secKids[1];
                    var gx = secX + ReadFiniteFloat(grid + Poe2.UiElementTextAndRect.PosX);
                    var gy = secY + ReadFiniteFloat(grid + Poe2.UiElementTextAndRect.PosY);
                    var tiles = ReadUiChildPtrs(grid, 64);
                    for (int ti = 0; ti < tiles.Count; ti++)
                    {
                        var tEl = tiles[ti];
                        if (!IsVisible(tEl)) continue;
                        var tRect = ReadUiElementRect(tEl, gx, gy);
                        if (!tRect.IsValid) continue;
                        var icon = ReadUiImagePath(tEl);
                        var tKids = ReadUiChildPtrs(tEl, 20);
                        var alreadyBound = false;
                        if (tKids.Count > 16 && IsVisible(tKids[16]))
                        {
                            var badgeKids = ReadUiChildPtrs(tKids[16], 4);
                            if (badgeKids.Count > 0 && IsVisible(badgeKids[0]))
                                alreadyBound = true;
                        }
                        pickerTiles.Add(new SkillPickerTileInfo(secName, tRect, icon, alreadyBound));
                    }
                }
            }
        }

        return new SkillBarUiInfo(slots, pickerOpen, pickerTiles, canvasH);
    }

    private static readonly string[] GemCutEngraveKeywords = ["銘刻", "铭刻", "雕刻", "切割", "確認", "确认", "Engrave", "Cut Gem", "Confirm", "升級", "升级", "Upgrade"];
    private static readonly string[] GemCutAllGemsKeywords = ["所有寶石", "所有宝石", "All Gems"];
    private static readonly string[] GemCutAllValidKeywords = ["全部有效", "All Valid", "全部可用"];

    /// <summary>
    /// Reads open PoE2 Gemcutting UI (<c>UiRoot[57]</c> Skill, <c>UiRoot[58]</c> Support, <c>UiRoot[59]</c> Spirit).
    /// Zero work when all three panels are closed.
    /// </summary>
    private GemCuttingUiInfo ReadGemCuttingUi(nint firstRootChild, long rootCount, float canvasH)
    {
        ReadOnlySpan<(int Idx, string Kind)> panels =
        [
            (Poe2.UiElementTextAndRect.GemCutSkillPanelIndex, "Skill"),
            (Poe2.UiElementTextAndRect.GemCutSupportPanelIndex, "Support"),
            (Poe2.UiElementTextAndRect.GemCutSpiritPanelIndex, "Spirit"),
        ];

        nint openEl = 0;
        int openIdx = -1;
        string openKind = "";
        for (int p = 0; p < panels.Length; p++)
        {
            var (idx, kind) = panels[p];
            if (idx >= rootCount) continue;
            var el = Ptr(firstRootChild + idx * 8);
            if (el != 0 && IsVisible(el))
            {
                openEl = el;
                openIdx = idx;
                openKind = kind;
                break;
            }
        }
        if (openEl == 0) return GemCuttingUiInfo.Empty;

        var gx = ReadFiniteFloat(openEl + Poe2.UiElementTextAndRect.PosX);
        var gy = ReadFiniteFloat(openEl + Poe2.UiElementTextAndRect.PosY);
        var kids = ReadUiChildPtrs(openEl, 12);

        // Search input box at [g.7.1]
        UiRect? searchBox = null;
        if (kids.Count > 7)
        {
            var k7 = kids[7];
            var k7x = gx + ReadFiniteFloat(k7 + Poe2.UiElementTextAndRect.PosX);
            var k7y = gy + ReadFiniteFloat(k7 + Poe2.UiElementTextAndRect.PosY);
            var k7Kids = ReadUiChildPtrs(k7, 4);
            if (k7Kids.Count > 1 && IsVisible(k7Kids[1]))
            {
                var r = ReadUiElementRect(k7Kids[1], k7x, k7y);
                if (r.IsValid) searchBox = r;
            }
        }

        // Dynamic scan of visible text controls inside panel for "All Gems", "All Valid", and "Engrave/Cut" confirm button
        UiRect? allGemsTab = null;
        UiRect? allValidTab = null;
        UiRect? engraveBtn = null;
        UiRect? engraveBtnAnyY = null;
        var textNodes = CollectUiTextNodesIncludingHidden(openEl, maxNodes: 140, maxDepth: 7, maxVisit: 900);
        for (int i = 0; i < textNodes.Count; i++)
        {
            var n = textNodes[i];
            if (!n.Visible || n.Width < 12f || n.Height < 12f) continue;
            if (allGemsTab is null && ContainsAnyKeyword(n.Text, GemCutAllGemsKeywords))
                allGemsTab = new UiRect(n.X, n.Y, Math.Max(n.Width, 120f), Math.Max(n.Height, 40f));
            else if (allValidTab is null && ContainsAnyKeyword(n.Text, GemCutAllValidKeywords))
                allValidTab = new UiRect(n.X, n.Y, Math.Max(n.Width, 140f), Math.Max(n.Height, 36f));
            else if (ContainsAnyKeyword(n.Text, GemCutEngraveKeywords)
                     && !n.Text.Contains("寶石切割", StringComparison.Ordinal)
                     && !n.Text.Contains("宝石切割", StringComparison.Ordinal)
                     && !n.Text.Contains("Gemcutting", StringComparison.OrdinalIgnoreCase))
            {
                var r = new UiRect(n.X, n.Y, Math.Max(n.Width, 120f), Math.Max(n.Height, 40f));
                // Live-verified on TW PoE2 1.0 (gemcut_engrave_btn.png): clicking a gem card transforms
                // the bottom third of THAT CARD into the [銘刻] button (y ~ gy+180..gy+1100), not only y >= gy+900!
                if (engraveBtn is null && n.Y >= gy + 160f)
                    engraveBtn = r;
                engraveBtnAnyY ??= r;
            }
        }
        engraveBtn ??= engraveBtnAnyY;

        // Fallback Engrave bar: g.0 becomes visible when a gem card is selected
        if (engraveBtn is null && kids.Count > 0 && IsVisible(kids[0]))
        {
            var k0Rect = ReadUiElementRect(kids[0], gx, gy);
            if (k0Rect.Height >= 30f)
                engraveBtn = new UiRect(k0Rect.AbsX - 90f, k0Rect.AbsY, 180f, k0Rect.Height);
        }

        // Gem cards live under g.3.1.0.2 -> tiers[] -> tier.2 -> cards[] -> card.0.1.0 (localized gem name)
        var cards = new List<GemCutCardInfo>();
        if (kids.Count > 3)
        {
            var g3 = kids[3];
            var g3x = gx + ReadFiniteFloat(g3 + Poe2.UiElementTextAndRect.PosX);
            var g3y = gy + ReadFiniteFloat(g3 + Poe2.UiElementTextAndRect.PosY);
            var g3Kids = ReadUiChildPtrs(g3, 4);
            if (g3Kids.Count > 1)
            {
                var g31 = g3Kids[1];
                var g31x = g3x + ReadFiniteFloat(g31 + Poe2.UiElementTextAndRect.PosX);
                var g31y = g3y + ReadFiniteFloat(g31 + Poe2.UiElementTextAndRect.PosY);
                var g31Kids = ReadUiChildPtrs(g31, 4);
                if (g31Kids.Count > 0)
                {
                    var g310 = g31Kids[0];
                    var g310x = g31x + ReadFiniteFloat(g310 + Poe2.UiElementTextAndRect.PosX);
                    var g310y = g31y + ReadFiniteFloat(g310 + Poe2.UiElementTextAndRect.PosY);
                    var g310Kids = ReadUiChildPtrs(g310, 6);
                    if (g310Kids.Count > 2)
                    {
                        var tiersHolder = g310Kids[2];
                        var thx = g310x + ReadFiniteFloat(tiersHolder + Poe2.UiElementTextAndRect.PosX);
                        var thy = g310y + ReadFiniteFloat(tiersHolder + Poe2.UiElementTextAndRect.PosY);
                        var tiers = ReadUiChildPtrs(tiersHolder, 24);
                        for (int ti = 0; ti < tiers.Count; ti++)
                        {
                            var tier = tiers[ti];
                            if (!IsVisible(tier)) continue;
                            var tx = thx + ReadFiniteFloat(tier + Poe2.UiElementTextAndRect.PosX);
                            var ty = thy + ReadFiniteFloat(tier + Poe2.UiElementTextAndRect.PosY);
                            var tierKids = ReadUiChildPtrs(tier, 6);
                            if (tierKids.Count <= 2) continue;
                            var cardGrid = tierKids[2];
                            var cgx = tx + ReadFiniteFloat(cardGrid + Poe2.UiElementTextAndRect.PosX);
                            var cgy = ty + ReadFiniteFloat(cardGrid + Poe2.UiElementTextAndRect.PosY);
                            var cardEls = ReadUiChildPtrs(cardGrid, 160);
                            for (int ci = 0; ci < cardEls.Count; ci++)
                            {
                                var card = cardEls[ci];
                                if (!IsVisible(card)) continue;
                                var cRect = ReadUiElementRect(card, cgx, cgy);
                                if (!cRect.IsValid) continue;
                                var cKids = ReadUiChildPtrs(card, 6);
                                if (cKids.Count == 0) continue;

                                var name = "";
                                var c0Kids = ReadUiChildPtrs(cKids[0], 4);
                                if (c0Kids.Count > 1)
                                {
                                    var c01Kids = ReadUiChildPtrs(c0Kids[1], 3);
                                    if (c01Kids.Count > 0)
                                        name = ReadUiStdWString(c01Kids[0] + Poe2.UiElementTextAndRect.TextStdWString).Trim();
                                }
                                if (string.IsNullOrEmpty(name)) continue;

                                var isSelected = cKids.Count > 1 && IsVisible(cKids[1]);
                                var isUpgrade = cKids.Count > 4 && IsVisible(cKids[4]);
                                cards.Add(new GemCutCardInfo(ti, name, cRect, isSelected, isUpgrade));
                            }
                        }
                    }
                }
            }
        }

        // Patch-proof dynamic fallback: if PoE2 shifted the g.3.1.0.2 tier/card indices (yielding cards=0),
        // scan visible text nodes inside the GemCut panel viewport so localized gem names (e.g. "瘟疫", "烈焰之牆")
        // still resolve to clickable card rectangles.
        // CRITICAL: exclude the search box area itself (n.Y >= searchBox.AbsY - 30) so typing a gem name into
        // the search box NEVER gets mistaken for a clickable gem card!
        if (cards.Count == 0)
        {
            var visNodes = CollectVisibleUiTextNodes(openEl, maxNodes: 1400, maxDepth: 16);
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cardMaxY = searchBox is { IsValid: true } sbRect
                ? MathF.Min(gy + 1320f, sbRect.AbsY - 32f)
                : gy + 1320f;
            for (int i = 0; i < visNodes.Count; i++)
            {
                var n = visNodes[i];
                if (!n.Visible || n.Width < 18f || n.Height < 12f) continue;
                var txt = n.Text.Trim();
                if (txt.Length is < 2 or > 36) continue;
                if (n.Y < gy + 140f || n.Y > cardMaxY) continue;
                if (ContainsAnyKeyword(txt, GemCutAllGemsKeywords)
                    || ContainsAnyKeyword(txt, GemCutAllValidKeywords)
                    || ContainsAnyKeyword(txt, GemCutEngraveKeywords)
                    || txt.Contains("寶石切割", StringComparison.Ordinal)
                    || txt.Contains("宝石切割", StringComparison.Ordinal)
                    || txt.Contains("Gemcutting", StringComparison.OrdinalIgnoreCase)
                    || txt.Contains("搜尋", StringComparison.Ordinal)
                    || txt.Contains("搜索", StringComparison.Ordinal)
                    || txt.Contains("關鍵字", StringComparison.Ordinal)
                    || txt.Equals("Search", StringComparison.OrdinalIgnoreCase)
                    || txt.StartsWith("等級", StringComparison.Ordinal)
                    || txt.StartsWith("Level", StringComparison.OrdinalIgnoreCase)
                    || int.TryParse(txt, out _))
                    continue;

                if (seenNames.Add(txt))
                {
                    var cardRect = new UiRect(
                        n.X,
                        n.Y,
                        MathF.Max(n.Width, 140f),
                        MathF.Max(n.Height, 36f));
                    cards.Add(new GemCutCardInfo(0, txt, cardRect, false, false));
                }
            }
        }

        return new GemCuttingUiInfo(
            IsOpen: true,
            PanelIndex: openIdx,
            PanelKind: openKind,
            SearchBoxRect: searchBox,
            AllGemsTabRect: allGemsTab,
            AllValidTabRect: allValidTab,
            EngraveButtonRect: engraveBtn,
            Cards: cards,
            CanvasHeight: canvasH);
    }

    /// <summary>
    /// Reads live PoE2 backpack inventory (<c>UiRoot[36]</c>) and NPC vendor Buy/Sell panel (<c>UiRoot[86]</c>)
    /// in pure read-only fashion. Captures panel open flags, live Gold count (<c>[36.5.6.1]</c>), 12x5 grid rect
    /// (<c>[36.5.39]</c>), and occupied item widgets when the inventory is open.
    /// </summary>
    public InventoryUiInfo ReadInventoryUi(nint inGameState)
    {
        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        if (uiRoot == 0) return InventoryUiInfo.Empty;

        var first = Ptr(uiRoot + Poe2.UiElement.Children);
        var last = Ptr(uiRoot + Poe2.UiElement.Children + 8);
        if (first == 0 || last <= first) return InventoryUiInfo.Empty;

        var count = (long)(last - first) / 8;
        if (count <= Poe2.UiElementTextAndRect.InventoryPanelIndex || count > 256)
            return InventoryUiInfo.Empty;

        var canvasH = 1600f;
        if (_reader.TryReadStruct<float>(uiRoot + Poe2.UiElementTextAndRect.Height, out var rh) && rh is >= 400f and <= 8192f)
            canvasH = rh;

        bool vendorOpen = false;
        nint vendorEl = 0;
        if (count > Poe2.UiElementTextAndRect.NpcBuyWindowIndex)
        {
            vendorEl = Ptr(first + Poe2.UiElementTextAndRect.NpcBuyWindowIndex * 8);
            vendorOpen = vendorEl != 0 && IsVisible(vendorEl);
        }
        if (!vendorOpen && count > Poe2.UiElementTextAndRect.VendorSellWindowIndex)
        {
            var sellEl = Ptr(first + Poe2.UiElementTextAndRect.VendorSellWindowIndex * 8);
            if (sellEl != 0 && IsVisible(sellEl))
                vendorOpen = true;
        }

        UiNode? portalHudBtn = null;
        if (count > Poe2.UiElementTextAndRect.HudPanelIndex)
        {
            var hudEl = Ptr(first + Poe2.UiElementTextAndRect.HudPanelIndex * 8);
            if (hudEl != 0 && IsVisible(hudEl))
            {
                if (hudEl != _cachedHudRoot)
                {
                    _cachedHudRoot = hudEl;
                    _cachedHudAvailPtsBtn = 0;
                    _cachedHudPassiveBtn = 0;
                    _cachedHudPortalBtn = 0;
                    _cachedHudSpiritTextEl = 0;
                    _cachedHudBtnScanAt = DateTime.MinValue;
                    _cachedHudPortalScanAt = DateTime.MinValue;
                }

                if (_cachedHudPortalBtn != 0 && IsVisible(_cachedHudPortalBtn))
                {
                    if (_cachedHudPortalNode.Width > 10f && _cachedHudPortalNode.Height > 10f)
                        portalHudBtn = _cachedHudPortalNode;
                }
                else if ((DateTime.UtcNow - _cachedHudPortalScanAt).TotalMilliseconds >= 1000.0)
                {
                    _cachedHudPortalScanAt = DateTime.UtcNow;
                    if (TryFindVisibleElementByName(hudEl, "create_portal_button", maxDepth: 4, maxVisit: 200, out var foundPortal)
                        && foundPortal.Width > 10f && foundPortal.Height > 10f)
                    {
                        _cachedHudPortalBtn = foundPortal.Address;
                        _cachedHudPortalNode = foundPortal;
                        portalHudBtn = foundPortal;
                    }
                }
            }
        }

        var invEl = Ptr(first + Poe2.UiElementTextAndRect.InventoryPanelIndex * 8);
        if (invEl == 0)
            return new InventoryUiInfo(false, vendorOpen, 0, 0f, 0f, 0f, 0f, Array.Empty<InventorySlotItem>(), 0, 60, canvasH, portalHudBtn, null);

        var invOpen = IsVisible(invEl);
        if (!invOpen && !vendorOpen)
        {
            int closedGold = ReadCachedGold(invEl);
            return new InventoryUiInfo(false, false, closedGold, 0f, 0f, 0f, 0f, Array.Empty<InventorySlotItem>(), 0, 60, canvasH, portalHudBtn, null);
        }
        var invX = ReadFiniteFloat(invEl + Poe2.UiElementTextAndRect.PosX);
        var invY = ReadFiniteFloat(invEl + Poe2.UiElementTextAndRect.PosY);

        int gold = ReadCachedGold(invEl);
        float gridAbsX = 0f;
        float gridAbsY = 0f;
        float gridW = 0f;
        float gridH = 0f;
        nint bagGridEl = 0;
        Dictionary<string, EquipmentSlotRect> equipSlots;

        if (invEl == _cachedInvGeoEl
            && MathF.Abs(invX - _cachedInvGeoX) < 0.5f
            && MathF.Abs(invY - _cachedInvGeoY) < 0.5f
            && _cachedBagGridEl != 0
            && _cachedGridW >= 400f)
        {
            bagGridEl = _cachedBagGridEl;
            gridAbsX = _cachedGridAbsX;
            gridAbsY = _cachedGridAbsY;
            gridW = _cachedGridW;
            gridH = _cachedGridH;
            equipSlots = _cachedEquipSlots;
        }
        else
        {
            equipSlots = new Dictionary<string, EquipmentSlotRect>(StringComparer.OrdinalIgnoreCase);
            var invKids = ReadUiChildPtrs(invEl, 64);
            float frameBaseX = invX + 8f, frameBaseY = invY + 132f;
            List<nint> frameKids = [];
            if (invKids.Count > 7)
            {
                frameBaseX = invX + ReadFiniteFloat(invKids[7] + Poe2.UiElementTextAndRect.PosX);
                frameBaseY = invY + ReadFiniteFloat(invKids[7] + Poe2.UiElementTextAndRect.PosY);
                frameKids = ReadUiChildPtrs(invKids[7], 64);
            }
            float clientAbsX = 0f, clientAbsY = 0f, clientW = 0f, clientH = 0f;
            if (invKids.Count > 2)
            {
                var clientEl = invKids[2];
                clientAbsX = invX + ReadFiniteFloat(clientEl + Poe2.UiElementTextAndRect.PosX);
                clientAbsY = invY + ReadFiniteFloat(clientEl + Poe2.UiElementTextAndRect.PosY);
                clientW = ReadFiniteFloat(clientEl + Poe2.UiElementTextAndRect.Width);
                clientH = ReadFiniteFloat(clientEl + Poe2.UiElementTextAndRect.Height);
            }

            if (invKids.Count > 5)
            {
                var bodyEl = invKids[5];
                var bodyAbsX = invX + ReadFiniteFloat(bodyEl + Poe2.UiElementTextAndRect.PosX);
                var bodyAbsY = invY + ReadFiniteFloat(bodyEl + Poe2.UiElementTextAndRect.PosY);
                var bodyKids = ReadUiChildPtrs(bodyEl, 96);

                ReadOnlySpan<(string Name, int BodyIdx, int FrameIdx)> slotBindings =
                [
                    ("MainHand",   19,  5),
                    ("OffHand",    18,  8),
                    ("Helm",       15, 11),
                    ("BodyArmour", 24, 13),
                    ("Gloves",     28, 15),
                    ("Boots",      30, 16),
                    ("Belt",       29, 27),
                    ("Amulet",     25, 28),
                    ("Ring1",      26, 31),
                    ("Ring2",      27, 32),
                    ("LifeFlask",  31, 29),
                    ("ManaFlask",  32, 30),
                ];
                for (int si = 0; si < slotBindings.Length; si++)
                {
                    var (sName, bIdx, fIdx) = slotBindings[si];
                    float sx = 0f, sy = 0f, sw = 0f, sh = 0f;
                    var isSlotOccupied = false;
                    if (bIdx < bodyKids.Count)
                    {
                        var bEl = bodyKids[bIdx];
                        if (invOpen)
                            isSlotOccupied = ReadUiChildPtrs(bEl, 6).Count >= 3;
                        var brx = ReadFiniteFloat(bEl + Poe2.UiElementTextAndRect.PosX);
                        var bry = ReadFiniteFloat(bEl + Poe2.UiElementTextAndRect.PosY);
                        var brw = ReadFiniteFloat(bEl + Poe2.UiElementTextAndRect.Width);
                        var brh = ReadFiniteFloat(bEl + Poe2.UiElementTextAndRect.Height);
                        if (bodyAbsY + bry >= 100f && brw >= 60f && brh >= 60f)
                        {
                            sx = bodyAbsX + brx;
                            sy = bodyAbsY + bry;
                            sw = brw;
                            sh = brh;
                        }
                    }
                    if ((sw < 60f || sh < 60f) && fIdx < frameKids.Count)
                    {
                        var fEl = frameKids[fIdx];
                        var fx = ReadFiniteFloat(fEl + Poe2.UiElementTextAndRect.PosX);
                        var fy = ReadFiniteFloat(fEl + Poe2.UiElementTextAndRect.PosY);
                        var fw = ReadFiniteFloat(fEl + Poe2.UiElementTextAndRect.Width);
                        var fh = ReadFiniteFloat(fEl + Poe2.UiElementTextAndRect.Height);
                        if (fw >= 60f && fh >= 60f)
                        {
                            sx = frameBaseX + fx;
                            sy = frameBaseY + fy;
                            sw = fw;
                            sh = fh;
                        }
                    }
                    if (sw >= 60f && sh >= 60f)
                        equipSlots[sName] = new EquipmentSlotRect(sName, sx, sy, sw, sh, isSlotOccupied);
                }

                if (!equipSlots.ContainsKey("Charm1")
                    && equipSlots.TryGetValue("Belt", out var beltRect)
                    && equipSlots.TryGetValue("LifeFlask", out var lifeRect)
                    && equipSlots.TryGetValue("ManaFlask", out var manaRect))
                {
                    var charmLeft = lifeRect.AbsX + lifeRect.Width;
                    var charmRight = manaRect.AbsX;
                    var charmTop = beltRect.AbsY + beltRect.Height;
                    var charmBottom = MathF.Max(lifeRect.AbsY + lifeRect.Height, manaRect.AbsY + manaRect.Height);
                    if (charmRight - charmLeft >= 60f && charmBottom - charmTop >= 45f)
                    {
                        var span = charmRight - charmLeft;
                        var cw = MathF.Min(78f, span * 0.30f);
                        var ch = MathF.Min(110f, charmBottom - charmTop);
                        var cx = charmLeft + span * 0.03f;
                        var cy = charmTop + (charmBottom - charmTop - ch) * 0.5f;
                        equipSlots["Charm1"] = new EquipmentSlotRect("Charm1", cx, cy, cw, ch, IsOccupied: false);
                    }
                }

                if (bodyKids.Count > 39)
                {
                    bagGridEl = bodyKids[39];
                    var bx = ReadFiniteFloat(bagGridEl + Poe2.UiElementTextAndRect.PosX);
                    var by = ReadFiniteFloat(bagGridEl + Poe2.UiElementTextAndRect.PosY);
                    var bw = ReadFiniteFloat(bagGridEl + Poe2.UiElementTextAndRect.Width);
                    var bh = ReadFiniteFloat(bagGridEl + Poe2.UiElementTextAndRect.Height);
                    if (bw >= 500f && bh >= 200f)
                    {
                        gridW = bw;
                        gridH = bh;
                        if (bodyAbsY + by >= 200f)
                        {
                            gridAbsX = bodyAbsX + bx;
                            gridAbsY = bodyAbsY + by;
                        }
                        else if (clientW >= 600f && clientAbsY >= 200f)
                        {
                            gridAbsX = clientAbsX + MathF.Max(0f, (clientW - gridW) * 0.5f);
                            gridAbsY = clientAbsY;
                        }
                        else
                        {
                            gridAbsX = bodyAbsX + bx;
                            gridAbsY = bodyAbsY + by;
                        }
                    }
                }
            }

            if (gridW < 500f && clientW >= 600f && clientH >= 200f)
            {
                gridW = MathF.Min(936f, clientW);
                gridH = MathF.Min(390f, clientH);
                gridAbsX = clientAbsX + MathF.Max(0f, (clientW - gridW) * 0.5f);
                gridAbsY = clientAbsY;
            }

            if (bagGridEl != 0 && gridW >= 400f)
            {
                _cachedInvGeoEl = invEl;
                _cachedInvGeoX = invX;
                _cachedInvGeoY = invY;
                _cachedBagGridEl = bagGridEl;
                _cachedGridAbsX = gridAbsX;
                _cachedGridAbsY = gridAbsY;
                _cachedGridW = gridW;
                _cachedGridH = gridH;
                _cachedEquipSlots = equipSlots;
            }
        }

        var items = new List<InventorySlotItem>();
        int occupiedCells = 0;

        if (invOpen && bagGridEl != 0 && gridW >= 400f && gridH >= 150f)
        {
            var cellW = gridW / 12f;
            var cellH = gridH / 5f;
            var occupied = new bool[60];
            var seenSlot = new HashSet<int>();

            var containers = ReadUiChildPtrs(bagGridEl, 64);
            var candidateNodes = new List<(nint El, float OffsetX, float OffsetY)>();
            Span<byte> itemBuf = stackalloc byte[0x380];

            for (int i = 0; i < containers.Count; i++)
            {
                var c = containers[i];
                if (_reader.TryReadBytes(c, itemBuf) < itemBuf.Length) continue;
                var cw = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.Width, 4));
                var ch = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.Height, 4));
                var cx = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.PosX, 4));
                var cy = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.PosY, 4));
                if (!float.IsFinite(cx)) cx = 0f;
                if (!float.IsFinite(cy)) cy = 0f;
                bool cVis = (BitConverter.ToUInt32(itemBuf.Slice(Poe2.UiElement.Flags, 4)) & (1u << Poe2.UiElement.FlagVisibleBit)) != 0;

                if (cVis && float.IsFinite(cw) && float.IsFinite(ch)
                    && cw >= cellW * 0.65f && cw <= cellW * 4.5f && ch >= cellH * 0.65f && ch <= cellH * 4.5f)
                {
                    candidateNodes.Add((c, 0f, 0f));
                    continue;
                }

                var cf = (nint)BitConverter.ToInt64(itemBuf.Slice(Poe2.UiElement.Children, 8));
                var cl = (nint)BitConverter.ToInt64(itemBuf.Slice(Poe2.UiElement.Children + 8, 8));
                var subKids = ReadUiChildPtrsFromBounds(cf, cl, 128);
                for (int j = 0; j < subKids.Count; j++)
                    candidateNodes.Add((subKids[j], cx, cy));
            }

            for (int k = 0; k < candidateNodes.Count; k++)
            {
                var (it, ox, oy) = candidateNodes[k];
                if (_reader.TryReadBytes(it, itemBuf) < itemBuf.Length) continue;
                if ((BitConverter.ToUInt32(itemBuf.Slice(Poe2.UiElement.Flags, 4)) & (1u << Poe2.UiElement.FlagVisibleBit)) == 0)
                    continue;
                var rawIx = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.PosX, 4));
                var rawIy = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.PosY, 4));
                var iw = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.Width, 4));
                var ih = BitConverter.ToSingle(itemBuf.Slice(Poe2.UiElementTextAndRect.Height, 4));
                if (!float.IsFinite(iw) || !float.IsFinite(ih) || iw < cellW * 0.65f || iw > cellW * 4.5f || ih < cellH * 0.65f || ih > cellH * 4.5f)
                    continue;
                var ix = ox + (float.IsFinite(rawIx) ? rawIx : 0f);
                var iy = oy + (float.IsFinite(rawIy) ? rawIy : 0f);
                if (ix < -cellW * 0.4f || iy < -cellH * 0.4f || ix >= gridW || iy >= gridH)
                    continue;

                var col = Math.Clamp((int)MathF.Round(ix / cellW), 0, 11);
                var row = Math.Clamp((int)MathF.Round(iy / cellH), 0, 4);
                var cellsW = Math.Clamp((int)MathF.Round(iw / cellW), 1, 4);
                var cellsH = Math.Clamp((int)MathF.Round(ih / cellH), 1, 4);
                if (!seenSlot.Add(row * 12 + col))
                    continue;

                var txt = DecodeStdWStringFromSpan(itemBuf, Poe2.UiElementTextAndRect.TextStdWString).Trim();

                items.Add(new InventorySlotItem(
                    Address: it,
                    Col: col,
                    Row: row,
                    CellsW: cellsW,
                    CellsH: cellsH,
                    AbsX: gridAbsX + ix,
                    AbsY: gridAbsY + iy,
                    Width: iw,
                    Height: ih,
                    Text: txt));

                for (int r = row; r < Math.Min(5, row + cellsH); r++)
                    for (int c = col; c < Math.Min(12, col + cellsW); c++)
                        occupied[r * 12 + c] = true;
            }

            for (int idx = 0; idx < occupied.Length; idx++)
                if (occupied[idx]) occupiedCells++;
        }

        IReadOnlyList<UiNode>? vendorShopTabs = null;
        IReadOnlyList<InventorySlotItem>? vendorShopItems = vendorOpen && vendorEl != 0
            ? ReadVendorShopItems(vendorEl, out vendorShopTabs)
            : null;

        // Live-verified on PoE2: UiRoot[135] is the cursor-held item container.
        // Empty cursor -> kids=0, sz=(0,0); holding an item -> kids>=1, sz=(cellsW*78, cellsH*78).
        bool hasCursorItem = false;
        int cursorCellsW = 0, cursorCellsH = 0;
        const int cursorPanelIdx = 135;
        if (count > cursorPanelIdx)
        {
            var curEl = Ptr(first + cursorPanelIdx * 8);
            if (curEl != 0 && IsVisible(curEl))
            {
                var curKids = ReadUiChildPtrs(curEl, 4);
                var cw = ReadFiniteFloat(curEl + Poe2.UiElementTextAndRect.Width);
                var ch = ReadFiniteFloat(curEl + Poe2.UiElementTextAndRect.Height);
                if (curKids.Count > 0 && cw >= 20f && ch >= 20f)
                {
                    hasCursorItem = true;
                    var cellUnit = gridW >= 400f ? gridW / 12f : 78f;
                    cursorCellsW = Math.Clamp((int)MathF.Round(cw / MathF.Max(24f, cellUnit)), 1, 4);
                    cursorCellsH = Math.Clamp((int)MathF.Round(ch / MathF.Max(24f, cellUnit)), 1, 4);
                }
            }
        }

        return new InventoryUiInfo(
            IsInventoryOpen: invOpen,
            IsVendorWindowOpen: vendorOpen,
            Gold: gold,
            GridAbsX: gridAbsX,
            GridAbsY: gridAbsY,
            GridWidth: gridW,
            GridHeight: gridH,
            Items: items,
            OccupiedCells: occupiedCells,
            TotalCells: 60,
            CanvasHeight: canvasH,
            PortalHudButton: portalHudBtn,
            EquipmentSlots: equipSlots.Count > 0 ? equipSlots : null,
            VendorShopItems: vendorShopItems,
            HasCursorItem: hasCursorItem,
            CursorItemCellsW: cursorCellsW,
            CursorItemCellsH: cursorCellsH,
            VendorShopTabs: vendorShopTabs);
    }

    /// <summary>
    /// Reads live vendor stock item slots and clickable shop tab buttons from visible <c>UiRoot[86]</c> (<c>NPCBuyWindow</c>):
    /// live-verified hierarchy <c>NPCBuyWindow -> TabContainer -> pages_container -> visible page -> grid -> item widgets</c>.
    /// </summary>
    private IReadOnlyList<InventorySlotItem>? ReadVendorShopItems(nint vendorEl, out IReadOnlyList<UiNode>? shopTabs)
    {
        shopTabs = null;
        var vx = ReadFiniteFloat(vendorEl + Poe2.UiElementTextAndRect.PosX);
        var vy = ReadFiniteFloat(vendorEl + Poe2.UiElementTextAndRect.PosY);
        var topKids = ReadUiChildPtrs(vendorEl, 32);

        nint tabContainer = 0;
        float tabAbsX = vx, tabAbsY = vy;
        for (int i = 0; i < topKids.Count; i++)
        {
            var k = topKids[i];
            if (!IsVisible(k)) continue;
            var nm = ReadUiStdWString(k + Poe2.UiElement.ElementName);
            if (string.Equals(nm, "TabContainer", StringComparison.OrdinalIgnoreCase))
            {
                tabContainer = k;
                tabAbsX = vx + ReadFiniteFloat(k + Poe2.UiElementTextAndRect.PosX);
                tabAbsY = vy + ReadFiniteFloat(k + Poe2.UiElementTextAndRect.PosY);
                break;
            }
        }
        if (tabContainer == 0) return null;

        var tcKids = ReadUiChildPtrs(tabContainer, 16);
        nint pagesContainer = 0;
        float pagesAbsX = tabAbsX, pagesAbsY = tabAbsY;
        for (int i = 0; i < tcKids.Count; i++)
        {
            var k = tcKids[i];
            if (!IsVisible(k)) continue;
            var nm = ReadUiStdWString(k + Poe2.UiElement.ElementName);
            if (string.Equals(nm, "pages_container", StringComparison.OrdinalIgnoreCase))
            {
                pagesContainer = k;
                pagesAbsX = tabAbsX + ReadFiniteFloat(k + Poe2.UiElementTextAndRect.PosX);
                pagesAbsY = tabAbsY + ReadFiniteFloat(k + Poe2.UiElementTextAndRect.PosY);
                break;
            }
        }
        if (pagesContainer == 0) return null;

        // Discover clickable vendor shop tabs positioned above pages_container (e.g. Weapons/Armour Tab 1, Jewellery/Flasks Tab 2)
        var rawTabs = new List<UiNode>();
        void CollectShopTabs(nint parentEl, float pAbsX, float pAbsY, int depth)
        {
            if (depth > 3) return;
            var kids = ReadUiChildPtrs(parentEl, 16);
            for (int c = 0; c < kids.Count; c++)
            {
                var ch = kids[c];
                if (ch == pagesContainer || !IsVisible(ch)) continue;
                var cx = pAbsX + ReadFiniteFloat(ch + Poe2.UiElementTextAndRect.PosX);
                var cy = pAbsY + ReadFiniteFloat(ch + Poe2.UiElementTextAndRect.PosY);
                var cw = ReadFiniteFloat(ch + Poe2.UiElementTextAndRect.Width);
                var chH = ReadFiniteFloat(ch + Poe2.UiElementTextAndRect.Height);
                var grandKids = ReadUiChildPtrs(ch, 16);
                if (cy < pagesAbsY + 14f && cw >= 36f && cw <= 260f && chH >= 24f && chH <= 96f && grandKids.Count <= 4)
                {
                    var label = ReadUiStdWString(ch + Poe2.UiElement.ElementName) ?? "";
                    rawTabs.Add(new UiNode(ch, label, cx, cy, cw, chH, true, depth));
                }
                else
                {
                    CollectShopTabs(ch, cx, cy, depth + 1);
                }
            }
        }
        CollectShopTabs(tabContainer, tabAbsX, tabAbsY, 0);
        if (rawTabs.Count > 1)
        {
            rawTabs.Sort((a, b) => a.X.CompareTo(b.X));
            var dedupTabs = new List<UiNode>();
            foreach (var tb in rawTabs)
            {
                if (dedupTabs.Count == 0 || MathF.Abs(tb.X - dedupTabs[^1].X) >= 24f)
                    dedupTabs.Add(tb);
            }
            if (dedupTabs.Count > 1)
                shopTabs = dedupTabs;
        }

        // Walk visible active page -> grid container (first child with >= 2 visible item-sized widgets)
        var pages = ReadUiChildPtrs(pagesContainer, 8);
        var shopItems = new List<InventorySlotItem>();
        for (int p = 0; p < pages.Count; p++)
        {
            var page = pages[p];
            if (!IsVisible(page)) continue;
            var pAbsX = pagesAbsX + ReadFiniteFloat(page + Poe2.UiElementTextAndRect.PosX);
            var pAbsY = pagesAbsY + ReadFiniteFloat(page + Poe2.UiElementTextAndRect.PosY);
            var grids = ReadUiChildPtrs(page, 8);
            for (int g = 0; g < grids.Count; g++)
            {
                var grid = grids[g];
                if (!IsVisible(grid)) continue;
                var gAbsX = pAbsX + ReadFiniteFloat(grid + Poe2.UiElementTextAndRect.PosX);
                var gAbsY = pAbsY + ReadFiniteFloat(grid + Poe2.UiElementTextAndRect.PosY);
                var gw = ReadFiniteFloat(grid + Poe2.UiElementTextAndRect.Width);
                var gh = ReadFiniteFloat(grid + Poe2.UiElementTextAndRect.Height);
                if (gw < 300f || gh < 250f) continue;

                var itemKids = ReadUiChildPtrs(grid, 96);
                for (int j = 0; j < itemKids.Count; j++)
                {
                    var it = itemKids[j];
                    if (!IsVisible(it)) continue;
                    var ix = ReadFiniteFloat(it + Poe2.UiElementTextAndRect.PosX);
                    var iy = ReadFiniteFloat(it + Poe2.UiElementTextAndRect.PosY);
                    var iw = ReadFiniteFloat(it + Poe2.UiElementTextAndRect.Width);
                    var ih = ReadFiniteFloat(it + Poe2.UiElementTextAndRect.Height);
                    if (iw < 55f || ih < 55f || iw > 360f || ih > 360f) continue;

                    var col = Math.Clamp((int)MathF.Round(ix / 78f), 0, 11);
                    var row = Math.Clamp((int)MathF.Round(iy / 78f), 0, 10);
                    var cw = Math.Clamp((int)MathF.Round(iw / 78f), 1, 4);
                    var ch = Math.Clamp((int)MathF.Round(ih / 78f), 1, 4);
                    var itemEnt = Ptr(it + Poe2.UiInventoryItem.ItemEntityPtr);
                    var memItem = IsValidMemoryPtr(itemEnt)
                        ? ReadItemEntityCached(itemEnt, 0, col, row, cw, ch)
                        : null;
                    shopItems.Add(new InventorySlotItem(
                        Address: it,
                        Col: col,
                        Row: row,
                        CellsW: cw,
                        CellsH: ch,
                        AbsX: gAbsX + ix,
                        AbsY: gAbsY + iy,
                        Width: iw,
                        Height: ih,
                        Text: memItem?.DisplayName ?? "",
                        MemoryItem: memItem));
                }
                if (shopItems.Count > 0)
                    return shopItems;
            }
        }

        return shopItems.Count > 0 ? shopItems : null;
    }

    private float ReadFiniteFloat(nint addr)
        => _reader.TryReadStruct<float>(addr, out var v) && float.IsFinite(v) ? v : 0f;

    private List<nint> ReadUiChildPtrs(nint el, int maxCount)
    {
        if (el == 0) return new List<nint>();
        Span<byte> hdr = stackalloc byte[16];
        if (_reader.TryReadBytes(el + Poe2.UiElement.Children, hdr) != 16)
            return new List<nint>();
        var cf = (nint)BitConverter.ToInt64(hdr.Slice(0, 8));
        var cl = (nint)BitConverter.ToInt64(hdr.Slice(8, 8));
        return ReadUiChildPtrsFromBounds(cf, cl, maxCount);
    }

    private List<nint> ReadUiChildPtrsFromBounds(nint cf, nint cl, int maxCount)
    {
        var list = new List<nint>();
        if (cf == 0 || cl <= cf) return list;
        var cnt = (long)(cl - cf) / 8;
        if (cnt <= 0 || cnt > 512) return list;
        var take = (int)Math.Min(cnt, maxCount);
        var raw = take <= 64 ? new byte[take * 8] : new byte[take * 8];
        if (_reader.TryReadBytes(cf, raw) != raw.Length)
            return list;
        list.Capacity = take;
        for (int i = 0; i < take; i++)
        {
            var child = (nint)BitConverter.ToInt64(raw, i * 8);
            if (child != 0) list.Add(child);
        }
        return list;
    }

    private string GetCachedUiElementName(nint el)
    {
        if (_uiElementNameCache.TryGetValue(el, out var cached))
            return cached;
        var name = ReadUiStdWString(el + Poe2.UiElement.ElementName);
        if (_uiElementNameCache.Count > 2048)
            _uiElementNameCache.Clear();
        _uiElementNameCache[el] = name;
        return name;
    }

    private string DecodeStdWStringFromSpan(ReadOnlySpan<byte> buf, int offset)
    {
        if (offset < 0 || offset + 0x20 > buf.Length)
            return "";
        long len = BitConverter.ToInt64(buf.Slice(offset + 0x10, 8));
        long cap = BitConverter.ToInt64(buf.Slice(offset + 0x18, 8));
        if (len <= 0 || len > 512 || cap < len || cap > 4096)
            return "";
        if (cap < 8)
            return System.Text.Encoding.Unicode.GetString(buf.Slice(offset, (int)len * 2));
        var ptr = (nint)BitConverter.ToInt64(buf.Slice(offset, 8));
        if ((ulong)ptr < 0x10000 || (ulong)ptr > 0x7FFFFFFFFFFF)
            return "";
        var s = _reader.ReadStringUtf16(ptr, (int)len);
        return s.Length > (int)len ? s[..(int)len] : s;
    }

    private int ReadCachedGold(nint invEl)
    {
        if (invEl == _cachedInvEl && _cachedGoldTextEl != 0)
        {
            var gt = ReadUiStdWString(_cachedGoldTextEl + Poe2.UiElementTextAndRect.TextStdWString);
            if (TryParseGroupedInt(gt, out var parsed))
                return parsed;
            _cachedGoldTextEl = 0;
        }
        var invKids = ReadUiChildPtrs(invEl, 12);
        if (invKids.Count > 5)
        {
            var bodyKids = ReadUiChildPtrs(invKids[5], 12);
            if (bodyKids.Count > 6)
            {
                var goldKids = ReadUiChildPtrs(bodyKids[6], 8);
                for (int gi = 0; gi < goldKids.Count; gi++)
                {
                    var gt = ReadUiStdWString(goldKids[gi] + Poe2.UiElementTextAndRect.TextStdWString);
                    if (TryParseGroupedInt(gt, out var parsedGold))
                    {
                        _cachedInvEl = invEl;
                        _cachedGoldTextEl = goldKids[gi];
                        return parsedGold;
                    }
                }
            }
        }
        return 0;
    }

    private static bool TryParseGroupedInt(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        Span<char> buf = stackalloc char[16];
        int len = 0;
        bool started = false;
        for (int i = 0; i < text.Length && len < buf.Length; i++)
        {
            var ch = text[i];
            if (char.IsDigit(ch))
            {
                started = true;
                buf[len++] = ch;
            }
            else if (started && (ch == ',' || ch == ' '))
            {
                continue;
            }
            else if (started)
            {
                break;
            }
        }
        return len > 0 && int.TryParse(buf[..len], out value);
    }

    private PassiveTreeViewportInfo ReadPassiveTreeViewport(nint treeEl, bool treeOpen)
    {
        var cf = Ptr(treeEl + Poe2.UiElement.Children);
        var cl = Ptr(treeEl + Poe2.UiElement.Children + 8);
        if (cf == 0 || cl <= cf) return PassiveTreeViewportInfo.Empty;
        var cnt = (long)(cl - cf) / 8;
        if (cnt <= Poe2.UiElementTextAndRect.PassiveCanvasChildIdx || cnt > 64)
            return PassiveTreeViewportInfo.Empty;

        var canvasEl = Ptr(cf + Poe2.UiElementTextAndRect.PassiveCanvasChildIdx * 8);
        if (canvasEl == 0) return PassiveTreeViewportInfo.Empty;

        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.PassiveCanvasEffectiveScaleOff, out var effScale);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.PosX, out var posX);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.PosY, out var posY);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.PassiveCanvasPivotXOff, out var pivotX);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.PassiveCanvasPivotYOff, out var pivotY);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.PassiveCanvasZoomOff, out var zoom);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.Width, out var width);
        _reader.TryReadStruct<float>(canvasEl + Poe2.UiElementTextAndRect.Height, out var height);

        var valid = float.IsFinite(posX) && float.IsFinite(posY)
            && float.IsFinite(zoom) && zoom is >= 0.03f and <= 3.0f
            && float.IsFinite(width) && width > 5000f
            && float.IsFinite(height) && height > 5000f;
        if (!valid)
            return PassiveTreeViewportInfo.Empty;

        if (!float.IsFinite(pivotX) || pivotX < 1000f || pivotX > width) pivotX = width * 0.5f;
        if (!float.IsFinite(pivotY) || pivotY < 1000f || pivotY > height) pivotY = height * 0.5f;
        if (!float.IsFinite(effScale) || effScale < 0.005f || effScale > 5.0f) effScale = 0f;

        // Read hovered passive tooltip title when tree is open (UiRoot[25].1 or UiRoot[25].3 tooltip container)
        var tooltipTitle = "";
        if (treeOpen)
        {
            ReadOnlySpan<int> tooltipCandidates = [1, 3];
            for (int tIdx = 0; tIdx < tooltipCandidates.Length; tIdx++)
            {
                var ci = tooltipCandidates[tIdx];
                if (ci >= cnt) continue;
                var tipEl = Ptr(cf + (nint)(ci * 8));
                if (tipEl == 0 || !IsVisible(tipEl)) continue;
                var tipNodes = CollectVisibleUiTextNodes(tipEl, maxNodes: 24, maxDepth: 4);
                for (int k = 0; k < tipNodes.Count; k++)
                {
                    var txt = tipNodes[k].Text.Trim();
                    if (txt.Length >= 2 && !string.Equals(txt, "Noto Sans CJK TC", StringComparison.Ordinal))
                    {
                        tooltipTitle = txt;
                        break;
                    }
                }
                if (tooltipTitle.Length > 0) break;
            }
        }

        return new PassiveTreeViewportInfo(true, posX, posY, zoom, width, height, tooltipTitle, pivotX, pivotY, effScale);
    }

    private bool TryReadChildNumPoints(nint containerEl, out int points)
    {
        points = 0;
        if (containerEl == 0) return false;
        if (!TryFindVisibleElementByName(containerEl, "num_points", maxDepth: 3, maxVisit: 40, out var numNode))
            return false;
        var text = ReadUiStdWString(numNode.Address + Poe2.UiElementTextAndRect.TextStdWString);
        return TryExtractFirstInt(text, out points);
    }

    private List<UiNode> CollectUiTextNodesIncludingHidden(nint root, int maxNodes, int maxDepth, int maxVisit = 400)
    {
        var results = new List<UiNode>();
        var queue = new Queue<(nint Addr, int Depth, float AbsX, float AbsY)>();
        var visited = new HashSet<nint>();
        queue.Enqueue((root, 0, 0f, 0f));
        visited.Add(root);

        while (queue.Count > 0 && visited.Count <= maxVisit && results.Count < maxNodes)
        {
            var (el, depth, parentX, parentY) = queue.Dequeue();
            var relX = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var rx) && float.IsFinite(rx) ? rx : 0f;
            var relY = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var ry) && float.IsFinite(ry) ? ry : 0f;
            var absX = parentX + relX;
            var absY = parentY + relY;

            var text = ReadUiStdWString(el + Poe2.UiElementTextAndRect.TextStdWString);
            if (!string.IsNullOrWhiteSpace(text) && !string.Equals(text, "Noto Sans CJK TC", StringComparison.Ordinal))
            {
                var w = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var rw) && float.IsFinite(rw) ? rw : 0f;
                var h = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var rh) && float.IsFinite(rh) ? rh : 0f;
                results.Add(new UiNode(el, text, absX, absY, w, h, IsVisible(el), depth));
            }

            if (depth >= maxDepth) continue;
            var cf = Ptr(el + Poe2.UiElement.Children);
            var cl = Ptr(el + Poe2.UiElement.Children + 8);
            if (cf == 0 || cl <= cf) continue;
            var cnt = (long)(cl - cf) / 8;
            if (cnt <= 0 || cnt > 64) continue;
            for (var i = 0; i < cnt; i++)
            {
                var child = Ptr(cf + (nint)(i * 8));
                if (child != 0 && visited.Add(child))
                    queue.Enqueue((child, depth + 1, absX, absY));
            }
        }
        return results;
    }

    private bool TryFindVisibleElementByName(nint root, string targetName, int maxDepth, int maxVisit, out UiNode found)
    {
        found = default;
        var queue = new Queue<(nint Addr, int Depth, float AbsX, float AbsY)>();
        var visited = new HashSet<nint>();
        queue.Enqueue((root, 0, 0f, 0f));
        visited.Add(root);

        while (queue.Count > 0 && visited.Count <= maxVisit)
        {
            var (el, depth, parentX, parentY) = queue.Dequeue();
            if (!IsVisible(el)) continue;

            var relX = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosX, out var rx) && float.IsFinite(rx) ? rx : 0f;
            var relY = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.PosY, out var ry) && float.IsFinite(ry) ? ry : 0f;
            var absX = parentX + relX;
            var absY = parentY + relY;

            var elName = ReadUiStdWString(el + Poe2.UiElement.ElementName);
            if (string.Equals(elName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                var w = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Width, out var rw) && float.IsFinite(rw) ? rw : 0f;
                var h = _reader.TryReadStruct<float>(el + Poe2.UiElementTextAndRect.Height, out var rh) && float.IsFinite(rh) ? rh : 0f;
                found = new UiNode(el, elName, absX, absY, w, h, true, depth);
                return true;
            }

            if (depth >= maxDepth) continue;
            var cf = Ptr(el + Poe2.UiElement.Children);
            var cl = Ptr(el + Poe2.UiElement.Children + 8);
            if (cf == 0 || cl <= cf) continue;
            var cnt = (long)(cl - cf) / 8;
            if (cnt <= 0 || cnt > 64) continue;
            for (var i = 0; i < cnt; i++)
            {
                var child = Ptr(cf + (nint)(i * 8));
                if (child != 0 && visited.Add(child))
                    queue.Enqueue((child, depth + 1, absX, absY));
            }
        }
        return false;
    }

    private static bool TryExtractFirstInt(string text, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(text)) return false;
        int start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsDigit(text[i]))
            {
                if (start < 0) start = i;
            }
            else if (start >= 0)
            {
                return int.TryParse(text.AsSpan(start, i - start), out value);
            }
        }
        return start >= 0 && int.TryParse(text.AsSpan(start), out value);
    }

    private static bool ContainsAnyKeyword(string text, string[] keywords)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (var i = 0; i < keywords.Length; i++)
        {
            if (text.Contains(keywords[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Read live Login / Character-Select / Error-Modal UI controls directly from active PoE2 GameStates.
    /// Pure read-only memory traversal (~0.5ms). Works across any window resolution, aspect ratio, or DPI.
    /// </summary>
    public LoginUiSnapshot ReadLoginUiSnapshot()
    {
        var gameState = Ptr(_gameStateSlot);
        if (gameState == 0) return LoginUiSnapshot.Empty;

        var vecFirst = Ptr(gameState + Poe2.GameState.CurrentStatePtr);
        if (vecFirst == 0 || !_reader.TryReadStruct<nint>(gameState + Poe2.GameState.CurrentStatePtr + 8, out var vecLast))
            return LoginUiSnapshot.Empty;

        var stateCount = (int)Math.Clamp(((long)vecLast - (long)vecFirst) / 8, 0, 16);
        if (stateCount == 0) return LoginUiSnapshot.Empty;

        var activeStates = new List<nint>(stateCount);
        var seenStates = new HashSet<nint>();
        for (var i = 0; i < stateCount; i++)
        {
            var st = Ptr(vecFirst + i * 8);
            if (st != 0 && seenStates.Add(st))
                activeStates.Add(st);
        }

        bool isLoginScreen = false;
        bool isCharSelectScreen = false;
        UiNode? usernameBox = null;
        UiNode? passwordBox = null;
        UiNode? loginButton = null;
        bool isConnectingOrQueue = false;
        bool hasUnlockPrompt = false;
        string? dialogTitle = null;
        string? dialogMessage = null;
        UiNode? dialogConfirmButton = null;
        UiNode? playButton = null;
        var charEntries = new List<UiNode>();
        var canvasHeight = 1600f;

        var stateBuf = new byte[0x480];
        var visitedRoots = new HashSet<nint>();
        var posXOff = Poe2.UiElementTextAndRect.PosX;
        var posYOff = Poe2.UiElementTextAndRect.PosY;
        var widthOff = Poe2.UiElementTextAndRect.Width;
        var heightOff = Poe2.UiElementTextAndRect.Height;
        var textOff = Poe2.UiElementTextAndRect.TextStdWString;

        foreach (var st in activeStates)
        {
            var bytesRead = _reader.TryReadBytes(st, stateBuf);
            if (bytesRead < 0x100) continue;

            // Scan plausible UiRoot pointer fields inside the active GameState ([0x200..0x478]).
            for (var off = 0x200; off + 8 <= bytesRead; off += 8)
            {
                var root = (nint)BitConverter.ToInt64(stateBuf, off);
                var u = (ulong)root;
                if (u < 0x10000 || u > 0x7FFFFFFFFFFF || (u & 7) != 0) continue;
                if (!visitedRoots.Add(root)) continue;
                if (Ptr(root + Poe2.UiElement.Self) != root) continue;
                if (!IsVisible(root)) continue;

                var rootName = ReadUiStdWString(root + Poe2.UiElement.ElementName);
                _reader.TryReadStruct<float>(root + widthOff, out var rw);
                _reader.TryReadStruct<float>(root + heightOff, out var rh);

                // Only walk full-screen state roots or floating confirmation/unlock/queue roots (skip leaf widget mirrors).
                var hasChildren = false;
                var cf0 = Ptr(root + Poe2.UiElement.Children);
                if (cf0 != 0 && _reader.TryReadStruct<nint>(root + Poe2.UiElement.Children + 8, out var cl0))
                    hasChildren = cl0 > cf0 && (cl0 - cf0) <= 8192;
                if (!hasChildren) continue;

                var isFullCanvas = rw >= 1600f && rh >= 900f;
                if (isFullCanvas && rh >= 900f && rh <= 4320f)
                    canvasHeight = rh;

                if (rootName.Contains("select_character", StringComparison.OrdinalIgnoreCase) ||
                    rootName.Contains("character_select", StringComparison.OrdinalIgnoreCase))
                    isCharSelectScreen = true;

                // Only walk roots that are full-screen state roots OR known modal/overlay containers
                // (prevents redundant walks of mirrored single-button pointers on LoginState).
                var walkThisRoot = isFullCanvas
                    || string.Equals(rootName, "", StringComparison.Ordinal)
                    || string.Equals(rootName, "confirmation_window", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rootName, "unlock_interface", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rootName, "login_queue_frame", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rootName, "connecting_frame", StringComparison.OrdinalIgnoreCase);
                if (!walkThisRoot) continue;

                var q = new Queue<(nint Node, float Ox, float Oy, int Depth, bool InsideConfirm, bool InsideCharPanel)>();
                var seen = new HashSet<nint>();
                _reader.TryReadStruct<float>(root + posXOff, out var rootPx);
                _reader.TryReadStruct<float>(root + posYOff, out var rootPy);
                var startOx = isFullCanvas ? 0f : (float.IsFinite(rootPx) ? rootPx : 0f);
                var startOy = isFullCanvas ? 0f : (float.IsFinite(rootPy) ? rootPy : 0f);
                q.Enqueue((root, startOx, startOy, 0,
                    string.Equals(rootName, "confirmation_window", StringComparison.OrdinalIgnoreCase),
                    rootName.Contains("character_selection_panel", StringComparison.OrdinalIgnoreCase)));

                while (q.Count > 0 && seen.Count < 2500)
                {
                    var (el, ox, oy, depth, inConfirm, inCharPanel) = q.Dequeue();
                    if (el == 0 || !seen.Add(el)) continue;
                    if (depth > 0 && !IsVisible(el)) continue;

                    _reader.TryReadStruct<float>(el + posXOff, out var lx);
                    _reader.TryReadStruct<float>(el + posYOff, out var ly);
                    _reader.TryReadStruct<float>(el + widthOff, out var w);
                    _reader.TryReadStruct<float>(el + heightOff, out var h);
                    if (!float.IsFinite(lx)) lx = 0f;
                    if (!float.IsFinite(ly)) ly = 0f;
                    if (!float.IsFinite(w)) w = 0f;
                    if (!float.IsFinite(h)) h = 0f;

                    var ax = depth == 0 ? ox : ox + lx;
                    var ay = depth == 0 ? oy : oy + ly;
                    var name = ReadUiStdWString(el + Poe2.UiElement.ElementName);
                    var text = ReadUiStdWString(el + textOff).Trim();

                    var nowInConfirm = inConfirm || string.Equals(name, "confirmation_window", StringComparison.OrdinalIgnoreCase);
                    var nowInCharPanel = inCharPanel || name.Contains("character_selection_panel", StringComparison.OrdinalIgnoreCase);

                    if (nowInCharPanel)
                        isCharSelectScreen = true;

                    if (string.Equals(name, "username_textbox", StringComparison.OrdinalIgnoreCase) && w > 20f && h > 10f)
                        usernameBox ??= new UiNode(el, name, ax, ay, w, h, true, depth);
                    else if (string.Equals(name, "password_textbox", StringComparison.OrdinalIgnoreCase) && w > 20f && h > 10f)
                        passwordBox ??= new UiNode(el, name, ax, ay, w, h, true, depth);
                    else if (string.Equals(name, "login_button", StringComparison.OrdinalIgnoreCase) && w > 20f && h > 10f)
                        loginButton ??= new UiNode(el, name, ax, ay, w, h, true, depth);
                    else if (string.Equals(name, "unlock_interface", StringComparison.OrdinalIgnoreCase) && w > 50f && h > 50f)
                        hasUnlockPrompt = true;
                    else if ((string.Equals(name, "connecting_frame", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(name, "login_queue_frame", StringComparison.OrdinalIgnoreCase)) && w > 50f && h > 30f)
                        isConnectingOrQueue = true;

                    if (nowInConfirm)
                    {
                        if (string.Equals(name, "title_label", StringComparison.OrdinalIgnoreCase) && text.Length > 0)
                            dialogTitle ??= text;
                        else if (string.Equals(name, "message_label", StringComparison.OrdinalIgnoreCase) && text.Length > 0)
                            dialogMessage ??= text;
                        else if (string.Equals(name, "action_button", StringComparison.OrdinalIgnoreCase) && w > 20f && h > 10f)
                            dialogConfirmButton ??= new UiNode(el, "action_button", ax, ay, w, h, true, depth);
                    }

                    // Character-select screen dynamic detection (PoE2 1.0.0c shares "login_state_root_control"
                    // between LoginState and SelectCharacterState; distinguish via character_selection_panel_pc,
                    // Play / 開始遊戲 / 开始游戏 button, and name_label entries at depth ~10).
                    if (isFullCanvas)
                    {
                        if ((string.Equals(name, "play_button", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(text, "Play", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(text, "開始遊戲", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(text, "开始游戏", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(text, "進入遊戲", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(text, "进入游戏", StringComparison.OrdinalIgnoreCase)) &&
                            w > 20f && h > 10f)
                        {
                            playButton ??= new UiNode(el, text.Length > 0 ? text : name, ax, ay, w, h, true, depth);
                            isCharSelectScreen = true;
                        }
                        else if (nowInCharPanel &&
                                 string.Equals(name, "name_label", StringComparison.OrdinalIgnoreCase) &&
                                 text.Length > 0 && w > 20f && h > 10f)
                        {
                            if (!charEntries.Any(c => string.Equals(c.Text, text, StringComparison.Ordinal) && MathF.Abs(c.Y - ay) < 4f))
                                charEntries.Add(new UiNode(el, text, ax, ay, w, h, true, depth));
                            isCharSelectScreen = true;
                        }
                    }

                    if (depth >= 14) continue;
                    var cf = Ptr(el + Poe2.UiElement.Children);
                    if (cf == 0 || !_reader.TryReadStruct<nint>(el + Poe2.UiElement.Children + 8, out var cl)) continue;
                    var cnt = ((long)cl - (long)cf) / 8;
                    if (cnt is <= 0 or > 256) continue;
                    for (long k = 0; k < cnt; k++)
                    {
                        var child = Ptr(cf + (nint)(k * 8));
                        if (child != 0) q.Enqueue((child, ax, ay, depth + 1, nowInConfirm, nowInCharPanel));
                    }
                }
            }
        }

        if (charEntries.Count > 1)
            charEntries.Sort((a, b) => a.Y.CompareTo(b.Y));

        // Login screen is ONLY active when we are NOT on Character Select and at least one login control is visible.
        isLoginScreen = !isCharSelectScreen && (usernameBox is not null || passwordBox is not null || loginButton is not null);

        return new LoginUiSnapshot(
            IsLoginScreen: isLoginScreen,
            IsCharacterSelectScreen: isCharSelectScreen,
            UsernameBox: usernameBox,
            PasswordBox: passwordBox,
            LoginButton: loginButton,
            IsConnectingOrQueue: isConnectingOrQueue,
            HasUnlockOrVerificationPrompt: hasUnlockPrompt,
            DialogTitle: dialogTitle,
            DialogMessage: dialogMessage,
            DialogConfirmButton: dialogConfirmButton,
            PlayButton: playButton,
            CharacterEntries: charEntries,
            CanvasHeight: canvasHeight,
            HasActiveGameState: activeStates.Count > 0);
    }

    private (float Width, float Height) ReadUiCanvasSize(nint uiRoot)
    {
        int wOff = Poe2.UiElementTextAndRect.Width;
        int hOff = Poe2.UiElementTextAndRect.Height;
        if (wOff > 0 && hOff > 0
            && _reader.TryReadStruct<float>(uiRoot + wOff, out var rw)
            && _reader.TryReadStruct<float>(uiRoot + hOff, out var rh)
            && rw >= 320f && rw <= 7680f && rh >= 240f && rh <= 4320f)
        {
            return (rw, rh);
        }
        return (2560f, 1600f);
    }

    public IReadOnlyList<QuestEntry> ReadQuests(nint inGameState, nint areaInstance)
    {
        if (!IsQuestReaderCalibrated) return Array.Empty<QuestEntry>();

        int mapOff = Poe2.QuestStateOffsets.ServerDataQuestStatesMap;
        if (mapOff > 0 && areaInstance != 0)
        {
            var fromServer = ReadQuestsFromServerData(areaInstance, mapOff);
            if (fromServer.Count > 0) return fromServer;
        }

        if (inGameState == 0) return Array.Empty<QuestEntry>();

        int textOff = Poe2.UiElementTextAndRect.TextStdWString;
        int trackerIdx = Poe2.UiElementTextAndRect.QuestTrackerPanelIndex;
        var uiRoot = Ptr(inGameState + Poe2.InGameState.UiRoot);
        var panel = (textOff > 0 && trackerIdx >= 0 && uiRoot != 0) ? GetUiChild(uiRoot, trackerIdx) : 0;
        var panelVisible = panel != 0 && IsVisible(panel);

        var nowUtc = DateTime.UtcNow;
        if (areaInstance == _cachedQuestArea
            && panel == _cachedQuestPanel
            && _lastQuestFlagHash == _cachedQuestFlagHash
            && (nowUtc - _cachedQuestAt).TotalMilliseconds < 750.0)
        {
            return _cachedQuests;
        }

        var nodes = panelVisible ? CollectVisibleUiTextNodes(panel, maxNodes: 256, maxDepth: 10) : new List<UiNode>();
        var worldMap = ReadWorldMap(inGameState);
        if (nodes.Count == 0 && (!worldMap.HasData || worldMap.Quests.Count == 0))
            return Array.Empty<QuestEntry>();

        var list = new List<QuestEntry>(nodes.Count + worldMap.Quests.Count);
        var seenTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (worldMap.HasData)
        {
            for (int i = 0; i < worldMap.Quests.Count; i++)
            {
                var q = worldMap.Quests[i];
                if (string.IsNullOrWhiteSpace(q.Title) || !seenTitles.Add(q.Title))
                    continue;
                list.Add(new QuestEntry($"wm_quest_{i}", q.Title, q.Status, q.IsCompleted ? 0 : 1, q.IsCompleted));
            }
        }
        for (int i = 0; i < nodes.Count; i++)
        {
            if (seenTitles.Add(nodes[i].Text))
                list.Add(new QuestEntry($"ui_quest_{i}", nodes[i].Text, "", 1, false));
        }
        _cachedQuestArea = areaInstance;
        _cachedQuestPanel = panel;
        _cachedQuestFlagHash = _lastQuestFlagHash;
        _cachedQuestAt = nowUtc;
        _cachedQuests = list;
        return list;
    }

    private nint GetUiChild(nint parent, int index)
    {
        if (parent == 0 || index < 0) return 0;
        var first = Ptr(parent + Poe2.UiElement.Children);
        if (first == 0 || !_reader.TryReadStruct<nint>(parent + Poe2.UiElement.Children + 8, out var last)) return 0;
        var count = ((long)last - (long)first) / 8;
        if (count <= 0 || count > 8192 || index >= count) return 0;
        return Ptr(first + (nint)(index * 8));
    }

    private List<UiNode> CollectVisibleUiTextNodes(nint root, int maxNodes, int maxDepth)
    {
        var results = new List<UiNode>();
        int textOff = Poe2.UiElementTextAndRect.TextStdWString;
        int posXOff = Poe2.UiElementTextAndRect.PosX;
        int posYOff = Poe2.UiElementTextAndRect.PosY;
        int widthOff = Poe2.UiElementTextAndRect.Width;
        int heightOff = Poe2.UiElementTextAndRect.Height;
        int scaleOff = Poe2.UiElementTextAndRect.Scale;

        var queue = new Queue<(nint Addr, float OriginX, float OriginY, int Depth)>();
        var visited = new HashSet<nint>();
        queue.Enqueue((root, 0f, 0f, 0));
        Span<byte> elBuf = stackalloc byte[0x380];

        while (queue.Count > 0 && visited.Count < maxNodes)
        {
            var (el, ox, oy, depth) = queue.Dequeue();
            if (el == 0 || !visited.Add(el)) continue;
            if (_reader.TryReadBytes(el, elBuf) < elBuf.Length) continue;
            if ((BitConverter.ToUInt32(elBuf.Slice(Poe2.UiElement.Flags, 4)) & (1u << Poe2.UiElement.FlagVisibleBit)) == 0)
                continue;

            float scale = 1f;
            if (scaleOff > 0 && scaleOff + 4 <= elBuf.Length)
            {
                var s = BitConverter.ToSingle(elBuf.Slice(scaleOff, 4));
                if (s > 0.01f && s <= 10f) scale = s;
            }

            float lx = posXOff > 0 ? BitConverter.ToSingle(elBuf.Slice(posXOff, 4)) : 0f;
            float ly = posYOff > 0 ? BitConverter.ToSingle(elBuf.Slice(posYOff, 4)) : 0f;
            float w = widthOff > 0 ? BitConverter.ToSingle(elBuf.Slice(widthOff, 4)) : 0f;
            float h = heightOff > 0 ? BitConverter.ToSingle(elBuf.Slice(heightOff, 4)) : 0f;
            if (!float.IsFinite(lx)) lx = 0f;
            if (!float.IsFinite(ly)) ly = 0f;
            if (!float.IsFinite(w)) w = 0f;
            if (!float.IsFinite(h)) h = 0f;

            float absX = ox + lx * scale;
            float absY = oy + ly * scale;
            float absW = w * scale;
            float absH = h * scale;

            var text = textOff > 0 ? DecodeStdWStringFromSpan(elBuf, textOff).Trim() : "";
            if (text.Length > 0)
                results.Add(new UiNode(el, text, absX, absY, absW, absH, true, depth));

            if (depth >= maxDepth) continue;
            var first = (nint)BitConverter.ToInt64(elBuf.Slice(Poe2.UiElement.Children, 8));
            var last = (nint)BitConverter.ToInt64(elBuf.Slice(Poe2.UiElement.Children + 8, 8));
            var kids = ReadUiChildPtrsFromBounds(first, last, 256);
            for (int k = 0; k < kids.Count; k++)
                queue.Enqueue((kids[k], absX, absY, depth + 1));
        }

        return results;
    }

    private List<QuestEntry> ReadQuestsFromServerData(nint areaInstance, int mapOff)
    {
        var list = new List<QuestEntry>();
        var serverData = Ptr(areaInstance + Poe2.AreaInstance.ServerDataPtr);
        if (serverData == 0) return list;

        var head = Ptr(serverData + mapOff);
        _reader.TryReadStruct<int>(serverData + mapOff + 8, out var size);
        if (head == 0 || size <= 0 || size > 4096) return list;

        var root = Ptr(head + Poe2.StdMapNode.Parent);
        var queue = new Queue<nint>();
        var visited = new HashSet<nint>();
        var buf = new byte[0x30];
        queue.Enqueue(root);

        while (queue.Count > 0 && visited.Count < 8192)
        {
            var node = queue.Dequeue();
            if (node == 0 || node == head || !visited.Add(node)) continue;
            if (_reader.TryReadBytes(node, buf) < buf.Length) continue;
            if (buf[Poe2.StdMapNode.IsNil] != 0) continue;

            queue.Enqueue((nint)BitConverter.ToInt64(buf, Poe2.StdMapNode.Left));
            queue.Enqueue((nint)BitConverter.ToInt64(buf, Poe2.StdMapNode.Right));

            var questId = BitConverter.ToUInt32(buf, Poe2.StdMapNode.KeyId);
            var state = BitConverter.ToInt32(buf, Poe2.StdMapNode.ValueEntityPtr);
            list.Add(new QuestEntry($"quest_{questId}", $"Quest {questId}", "", state, state == 0));
        }

        return list;
    }

    // ── internals ───────────────────────────────────────────────────────────

    private Vector3? EntityWorld(nint entity)
    {
        if (!_renderAddr.TryGetValue(entity, out var render))
        {
            render = ResolveComponent(entity, "Render");
            _renderAddr[entity] = render; // cache even if 0, to avoid re-walking
        }
        if (render == 0) return null;
        if (!_reader.TryReadStruct<Vector3>(render + Poe2.Render.CurrentWorldPosition, out var w)) return null;
        return w;
    }

    private float ReadModelHeightWorld(nint entity)
    {
        if (!_renderAddr.TryGetValue(entity, out var render) || render == 0)
            return 0f;
        if (!_reader.TryReadStruct<Vector3>(render + Poe2.Render.ModelBounds, out var bounds))
            return 0f;
        return float.IsFinite(bounds.Z) && bounds.Z is >= 14f and <= 340f ? bounds.Z : 0f;
    }

    /// <summary>
    /// Read-only hovered entity pointer from InGameState when calibrated via <c>POE2Radar.Research --probe-hover</c>.
    /// Returns 0 when uncalibrated or when no valid entity is hovered.
    /// </summary>
    public nint ReadHoveredEntity(nint inGameState)
    {
        var off = Poe2.InGameState.HoveredEntity;
        if (off <= 0 || inGameState == 0) return 0;
        var ent = Ptr(inGameState + off);
        if (ent == 0) return 0;
        return ReadMetadata(ent).StartsWith("Metadata/", StringComparison.Ordinal) ? ent : 0;
    }

    private System.Numerics.Vector2? EntityGrid(nint entity)
        => EntityWorld(entity) is { } w ? new System.Numerics.Vector2(w.X / Poe2.WorldToGridRatio, w.Y / Poe2.WorldToGridRatio) : null;

    private bool ReadChestOpened(nint entity)
    {
        if (!_chestAddr.TryGetValue(entity, out var c)) { c = ResolveComponent(entity, "Chest"); _chestAddr[entity] = c; }
        if (c == 0) return false;
        return _reader.TryReadStruct<byte>(c + Poe2.ChestComponent.OpenState, out var b) && b != 0;
    }

    private nint ReadChestInternal(nint entity)
    {
        if (!_chestAddr.TryGetValue(entity, out var c)) { c = ResolveComponent(entity, "Chest"); _chestAddr[entity] = c; }
        if (c == 0) return 0;
        var inner = Ptr(c + Poe2.ChestComponent.InternalStructPtr);
        return IsValidMemoryPtr(inner) ? inner : 0;
    }

    private bool ReadIsBoss(nint entity)
    {
        if (!_monsterAddr.TryGetValue(entity, out var m)) { m = ResolveComponent(entity, "Monster"); _monsterAddr[entity] = m; }
        if (m == 0) return false;
        return _reader.TryReadStruct<byte>(m + Poe2.MonsterComponent.IsBoss, out var b) && b != 0;
    }

    private (bool HasComponent, bool IsTargetable) ReadTargetableState(nint entity)
    {
        if (!_targetableAddr.TryGetValue(entity, out var t)) { t = ResolveComponent(entity, "Targetable"); _targetableAddr[entity] = t; }
        if (t == 0) return (false, true);
        return (true, !_reader.TryReadStruct<byte>(t + Poe2.Targetable.IsTargetable, out var b) || b != 0);
    }

    private bool ReadIsLocked(nint entity)
    {
        var inner = ReadChestInternal(entity);
        if (inner == 0) return false;
        return _reader.TryReadStruct<byte>(inner + Poe2.ChestComponent.InternalLocked, out var b) && b != 0;
    }

    private bool ReadIsLarge(nint entity)
    {
        var inner = ReadChestInternal(entity);
        if (inner == 0) return false;
        return _reader.TryReadStruct<byte>(inner + Poe2.ChestComponent.InternalLarge, out var b) && b != 0;
    }

    private float ReadScale(nint entity)
    {
        var pos = GetPositionedAddr(entity);
        if (pos == 0) return 1f;
        return _reader.TryReadStruct<float>(pos + Poe2.Positioned.Scale, out var s) && s > 0.01f ? s : 1f;
    }

    private int ReadBaseSpeed(nint entity)
    {
        if (!_pathfindingAddr.TryGetValue(entity, out var pf)) { pf = ResolveComponent(entity, "Pathfinding"); _pathfindingAddr[entity] = pf; }
        if (pf == 0) return -1;
        return _reader.TryReadStruct<int>(pf + Poe2.PathfindingComponent.BaseSpeed, out var s) ? s : -1;
    }

    private static LeagueMechanic DetectLeague(string meta)
    {
        if (string.IsNullOrEmpty(meta)) return LeagueMechanic.None;
        if (!meta.Contains("/Monsters/", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.None;
        if (meta.Contains("Expedition", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Expedition;
        if (meta.Contains("/Breach", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Breach;
        if (meta.Contains("Ritual", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Ritual;
        if (meta.Contains("Delirium", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Delirium;
        if (meta.Contains("Abyss", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Abyss;
        if (meta.Contains("Incursion", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Incursion;
        if (meta.Contains("Legion", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Legion;
        if (meta.Contains("Betrayal", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Betrayal;
        if (meta.Contains("Ultimatum", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Ultimatum;
        if (meta.Contains("Sanctum", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Sanctum;
        if (meta.Contains("Delve", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Delve;
        if (meta.Contains("Heist", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Heist;
        if (meta.Contains("Blight", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Blight;
        if (meta.Contains("Hellscape", StringComparison.OrdinalIgnoreCase)) return LeagueMechanic.Hellscape;
        return LeagueMechanic.None;
    }

    /// <summary>Resolve a component address by name. Public for use by the component inspector.</summary>
    public nint ResolveComponentAddress(nint entity, string name) => ResolveComponent(entity, name);

    /// <summary>WorldToScreen matrix (16 floats, row-major) from Camera@InGameState+0x328. Null if unavailable.</summary>
    public float[]? CameraMatrix(nint inGameState)
    {
        var cam = Ptr(inGameState + Poe2.InGameState.Camera);
        if (cam == 0) return null;
        if (_reader.TryReadBytes(cam + Poe2.Camera.WorldToScreenMatrix, _camBytes) != 64) return null;
        System.Buffer.BlockCopy(_camBytes, 0, _camMatrix, 0, 64);
        return _camMatrix;
    }

    private EntityCategory Categorize(nint entity)
    {
        if (_category.TryGetValue(entity, out var c)) return c;
        var meta = ReadMetadata(entity);
        _meta[entity] = meta;
        c = meta switch
        {
            // Real combat monsters only — exclude on-death/aura effect carriers (MonsterMods),
            // player/ally summons, and invisible effect daemons. Those clutter the map and aren't
            // fight targets. (Hostility via Positioned.Reaction is a future refinement.)
            _ when meta.Contains("/Monsters/", StringComparison.Ordinal) && IsNonCombat(meta) => EntityCategory.Other,
            _ when meta.Contains("/Monsters/", StringComparison.Ordinal)   => EntityCategory.Monster,
            _ when meta.Contains("/Characters/", StringComparison.Ordinal)  => EntityCategory.Player,
            _ when meta.Contains("/NPC/", StringComparison.Ordinal)         => EntityCategory.Npc,
            // Real chests only — exclude breakable props (urns/vases/pots/etc.) under /Chests/.
            _ when meta.Contains("/Chests", StringComparison.Ordinal) && IsBreakableProp(meta) => EntityCategory.Other,
            _ when meta.Contains("/Chests", StringComparison.Ordinal)       => EntityCategory.Chest,
            _ when meta.Contains("Transition", StringComparison.Ordinal)
                || meta.Contains("MultiplexPortal", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("TownPortal", StringComparison.OrdinalIgnoreCase) => EntityCategory.Transition,
            _ when meta.Contains("WorldItem", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("/Items/", StringComparison.OrdinalIgnoreCase)
                || meta.Contains("Gold", StringComparison.OrdinalIgnoreCase) => EntityCategory.Loot,
            _ when meta.Contains("/Terrain/", StringComparison.Ordinal)     => EntityCategory.Object,
            _                                                              => EntityCategory.Other,
        };
        _category[entity] = c;
        return c;
    }

    public static bool IsBreakableProp(string meta)
    {
        var slash = meta.LastIndexOf('/');
        var leaf = slash >= 0 ? meta[(slash + 1)..] : meta;
        if (leaf.Contains("Chest", StringComparison.OrdinalIgnoreCase)
            || leaf.Contains("Crate", StringComparison.OrdinalIgnoreCase)
            || leaf.Contains("Cargo", StringComparison.OrdinalIgnoreCase)
            || leaf.Contains("Box", StringComparison.OrdinalIgnoreCase)
            || leaf.Contains("Trunk", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Suppl", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Cache", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Stash", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Strongbox", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Casket", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Coffer", StringComparison.OrdinalIgnoreCase)
            || meta.Contains("Lockbox", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return meta.Contains("Urn", StringComparison.Ordinal)
            || meta.Contains("Vase", StringComparison.Ordinal)
            || meta.Contains("Pot", StringComparison.Ordinal)
            || meta.Contains("Jar", StringComparison.Ordinal)
            || meta.Contains("Barrel", StringComparison.Ordinal)
            || meta.Contains("Debris", StringComparison.Ordinal)
            || meta.Contains("Rubble", StringComparison.Ordinal);
    }

    private static readonly string[] VisualHazardBenignExclusions =
    [
        "Decoration", "Environment", "Audio", "Camera", "Cosmetic", "Microtransaction",
        "Torch", "Campfire", "Attachment", "MinimapIcon", "WorldItem", "ReviveIcon",
        "AreaTransition", "Footprint", "Ambient", "Grass", "Tree", "Rain", "Fog",
        "Cloud", "Dust", "Portrait", "HealingWell", "Waypoint", "Portal", "Stash", "Bench",
        "MiscellaneousObjects/Doodad", "/Doodad",
        "MiscellaneousObjects/Checkpoint", "/Checkpoint",
        "MiscellaneousObjects/Waypoint", "/Waypoint",
        "MiscellaneousObjects/BossForceFieldDoor", "BossForceFieldDoor",
        "/Chests/", "/Barrels/", "PermanentEffect"
    ];

    private static readonly string[] VisualHazardIndicators =
    [
        "/Effects/Monsters", "/Effects/Spells", "/Effects/Monster", "/Effects/Boss",
        "/Projectiles/", "/Daemon/",
        "Explosion", "Explode", "Detonat", "Volatile", "Meteor", "Telegraph",
        "Blast", "Hazard", "Ground", "Bomb", "Mortar", "Vortex", "Tornado",
        "Storm", "Shatter", "Slam", "Strike", "Nova", "Eruption", "Fissure",
        "Sunder", "Shockwave", "Beam", "Laser", "Orb", "Pool", "Puddle",
        "Geyser", "Bubble", "Wave", "Afterdeath", "OnDeath", "CorpseExplosion",
        "Cleave", "Sweep", "Swipe", "Swing", "Smash", "Crush", "Charge", "Rush",
        "Lunge", "Leap", "Stomp", "Quake", "Tremor", "Cone", "Vomit", "Bile",
        "Spit", "Barrage", "Volley", "Spike", "Thorn", "Boulder", "Warning",
        "Indicator", "Danger", "Swollen", "Miller", "Bloat", "Putrid", "Rune", "Sigil"
    ];

    private static bool IsBenignVisualMetadata(string meta)
    {
        if (string.IsNullOrEmpty(meta)) return true;
        if (ContainsAnyKeyword(meta, VisualHazardBenignExclusions)) return true;
        if (meta.Contains("UI", StringComparison.Ordinal) || meta.Contains("/UI/", StringComparison.OrdinalIgnoreCase))
            return true;
        return ContainsBenignLight(meta);
    }

    /// <summary>
    /// True for PoE2's dynamic generic effect instancing path (<c>Metadata/Effects/Effect</c>),
    /// explicitly excluding permanent player/world attachments (<c>PermanentEffect</c>).
    /// </summary>
    public static bool IsDynamicGenericEffectMetadata(string? meta)
    {
        if (string.IsNullOrEmpty(meta)) return false;
        if (meta.Contains("PermanentEffect", StringComparison.OrdinalIgnoreCase)) return false;
        if (!meta.StartsWith("Metadata/Effects/Effect", StringComparison.OrdinalIgnoreCase)) return false;
        return meta.Length == "Metadata/Effects/Effect".Length
            || meta["Metadata/Effects/Effect".Length] is '@' or '/';
    }

    private static bool IsVisualHazardMetadata(string meta)
    {
        if (IsBenignVisualMetadata(meta)) return false;
        return ContainsAnyKeyword(meta, VisualHazardIndicators);
    }

    private static bool ContainsBenignLight(string value)
    {
        var idx = 0;
        while ((idx = value.IndexOf("Light", idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var after = idx + 5;
            if (after + 4 > value.Length
                || !value.AsSpan(after, 4).Equals("ning".AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            idx = after;
        }
        return false;
    }

    /// <summary>True for "/Monsters/" entities that aren't real fight targets (effects / player summons).</summary>
    public static bool IsNonCombatMonsterMetadata(string meta) =>
        meta.Contains("MonsterMods", StringComparison.Ordinal) ||
        meta.Contains("PlayerSummoned", StringComparison.Ordinal) ||
        meta.Contains("/Daemon/", StringComparison.Ordinal) ||
        meta.Contains("Invisible", StringComparison.Ordinal);

    private static bool IsNonCombat(string meta) => IsNonCombatMonsterMetadata(meta);

    /// <summary>Resolve a component address by name via EntityDetails → ComponentLookUp (StdBucket) → ComponentList.</summary>
    private nint ResolveComponent(nint entity, string name)
    {
        var details = Ptr(entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return 0;
        var idxMap = GetOrReadComponentIndexMap(details);
        if (!idxMap.TryGetValue(name, out var index) || index < 0)
            return 0;
        if (!_reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var compList)) return 0;
        var compCount = ((long)compList.Last - (long)compList.First) / 8;
        if (compCount is <= 0 or > 256 || index >= compCount) return 0;
        return Ptr(compList.First + (nint)(index * 8));
    }

    /// <summary>Read an entity's metadata path: EntityDetails(+0x08) → name StdWString(+0x08).</summary>
    private string ReadMetadata(nint entity)
    {
        var details = Ptr(entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return string.Empty;
        return ReadStdWString(details + Poe2.EntityDetails.Name);
    }

    private string ReadUiStdWString(nint addr)
    {
        if (!_reader.TryReadStruct<long>(addr + 0x10, out var len64) || len64 <= 0 || len64 > 512) return string.Empty;
        if (!_reader.TryReadStruct<long>(addr + 0x18, out var cap64) || cap64 < len64 || cap64 > 4096) return string.Empty;
        var len = (int)len64;
        string s;
        if (cap64 < 8)
            s = _reader.ReadStringUtf16(addr, len);
        else
        {
            var ptr = Ptr(addr);
            if (ptr == 0) return string.Empty;
            s = _reader.ReadStringUtf16(ptr, len);
        }
        if (s.Length == 0) return string.Empty;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '\n' or '\r' or '\t') continue;
            if (char.IsControl(c) || char.IsSurrogate(c)) return string.Empty;
        }
        return s;
    }

    private string ReadStdWString(nint addr)
    {
        if (!_reader.TryReadStruct<int>(addr + 0x10, out var len) || len <= 0 || len > 1024) return string.Empty;
        if (len < 8) return _reader.ReadStringUtf16(addr, len);
        var ptr = Ptr(addr);
        return ptr == 0 ? string.Empty : _reader.ReadStringUtf16(ptr, len);
    }

    /// <summary>Safe pointer read: 0 on failure or implausible (non-user-mode) value.</summary>
    private nint Ptr(nint addr)
    {
        if (!_reader.TryReadStruct<nint>(addr, out var p)) return 0;
        var u = (ulong)p;
        return (u < 0x10000 || u > 0x7FFFFFFFFFFF) ? 0 : p;
    }
}
