namespace POE2Radar.Core.Game;

/// <summary>
/// PoE2 memory offsets — the going-forward source of truth, sourced from the GameHelper2
/// <c>GameOffsets/</c> dump and validated against the live client where marked ✓.
///
/// <para>This is separate from the legacy PoE1-shaped <see cref="KnownOffsets"/> (which the
/// overlay still references and which is being migrated). As each PoE2 structure is validated
/// here, the corresponding overlay reader is rechained to use it.</para>
///
/// Markers: ✓ = confirmed against live PoE2; (GH2) = from GameHelper2, not yet live-checked.
/// </summary>
public static class Poe2
{
    /// <summary>Tile→world = 250, tile→grid = 23 ⇒ world/grid ratio ≈ 10.8696. ✓</summary>
    public const float WorldToGridRatio = 250f / 23f;

    /// <summary>Conservative network-bubble radius in grid units (GH2 uses 150). </summary>
    public const int NetworkBubbleGrid = 150;

    /// <summary>
    /// GameState root — found via the "Game States" AOB pattern (<see cref="AobPatterns"/>).
    /// Holds the array of game-state slots; one of them is InGameState.
    /// </summary>
    public static class GameState
    {
        public const int CurrentStatePtr = 0x10;  // ✓ StdVector — current state (was 0x08; shifted +0x08 on 2026-12-13)
        public const int States          = 0x50;  // ✓ inline array of 13 × StdTuple2D<IntPtr> (was 0x48; shifted +0x08)
        public const int StateSlotStride = 0x10;  // each slot is StdTuple2D<IntPtr> (ptr + extra)
        public const int StateSlotCount  = 13;
    }

    /// <summary>
    /// InGameState. Resolve it from <c>GameState.CurrentStatePtr</c> (StdVector @ +0x10): the
    /// vector's first element is the active state pointer when in-game. ✓ (matches States[] slot).
    /// </summary>
    public static class InGameState
    {
        public const int AreaInstanceData = 0x290; // ✓ → AreaInstance (validated: target holds the local player)
        public const int UiRoot           = 0x308; // ✓ → root UiElement (was 0x2F0; shifted +0x18 on 2026-12-13)
        public const int UiHoverElement   = 0x310;
        public const int Camera           = 0x328; // ✓ → Camera object (was 0x368; W2S @ +0x190, Zoom @ +0x518 confirmed)
        public const int WorldData        = 0x310; // (GH2-drift) → WorldData (area name + camera) — TBD
        public const int UiRootStructPtr  = 0x340; // (GH2-drift) reads 0 here — TBD
        public const int HoveredEntity    = 0;     // (probe-gated) IntPtr → hovered Entity; calibrate via Research --probe-hover
    }

    public static class UiRootStruct
    {
        public const int UiRootPtr = 0x5A8; // (GH2)
        public const int GameUiPtr = 0xBF0; // (GH2)
    }

    /// <summary>
    /// The big per-area container: area metadata, player, entity maps, terrain.
    /// <para>⚠ GameHelper2's internal offsets are DRIFTED in this build — confirmed by the live
    /// probe (PlayerInfo moved from GH2's 0xA00 to ~0x580; LocalPlayer at 0x5A0). The values
    /// marked (GH2-drift) below must be re-discovered (see <c>--find-entities</c> / <c>--find-terrain</c>).</para>
    /// </summary>
    public static class AreaInstance
    {
        public const int AreaInfoPtr      = 0x0A8;  // ✓ → AreaInfo; +0x00 → UTF-16 Code (was 0x0A0; validated 'G_Endgame_Town')
        public const int LocalPlayer      = 0x5E8;  // ✓ → player Entity (was 0x5A0; shifted +0x48 on 2026-12-13)
        public const int ServerDataPtr    = 0x5C8;  // ✓ heap ptr 0x20 before LocalPlayer (was 0x580; shifted +0x48)
        public const int AwakeEntities    = 0x750;  // ✓ StdMap of live entities (was 0x6C0; shifted +0x90)
        public const int SleepingEntities = 0x760;  // ✓ StdMap of sleeping/visual entities (was 0x6D0; shifted +0x90)
        public const int TerrainMetadata  = 0x940;  // ✓ TerrainStruct base (was 0x8A0; shifted +0xA0)
        public const int CurrentAreaLevel = 0x0CC;  // ✓ int — per-area level (was 0x0C4; shifted +0x08, validated 65)
        public const int CurrentAreaHash  = 0x12C;  // ✓ uint — per-area random hash (was 0x11C; shifted +0x10; +0x130 paired seed)
    }

    /// <summary>Entity StdMap conventions. Maps live at AreaInstance+0x750 (Awake) / +0x760 (Sleeping).</summary>
    public static class EntityList
    {
        public const int StdMapSize = 0x10; // each StdMap is {Head ptr, int Size, pad} = 16 bytes
        /// <summary>Entity ids below this are real entities; above are visuals/decorations (GH2 filter). ✓ confirmed live.</summary>
        public const uint VisualIdThreshold = 0x40000000;
        /// <summary>Dynamic generic Metadata/Effects/Effect instances carry id &gt;= 0xC0000000 (react == 0). ✓ confirmed live 2026-12-20.</summary>
        public const uint DynamicEffectIdThreshold = 0xC0000000;
    }

    /// <summary>std::map node: Left/Parent/Right ptrs, Color, IsNil byte, then Data{Key,Value} @ +0x20.</summary>
    public static class StdMapNode
    {
        public const int Left   = 0x00;
        public const int Parent = 0x08;
        public const int Right  = 0x10;
        public const int IsNil  = 0x19; // bool
        public const int Data   = 0x20; // Key (EntityNodeKey: uint id + pad = 8 bytes), then Value (IntPtr EntityPtr)
        public const int KeyId  = 0x20; // uint entity id
        public const int ValueEntityPtr = 0x28; // IntPtr
    }

    /// <summary>An Entity object.</summary>
    public static class Entity
    {
        public const int EntityDetailsPtr = 0x08; // ✓ → EntityDetails
        public const int ComponentList    = 0x10; // ✓ StdVector of component pointers (8-byte elems)
        public const int Id               = 0x80; // (GH2) uint  (read 0 for local player — revisit)
        public const int IsValid          = 0x84; // (GH2) byte; valid when bit0 clear
    }

    public static class EntityDetails
    {
        public const int Name              = 0x08; // ✓ StdWString — metadata path (e.g. Metadata/Characters/<Class>/<Variant>)
        public const int ComponentLookUpPtr = 0x28; // ✓ → ComponentLookUp
    }

    /// <summary>ComponentLookUp: a StdBucket of (NamePtr, Index) at +0x28; index → ComponentList[index].</summary>
    public static class ComponentLookUp
    {
        public const int NameAndIndexBucket = 0x28; // ✓ StdBucket; its Data StdVector starts here
        public const int EntryStride        = 0x10; // ✓ {IntPtr NamePtr; int Index; int pad}
    }

    // ── Components (offsets from the component object base) ───────────────────

    /// <summary>Life — ✓ re-validated live 2026-06-04 after the patch (980/980 HP, 427 mana, 274 ES).
    /// The vital blocks slid (each grew ~8 bytes): Health 0x1A8→0x1B0, Mana 0x1F8→0x208, ES 0x230→0x248.
    /// The VitalStruct's internal layout (Max@+0x2C, Current@+0x30) was UNCHANGED — only these
    /// per-vital offsets moved. (Prior build: 442/442 HP, 271 mana, 186/186 ES at 0x1A8/0x1F8/0x230.)</summary>
    public static class Life
    {
        public const int Owner        = 0x008; // ComponentHeader.EntityPtr (back-pointer to entity)
        public const int Health       = 0x1B0; // ✓ VitalStruct (was 0x1A8 pre-patch)
        public const int Mana         = 0x208; // ✓ VitalStruct (was 0x1F8 pre-patch)
        public const int EnergyShield = 0x248; // ✓ VitalStruct (was 0x230 pre-patch)
    }

    /// <summary>VitalStruct — ✓ (Max/Current confirmed). Reuse <see cref="VitalStruct"/> for reads.</summary>
    public static class Vital
    {
        public const int ReservedFlat = 0x10;
        public const int Regen        = 0x28;
        public const int Max          = 0x2C; // ✓
        public const int Current      = 0x30; // ✓
    }

    /// <summary>Render component. Byte setter: sub_1415B9C20 (IDA).</summary>
    public static class Render
    {
        public const int AlwaysShowHover      = 0x77;  // (IDA) byte — entity always highlights on hover
        public const int HideHover            = 0x78;  // (IDA) byte — entity never highlights
        public const int HideMiniLifeBar      = 0x79;  // (IDA) byte — hides in-game HP bar ✓
        public const int HideInfoDisplay      = 0x7A;  // (IDA) byte — hides info tooltip
        public const int NoSelectionBox       = 0x81;  // (IDA) byte — disables click targeting
        public const int DisableRendering     = 0x82;  // (IDA) byte — makes entity invisible
        public const int HideAllBuffVisuals   = 0x83;  // (IDA) byte — strips buff/debuff VFX
        public const int ForceOutline         = 0x85;  // (IDA) byte — force_outline_no_alphatest
        public const int HideTalismanIcon     = 0x7B;  // (IDA) byte — hides overhead icon
        public const int CurrentWorldPosition = 0x138; // ✓ Vector3 (X,Y,Z); grid = XY / WorldToGridRatio
        public const int ModelBounds          = 0x144; // candidate (3 floats right after world pos)
    }

    /// <summary>Player component — character name, cumulative XP, level, quest/waypoint bitsets.</summary>
    public static class PlayerComponent
    {
        public const int Name                 = 0x1B0; // ✓ StdWString
        public const int Experience           = 0x1E0; // ✓ uint32 cumulative XP (live validated 2026-12-30)
        public const int Level                = 0x20C; // ✓ byte (was 0x204; shifted +0x08 on 2026-12-13)
        public const int QuestFlagsVec        = 0x250; // ✓ StdVector<byte> quest flags bitset (504B live validated 2026-12-27)
        public const int UnlockedWaypointsVec = 0x268; // ✓ StdVector<byte> unlocked waypoints bitset (27B live validated 2026-12-27)
    }

    /// <summary>Camera object (at InGameState+0x328). Holds the WorldToScreen matrix.</summary>
    public static class Camera
    {
        // The matrix is stored duplicated (two identical 0x40-byte copies back-to-back); the first
        // copy is at +0x190 (was +0x1A0). Row-major Matrix4x4; screen = project(world * M).
        public const int WorldToScreenMatrix = 0x190; // ✓ (shifted -0x10 on 2026-12-13)
        public const int Zoom = 0x518; // ✓ float, == 1.0 confirmed (and verified via InfiniteZoom movss [rsi+0x518], xmm1)
    }

    /// <summary>MinimapIcon component — present on entities the game marks as map POIs (waypoints,
    /// checkpoints, league encounters…). <see cref="CompletedState"/> is an int the game flips when a
    /// repeatable encounter is finished: it then FADES the icon rather than removing it. ✓ validated
    /// live on an Expedition2Encounter — 0 while not-started/ready/active/looting, 1 after the reward
    /// was claimed. Read it live (don't cache the value): the component stays put; only the flag flips.</summary>
    public static class MinimapIcon
    {
        public const int CompletedState = 0x10; // ✓ int — 0 = active/shown, non-zero = completed/faded
    }

    /// <summary>ObjectMagicProperties component — monster/chest rarity.</summary>
    public static class ObjectMagicProperties
    {
        // ✓ validated live across 21 monsters (values 0 and 2 seen). Enum: 0=Normal,1=Magic,2=Rare,3=Unique.
        public const int Rarity = 0x144;
    }

    public static class ChestComponent
    {
        public const int InternalStructPtr       = 0x160;
        public const int InternalOpeningDestroys = 0x20;
        public const int InternalLarge           = 0x21;
        public const int InternalLocked          = 0x25;
        public const int OpenState               = 0x168;
    }

    /// <summary>Positioned component. Byte setter: sub_141CFE050, int setter: sub_141CFDAD0 (IDA).</summary>
    public static class Positioned
    {
        public const int ObjectSize  = 0x10;  // (IDA) byte — entity collision size
        public const int Team        = 0x16;  // (IDA) word — team id (1 = player)
        public const int Blocking    = 0x1A;  // (IDA) byte — blocks pathing
        public const int DoesNotPushWhenPushed = 0x21; // (IDA) byte
        public const int IgnoreBeingPushed     = 0x22; // (IDA) byte
        public const int PhaseThrough          = 0x1E; // (IDA) byte — phase_through_small_gaps_of_blocking_terrain
        public const int Scale       = 0x74;  // (IDA) float — visual scale (value/100 from .ot)
        // (GH2-probe) float radians facing angle; verify live via `POE2Radar.Research --probe-actor`
        public const int Rotation    = 0x1E8;
        // ✓ validated live: player (friendly) = 0x01, hostile MastodonBoss = 0x00.
        public const int Reaction    = 0x1E0;
        // ✓ Live-validated 2026-12-29 on G2_4_3 ForsakenSon@27 (20Hz azarian_deep_probe):
        // Boss heavy windups (e.g. 1.70s DoubleSlam / 1.90s LacerateFire) run with Actor.ActionFlags=0x400002
        // (casting bit 0x0080 clear!) while Positioned+0x280 holds the exact total action duration in seconds
        // and Positioned+0x28C ticks up at 30Hz (0.033s steps) until impact!
        public const int ActionDurationSec = 0x280;
        public const int ActionElapsedSec  = 0x28C;
    }

    /// <summary>
    /// Actor component (current skill cast / action state machine).
    /// ✓ Live-validated 2026-12-20 via 20Hz SwollenMillerBoss byte diff
    /// (<c>boss_probe_20261220_165355_SwollenMillerBoss.json</c>):
    /// ActionFlags=+0x2B0 (0x0080 casting bit; idle/move 0x00400002/0x00401002, cast 0x00401080),
    /// ActionSeq=+0x2CC (uint32 sequence counter), ElapsedSec=+0x2D0 (30Hz float stopwatch),
    /// SkillId=+0x2D4 (ushort/int active skill id).
    /// </summary>
    public static class ActorComponent
    {
        public const int ActionFlags          = 0x2B0; // ✓ uint32 bitflags (idle/move 0x00400002/0x00401002, cast 0x00401080)
        public const uint ActionFlagCastingBit = 0x0080u; // ✓ bit 7 set while entity is actively casting / attacking
        public const int ActionSeq            = 0x2CC; // ✓ uint32 action sequence counter (e.g. 0x40000001..0x40000007)
        public const int ElapsedSec           = 0x2D0; // ✓ float32 30Hz action stopwatch in seconds (0.033s steps)
        public const int SkillId              = 0x2D4; // ✓ uint16/int32 active skill id (e.g. 32825, 116, 32965)
        public const int StateReadStart       = ActionFlags; // 0x2B0
        public const int StateReadLength      = (SkillId + 4) - ActionFlags; // 0x28 contiguous bytes
        public const int ActorSkillsVec       = 0xB28; // ✓ StdVector<{ActorSkill*, Ctrl*}> (16B stride)
        public const int ActorSkillStride     = 0x10;
        public const int ActorSkillId         = 0x42;
        public const int ActorSkillActionTypePtr = 0x48; // ✓ -> ActionTypes.dat row (*+0x00 = UTF-16 name)
        public const int ActorSkillGeplPtr    = 0x58;
        public const int ActorSkillGeDetailsPtr = 0x70;
        public const int GeplGrantedEffectPtr = 0x00;
        public const int GeplLevel            = 0x10;
        public const int GeDetailsCastTimeMs  = 0x14;
        public const int DeployedObjectsVec   = 0xC48; // ✓ StdVector<DeployedObject> (24B stride)
        public const int DeployedObjectStride = 0x18;
        public const int DeployedObjectSkillId = 0x06;
        public const int DeployedObjectId     = 0x08;
        public const int DeployedObjectInstanceIdx = 0x14;

        // Legacy GH2-era offsets retained for diagnostic probing only (drifted in live PoE2 1.0.0c).
        public const int AnimationId          = SkillId;
        public const int CurrentActionPtr     = 0x0E0; // (legacy GH2-probe) IntPtr → ActionWrapper
    }

    /// <summary>Actor.CurrentAction target struct (ActionWrapper).</summary>
    public static class ActionWrapper
    {
        public const int SkillPtr          = 0x08;  // (GH2-probe) IntPtr → ActorSkill / GrantedEffectsPerLevel
        public const int TargetEntityPtr   = 0x10;  // (GH2-probe) IntPtr → target Entity (optional)
        public const int DestinationGrid   = 0x18;  // (GH2-probe) Vector2i / Vector2f target grid coordinates
        public const int ElapsedSec        = 0x24;  // (GH2-probe) float elapsed cast/attack time
        public const int TotalDurationSec  = 0x28;  // (GH2-probe) float total action duration
    }

    /// <summary>Monster component. Byte setter: sub_141CBA7F0 (IDA).</summary>
    public static class MonsterComponent
    {
        public const int IsBoss              = 0x27; // (IDA) byte
        public const int FlipEnabled         = 0x26; // (IDA) byte
        public const int DisableDefaultStats = 0x24; // (IDA) byte
    }

    /// <summary>Targetable component. Live-validated 2026-12-22 on G1_town (7/7 exact match):
    /// +0x69 == 1 on active Una/Waypoint/open AreaTransition #18, and == 0 on phase ghosts UnaAfterIronCount/UnaVisitedAct2 and closed gates #16/#17.
    /// (Legacy IDA .ot setter offset 0x18 pointed into the runtime vtable pointer 0x7FF7..., always reading non-zero.)</summary>
    public static class Targetable
    {
        public const int Attackable     = 0x17; // (IDA .ot) byte
        public const int IsTargetable   = 0x69; // ✓ live validated 2026-12-22 (1 = targetable/interactive, 0 = hidden/closed)
        public const int ForceTarget    = 0x19; // (IDA .ot) byte
        public const int NoHighlight    = 0x1A; // (IDA .ot) byte
    }

    /// <summary>Pathfinding component. Int setter: sub_141CBD6E0 (IDA).</summary>
    public static class PathfindingComponent
    {
        public const int BaseSpeed       = 0xEC; // (IDA) int — movement speed
        public const int AvoidOthers     = 0xD0; // (IDA) byte
        public const int Flying          = 0xE5; // (IDA) byte
        public const int MaintainHeight  = 0xE8; // (IDA) byte
    }

    /// <summary>AreaTransition component. Float setter: sub_141CD2AA0 (IDA); WorldAreaPtr live-validated 2026-12-21.</summary>
    public static class AreaTransitionComponent
    {
        public const int GracePeriod    = 0x18; // (IDA) float
        public const int TeleportDelay  = 0x1C; // (IDA) float
        public const int WorldAreaPtr   = 0x48; // ✓ live validated -> destination WorldArea row (+0x00 Code UTF-16 ptr, +0x08 Name UTF-16 ptr)
    }

    public static class WorldAreaRow
    {
        public const int CodePtr     = 0x00;
        public const int NamePtr     = 0x08;
        public const int Act         = 0x10;
        public const int IsTown      = 0x14;
        public const int HasWaypoint = 0x15;
    }

    public static class WorldScreen
    {
        public const int MapControlChildIdx       = 0;
        public const int MapPinsContainerChildIdx = 2;
        public const int HeaderChildIdx           = 3;
        public const int ActButtonsLayoutChildIdx = 2;
        public const int QuestPanelChildIdx       = 7;
        public const int QuestListChildIdx        = 1;
        public const int QuestSelectorChildIdx    = 2;
        public const int PinAreaRowPtr            = 0x2E8;
        public const int PinKind                  = 0x330;
        public const uint PinKindSubIcon          = 1u;
        public const uint PinWaypointUnlockedFlag = 0x08000000u;
    }

    /// <summary>InteractionAction component. Byte/Int/Float setters (IDA).</summary>
    public static class InteractionActionComponent
    {
        public const int DistanceOverride        = 0x1C2; // (IDA) byte
        public const int ConsoleDistanceOverride = 0x1C3; // (IDA) byte
        public const int ForceHumanForm          = 0x1BF; // (IDA) byte
        public const int MinionsCanInteract      = 0x1CA; // (IDA) byte
        public const int InteractionDuration     = 0x1E4; // (IDA) float
    }

    /// <summary>Animated component. Byte setter: sub_141CC9620 (IDA).</summary>
    public static class AnimatedComponent
    {
        public const int ContinueAnimations       = 0xC1; // (IDA) byte
        public const int SerialiseAnimProgress     = 0xC2; // (IDA) byte
        public const int AlwaysInterpolateBearing  = 0xC4; // (IDA) byte
    }

    /// <summary>Transitionable component. Int setter: sub_141D290F0 (IDA).</summary>
    public static class TransitionableComponent
    {
        public const int NumStates                = 0xB0; // (IDA) byte (2-127)
        public const int TransitionOnDamageTaken  = 0xB1; // (IDA) byte
    }

    /// <summary>NPC component. Byte setter: sub_141CBEFD0 (IDA).</summary>
    public static class NpcComponent
    {
        public const int MarkerEnabled     = 0x20; // (IDA) byte
    }

    /// <summary>Sockets component. Internal struct — not exposed via .ot scripts.</summary>
    public static class SocketsComponent
    {
        public const int SocketSlotsBegin = 0x30; // (IDA) StdVector of socket slot pointers
        public const int SocketSlotsEnd   = 0x38; // (IDA)
        public const int LinkedGroupBegin = 0x60; // (IDA) link group data
    }

    /// <summary>Quality component. sub_140A40630 (IDA).</summary>
    public static class QualityComponent
    {
        public const int QualityValue = 0x370; // (IDA) byte — item quality %
    }

    /// <summary>Charges component (flasks/items). Int setter: sub_142577A10 (IDA).</summary>
    public static class ChargesComponent
    {
        public const int InternalStructPtr     = 0x10;
        public const int CurrentCharges        = 0x18;
        public const int InternalMaxCharges    = 0x10;
        public const int InternalChargesPerUse = 0x18;
        public const int MaxCharges            = InternalMaxCharges;
        public const int ChargesPerUse         = InternalChargesPerUse;
        public const int ChargesPerUseBase     = 0x1C;
    }

    /// <summary>
    /// TerrainStruct (base at AreaInstance+0x8A0). Validated live: TotalTiles (54,48) → 2592 tiles
    /// (matches TileDetails count); walkable grid 685584 bytes; BytesPerRow 621 → cellsPerRow 1242;
    /// grid 1242×1104 = (54×23)×(48×23). PoE2 has FOUR grid layers (0xD0/0xE8/0x100/0x118), so
    /// BytesPerRow sits at 0x130 — not GH2's 0x100.
    /// </summary>
    public static class Terrain
    {
        public const int TotalTiles        = 0x18;  // ✓ StdTuple2D<long> (tilesX, tilesY)
        public const int TileDetailsPtr    = 0x28;  // ✓ StdVector of TileStructure (0x38 bytes)
        public const int GridWalkableData  = 0xD0;  // ✓ StdVector — packed walkable grid bytes
        public const int GridLandscapeData = 0xE8;  // ✓ StdVector
        public const int GridLayer3        = 0x100; // ✓ StdVector (extra PoE2 layer)
        public const int GridLayer4        = 0x118; // ✓ StdVector (extra PoE2 layer)
        public const int BytesPerRow       = 0x130; // ✓ int (621 live) — cellsPerRow = ×2
        public const int TileGridCells     = 23;    // tile = 23×23 grid cells
    }

    /// <summary>One entry in Terrain.TileDetailsPtr (0x38 bytes). ✓ validated (TgtPath gives tile names).</summary>
    public const int TileStructureSize = 0x38;
    public static class TileStructure
    {
        public const int SubTileDetailsPtr = 0x00; // pointer
        public const int TgtFilePtr        = 0x08; // ✓ → TgtFileStruct
        public const int TileHeight        = 0x30; // short
        public const int RotationSelector  = 0x36; // byte
    }

    public static class TgtFileStruct
    {
        public const int TgtPath = 0x08; // ✓ StdWString — full tile .tdt path (e.g. .../Feature/arena_01.tdt)
    }

    // ── Map UI — GH2, not yet live-checked ──
    public static class ImportantUi
    {
        public const int MapParentPtr = 0x738; // (GH2) from UiRoot/GameUi
    }

    public static class MapParent
    {
        public const int LargeMapPtr = 0x50; // (GH2)
        public const int MiniMapPtr  = 0x58; // (GH2)
    }

    /// <summary>
    /// MapUiElement (large map + minimap share this class/vtable). ✓ validated live 2026-12-13:
    /// exactly two elements carry DefaultShift=(0,-20) with Zoom=0.55/1.0. Shifted -0x18 from prior build
    /// (matching UiElement.Flags 0x180→0x168): Shift→DefaultShift = 8, DefaultShift→Zoom = 0x38.
    /// </summary>
    public static class MapUiElement
    {
        public const int Shift        = 0x350; // ✓ StdTuple2D<float> (was 0x368; -0x18)
        public const int DefaultShift = 0x358; // ✓ StdTuple2D<float> (0,-20) (was 0x370; -0x18)
        public const int Zoom         = 0x390; // ✓ float (0.55 / 1.0 live) (was 0x3A8; -0x18)
    }

    /// <summary>UiElement base — ✓ validated live 2026-12-13 (Flags 0x180→0x168, -0x18).</summary>
    public static class UiElement
    {
        public const int Self           = 0x08;  // ✓ self pointer
        public const int Children       = 0x10;  // ✓ StdVector of child UiElement pointers
        public const int ElementName    = 0x98;  // ✓ StdWString (e.g. "HUD", "quest_display", "label_title")
        public const int Parent         = 0xB8;  // ✓ parent UiElement pointer (validated 334/334 live 2026-12-18)
        public const int Flags          = 0x168; // ✓ uint; IsVisibleLocal = bit 0x0B (0x502EF1 vs 0x5026F1, xor=0x800)
        public const int FlagVisibleBit = 0x0B;  // ✓ visible bit (set when shown)
    }

    /// <summary>
    /// UiElement text &amp; screen-rect offsets plus UiRoot panel indices for NPC dialog / quest tracker.
    /// Validated live 2026-12-18 via POE2Radar.Research --probe-ui:
    /// TextStdWString=+0x358, Pos=(+0x100,+0x104) in screen px, Size=(+0x270,+0x274) in screen px,
    /// QuestTrackerPanelIndex=7 ("quests_display_pages_root" -> "quest_display").
    /// NpcDialogPanelIndex remains -1 until probed while an NPC dialog window is open.
    /// </summary>
    public static class UiElementTextAndRect
    {
        public const int TextStdWString         = 0x358; // ✓ live validated on labels, chat, menu buttons
        public const int PosX                   = 0x100; // ✓ live validated (screen pixels relative to parent)
        public const int PosY                   = 0x104; // ✓ live validated
        public const int ScrollOffsetY          = 0x10C;
        public const int Width                  = 0x270; // ✓ live validated (screen pixels)
        public const int Height                 = 0x274; // ✓ live validated
        public const int Scale                  = 0;     // Pos/Size are already scaled pixels; keep 0 (1.0x)
        public const int SanctumHudPanelIndex          = 13;    // ✓ live validated 2026-12-30 (UiRoot[13], Trial of the Sekhemas Honour/Water/Keys/Afflictions HUD)
        public const int WorldScreenPanelIndex  = 23;    // ✓ live validated 2026-12-26 (rootChildIndex=23, "WorldScreen" World Map / Waypoint panel)
        public const int NpcDialogPanelIndex    = 24;    // ✓ live validated 2026-12-18 (rootChildIndex=24, NPC "Una" dialog)
        public const int PassiveTreePanelIndex         = 25;    // ✓ live validated 2026-12-21 (rootChildIndex=25, "天賦技能")
        public const int PassiveCanvasChildIdx         = 2;     // ✓ live validated 2026-12-21 (UiRoot[25].2, pos=Pan, +0x108/+0x10C=Pivot, +0x118=Zoom, size=37115x37150)
        public const int PassiveCanvasEffectiveScaleOff = 0x0F8; // ✓ live validated 2026-12-21 (float uiToClient*Zoom, e.g. 0.675*0.16=0.108)
        public const int PassiveCanvasPivotXOff        = 0x108; // ✓ live validated 2026-12-21 (float 18557.875 == Width/2, world (0,0) canvas anchor X)
        public const int PassiveCanvasPivotYOff        = 0x10C; // ✓ live validated 2026-12-21 (float 18575.045 == Height/2, world (0,0) canvas anchor Y)
        public const int PassiveCanvasZoomOff          = 0x118; // ✓ live validated 2026-12-21 (float 0.160 at default zoom)
        public const int InventoryPanelIndex           = 36;    // ✓ live validated 2026-12-24 (UiRoot[36], "背包", client_area=[36.2], 12x5 grid=[36.5.39], gold=[36.5.6.1])
        public const int StashPanelIndex               = 37;    // ✓ live validated 2026-12-27 (UiRoot[37], "倉庫")
        public const int VendorSellWindowIndex         = 38;    // ✓ live validated 2026-12-27 (UiRoot[38], "商人" NPC trade/sell/disenchant panel)
        public const int AchievementToastPanelIndex    = 46;    // ✓ live validated 2026-12-30 (UiRoot[46], non-blocking "Achievement Complete!" / "成就達成" toast)
        public const int SkillsPanelIndex              = 50;    // ✓ live validated 2026-12-26 (UiRoot[50], "技能", support cap=[50.2.0.0], rows=[50.2.0.1.1.0])
        public const int SanctumRelicAltarPanelIndex   = 54;    // ✓ live validated 2026-12-30 (UiRoot[54], "聖物祭壇" Trial of the Sekhemas Relic Altar)
        public const int GemCutSkillPanelIndex         = 57;    // ✓ live validated 2026-12-26 (UiRoot[57], "寶石切割 / 技能寶石")
        public const int GemCutSupportPanelIndex       = 58;    // ✓ live validated 2026-12-26 (UiRoot[58], "寶石切割 / 輔助寶石")
        public const int GemCutSpiritPanelIndex        = 59;    // ✓ live validated 2026-12-26 (UiRoot[59], "寶石切割 / 精魂技能寶石")
        public const int AscendancySelectPanelIndex    = 64;    // ✓ live validated 2026-12-30 (UiRoot[64], "Choose your Ascendancy Class" Altar of Ascendancy)
        public const int QuestRewardPanelIndex         = 67;    // ✓ live validated 2026-12-26 (UiRoot[67], "獎勵" / "請選擇一個獎勵" / "Select One Reward")
        public const int NpcBuyWindowIndex             = 86;    // ✓ live validated 2026-12-24 (UiRoot[86], "NPCBuyWindow" vendor buy/sell panel)
        public const int SanctumEnterPanelIndex        = 90;    // ✓ live validated 2026-12-30 (UiRoot[90], active Trial of the Sekhemas "Enter" / "Test of Strength" panel)
        public const int SanctumTrialResultPanelIndex  = 92;    // ✓ live validated 2026-12-30 (UiRoot[92], "絲克瑪試煉失敗" Trial of the Sekhemas failure overlay)
        public const int HudPanelIndex          = 103;   // ✓ live validated 2026-12-21 (UiRoot[103] -> available_points_button / num_points / HUDRight)
        public const int UiImageIconHolderOff   = 0x240; // ✓ live validated 2026-12-26 (ptr to icon path struct on skills_bar, skills_list, GemCut cards)
        public const int UiImagePathPtrOff      = 0x08;  // ✓ live validated 2026-12-26 (UTF-16 Art/...dds path inside *(el + 0x240))
        public const int QuestTrackerPanelIndex = 7;     // ✓ live validated (rootChildIndex=7 quests_display_pages_root)
        public const int ResurrectPanelIndex    = -1;    // dynamic visible UiRoot scan when dead; set >= 0 if pinned
    }

    /// <summary>
    /// Quest state offsets on ServerData. Gated by 0 (= uncalibrated until live-probed in-zone via POE2Radar.Research).
    /// </summary>
    public static class QuestStateOffsets
    {
        public const int ServerDataQuestStatesMap = 0;
    }

    public static class PersistentServerData
    {
        public const int RealServerDataVec = 0x48;
        public const int PlayerInventoriesVec = 0x320;
        public const int InventoryEntryStride = 0x18;
        public const int InventorySlotIdOffset = 0x00;
        public const int InventoryPtrOffset = 0x08;
    }

    public static class InventorySlotIds
    {
        public const int MainBackpack = 1;
        public const int BodyArmour = 2;
        public const int MainHand = 3;
        public const int OffHand = 4;
        public const int Helm = 5;
        public const int Amulet = 6;
        public const int Ring1 = 8;
        public const int Ring2 = 7;
        public const int Gloves = 9;
        public const int Boots = 10;
        public const int Belt = 11;
        public const int Flasks = 12;
        public const int Cursor = 13;
        public const int Weapon2Main = 15;
        public const int Weapon2Off = 16;
        public const int SkillGems = 47;
    }

    public static class ServerInventory
    {
        public const int TotalBoxesX = 0x150;
        public const int TotalBoxesY = 0x154;
        public const int GridCellsVec = 0x170;
        public const int ItemsMapHead = 0x188;
        public const int ItemsMapSize = 0x190;
    }

    public static class ServerInventorySlot
    {
        public const int ItemEntityPtr = 0x00;
        public const int MinX = 0x08;
        public const int MinY = 0x0C;
        public const int MaxX = 0x10;
        public const int MaxY = 0x14;
        public const int ServerSlotId = 0x18;
    }

    public static class UiInventoryItem
    {
        public const int ItemEntityPtr = 0x4E0;
    }

    public static class BaseComponent
    {
        public const int InternalStructPtr = 0x10;
        public const int VisualIdentityPtr = 0x18;
        public const int InternalCellWidth = 0x10;
        public const int InternalCellHeight = 0x11;
        public const int InternalDisplayName = 0x30;
    }

    public static class StackComponent
    {
        public const int StackSize = 0x18;
    }

    public static class ModsComponent
    {
        public const int ImplicitModsVec = 0x18;
        public const int IsIdentified = 0x90;
        public const int Rarity = 0x94;
        public const int ExplicitModsVec = 0xB8;
        public const int ItemLevel = 0x240;
        public const int RequiredLevel = 0x244;
        public const int ModEntryStride = 0x40;
        public const int ModValuesVec = 0x00;
        public const int ModDatRowPtr = 0x28;
    }

    public static class SkillGemComponent
    {
        public const int Level = 0x24;
    }

    public static class StatsComponent
    {
        public const int InnerStatsPtr = 0x1C8;
        public const int StatsVectorOffset = 0x0F8;
        public const int EntryStride = 0x08;
    }

    public static class KnownStatIds
    {
        public const int CharacterLevel = 1;
        public const int EvasionChancePct = 31;
        public const int FireResistance = 140;
        public const int ColdResistance = 142;
        public const int LightningResistance = 144;
        public const int ChaosResistance = 146;
        public const int MaxLife = 240;
        public const int MaxMana = 241;
        public const int MaxEnergyShield = 242;
        public const int ArmourRating = 357;
        public const int Dexterity = 562;
        public const int Intelligence = 565;
        public const int Strength = 568;
        public const int EstimatedPhysDamageReductionPct = 733;
        public const int BlockChancePct = 941;
        public const int MaxSpirit = 27453;
    }

    public static class BuffsComponent
    {
        public const int ActiveBuffsVec = 0x160;
        public const int BuffDefinitionPtr = 0x08;
        public const int BuffMaxTime = 0x18;
        public const int BuffTimeLeft = 0x1C;
        public const int BuffCharges = 0x3E;
    }
}
