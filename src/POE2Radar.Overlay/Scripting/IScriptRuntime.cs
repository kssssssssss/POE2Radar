using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core.Agent;
using POE2Radar.Core.Game;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Input;

namespace POE2Radar.Overlay.Scripting;

public sealed record MinionSnapshotInfo(
    string OwnerCharacterId,
    bool OwnerVerified,
    string ObservationState, // Unknown | Verified | Simulated
    int ActivePersistentCount,
    int ActiveTemporaryCount,
    int PlannedPersistentCap,
    int DeadRespawningCount,
    int UnverifiedFriendlyCount,
    int TotalMinionDamageDealt,
    int MinionAttackTicks,
    bool MinionsActivelyAttacking,
    int CorpsesNearby,
    IReadOnlyList<POE2Radar.Core.BuildEngine.MinionUnitStatus>? Units = null);

/// <summary>
/// Thread-safe snapshot of live game state consumed by the ScriptEngine worker thread.
/// </summary>
public sealed record ScriptGameSnapshot(
    bool InGame,
    bool IsFocused,
    string AreaCode,
    int AreaLevel,
    uint AreaHash,
    bool MapVisible,
    NumVec2 PlayerGrid,
    Vector3 PlayerWorld,
    string PlayerName,
    int PlayerLevel,
    Poe2Live.Vitals? Vitals,
    IReadOnlyList<Poe2Live.EntityDot> Entities,
    IReadOnlyList<Poe2Live.Landmark> Landmarks,
    Poe2Live.TerrainData? Terrain,
    int ExploredCount,
    Func<int, int, bool> IsCellExplored,
    float[]? CameraMatrix,
    int WindowX,
    int WindowY,
    int WindowWidth,
    int WindowHeight,
    Poe2Live.NpcDialogInfo? NpcDialog = null,
    IReadOnlyList<Poe2Live.QuestEntry>? Quests = null,
    Poe2Live.ResurrectDialogInfo? ResurrectDialog = null,
    Poe2Live.ProgressionUiInfo? ProgressionUi = null,
    IReadOnlyList<Poe2Live.GroundLabelInfo>? GroundLabels = null,
    DateTime? CapturedAtUtc = null,
    MinionSnapshotInfo? Minions = null,
    IReadOnlyList<Poe2Live.UnknownVisualSample>? RecentUnknownVisuals = null,
    IReadOnlyList<POE2Radar.Core.Domain.GroundHazard>? ExternalHazards = null,
    Poe2Live.ModalOverlayInfo? ModalOverlay = null,
    nint HoveredEntityAddress = 0,
    IReadOnlyList<Poe2Live.TilePathEntry>? TilePaths = null,
    Poe2Live.InventoryUiInfo? InventoryUi = null,
    PersistentInventorySnapshot? PersistentInventory = null,
    CharacterMemorySnapshot? CharacterMemory = null,
    WorldMapSnapshot? WorldMap = null,
    ZoneFloorGraphSnapshot? FloorGraph = null,
    POE2Radar.Core.Domain.SessionTelemetrySnapshot? Telemetry = null,
    SanctumHudSnapshot? SanctumHud = null);

/// <summary>
/// Input backend abstraction so ScriptEngine can drive SendInputNative in production
/// and record/verify actions safely in dry-run or automated tests.
/// </summary>
public interface IScriptInput
{
    InputCapabilities Capabilities => InputCapabilities.Virtual;
    void KeyDown(ushort vk);
    void KeyUp(ushort vk);
    void Tap(ushort vk, int holdMs, CancellationToken ct);
    void MouseMove(int screenX, int screenY);
    void MouseDown(MouseButton button);
    void MouseUp(MouseButton button);
    void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct);
    void ReleaseAll();
}

internal sealed class NativeScriptInput : IScriptInput
{
    public static readonly NativeScriptInput Instance = new();
    public InputCapabilities Capabilities => InputCapabilities.Foreground(restoreCursor: false);
    public void KeyDown(ushort vk) => SendInputNative.KeyDown(vk);
    public void KeyUp(ushort vk) => SendInputNative.KeyUp(vk);
    public void Tap(ushort vk, int holdMs, CancellationToken ct) => SendInputNative.Tap(vk, holdMs, ct);
    public void MouseMove(int screenX, int screenY) => SendInputNative.MouseMove(screenX, screenY);
    public void MouseDown(MouseButton button) => SendInputNative.MouseDown(button);
    public void MouseUp(MouseButton button) => SendInputNative.MouseUp(button);
    public void MouseClick(int screenX, int screenY, MouseButton button, int holdMs, CancellationToken ct)
        => SendInputNative.MouseClick(screenX, screenY, button, holdMs, ct);
    public void ReleaseAll() => SendInputNative.ReleaseAll();
}

/// <summary>
/// Runtime bridge connecting ScriptEngine to live RadarApp state and overlay feedback.
/// </summary>
public interface IScriptRuntime
{
    ScriptGameSnapshot GetSnapshot();
    IScriptInput Input { get; }
    IClock Clock => SystemClock.Instance;
    bool AutoRulesEnabled { get; set; }
    void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label);
    void SetScriptLookahead((int X, int Y)? lookahead) { }
    void RequestTerrainRefresh() { }
    void ClearClipboard() { }
    string? ReadClipboardText() => null;
    void SetClipboardText(string text) { }
}
