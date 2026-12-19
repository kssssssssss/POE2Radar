using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NumVec2 = System.Numerics.Vector2;
using GameVec3 = POE2Radar.Core.Game.Vector3;
using POE2Radar.Core.Domain;
using POE2Radar.Core.Game;
using POE2Radar.Core.Pathfinding;
using POE2Radar.Core.Time;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Simulation;

public static class TerrainRle
{
    public static string Encode(byte[] walkable)
    {
        ArgumentNullException.ThrowIfNull(walkable);
        if (walkable.Length == 0)
            return string.Empty;

        var sb = new StringBuilder(Math.Max(16, walkable.Length / 16));
        byte current = walkable[0];
        int run = 1;

        for (int i = 1; i < walkable.Length; i++)
        {
            byte b = walkable[i];
            if (b == current)
            {
                run++;
                continue;
            }

            AppendRun(sb, current, run);
            current = b;
            run = 1;
        }

        AppendRun(sb, current, run);
        return sb.ToString();
    }

    public static byte[] Decode(string rle, int expectedLength)
    {
        if (expectedLength < 0)
            throw new ArgumentOutOfRangeException(nameof(expectedLength), "Expected length must be non-negative.");
        if (expectedLength == 0)
            return Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(rle))
            throw new FormatException($"Empty RLE payload for expected length {expectedLength}.");

        var result = new byte[expectedLength];
        int pos = 0;
        var span = rle.AsSpan();

        while (span.Length > 0)
        {
            int comma = span.IndexOf(',');
            ReadOnlySpan<char> token;
            if (comma >= 0)
            {
                token = span[..comma];
                span = span[(comma + 1)..];
            }
            else
            {
                token = span;
                span = ReadOnlySpan<char>.Empty;
            }

            token = token.Trim();
            if (token.IsEmpty) continue;

            int colon = token.IndexOf(':');
            if (colon <= 0 || colon >= token.Length - 1)
                throw new FormatException($"Invalid RLE token '{token}'.");

            if (!byte.TryParse(token[..colon], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte val) ||
                !int.TryParse(token[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) ||
                count < 0)
            {
                throw new FormatException($"Invalid RLE run '{token}'.");
            }

            if ((long)pos + count > expectedLength)
                throw new FormatException($"RLE decoded length exceeds expected {expectedLength}.");

            if (count > 0)
            {
                result.AsSpan(pos, count).Fill(val);
                pos += count;
            }
        }

        if (pos != expectedLength)
            throw new FormatException($"RLE decoded {pos} bytes, expected {expectedLength}.");

        return result;
    }

    private static void AppendRun(StringBuilder sb, byte val, int count)
    {
        if (sb.Length > 0) sb.Append(',');
        sb.Append(val).Append(':').Append(count);
    }
}

internal static class SnapshotJsonModels
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public sealed class HeaderLine
    {
        public string Type { get; set; } = "header";
        public int Version { get; set; } = 1;
        public string? Session { get; set; }
        public DateTime RecordedAtUtc { get; set; }
    }

    public sealed class FrameLine
    {
        public string Type { get; set; } = "frame";
        public int Seq { get; set; }
        public long T { get; set; }
        public bool InGame { get; set; }
        public bool IsFocused { get; set; }
        public string AreaCode { get; set; } = "";
        public int AreaLevel { get; set; }
        public uint AreaHash { get; set; }
        public bool MapVisible { get; set; }
        public float[] PlayerGrid { get; set; } = [0f, 0f];
        public float[] PlayerWorld { get; set; } = [0f, 0f, 0f];
        public string PlayerName { get; set; } = "";
        public int PlayerLevel { get; set; }
        public VitalsDto? Vitals { get; set; }
        public List<EntityDto>? Entities { get; set; }
        public List<LandmarkDto>? Landmarks { get; set; }
        public int? TerrainWidth { get; set; }
        public int? TerrainHeight { get; set; }
        public string? TerrainRle { get; set; }
        public int ExploredCount { get; set; }
        public float[]? CameraMatrix { get; set; }
        public int[] Window { get; set; } = [0, 0, 0, 0];
        public NpcDialogDto? NpcDialog { get; set; }
        public List<QuestDto>? Quests { get; set; }
    }

    public sealed class VitalsDto
    {
        public int HpCur { get; set; }
        public int HpUnreserved { get; set; }
        public int ManaCur { get; set; }
        public int ManaUnreserved { get; set; }
        public int EsCur { get; set; }
        public int EsUnreserved { get; set; }
    }

    public sealed class EntityDto
    {
        public uint Id { get; set; }
        public long Address { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Wx { get; set; }
        public float Wy { get; set; }
        public float Wz { get; set; }
        public string Category { get; set; } = "Other";
        public string Metadata { get; set; } = "";
        public int HpCur { get; set; }
        public int HpMax { get; set; }
        public bool Poi { get; set; }
        public byte Reaction { get; set; }
        public string Rarity { get; set; } = "NonMonster";
        public bool Opened { get; set; }
        public bool IsBoss { get; set; }
        public bool IsTargetable { get; set; } = true;
        public bool IsLocked { get; set; }
        public bool IsLarge { get; set; }
        public float Scale { get; set; } = 1f;
        public int BaseSpeed { get; set; } = -1;
        public string League { get; set; } = "None";
        public bool IconComplete { get; set; }
        public bool HasQuestMarker { get; set; }
    }

    public sealed class LandmarkDto
    {
        public string Name { get; set; } = "";
        public string Path { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public int TileCount { get; set; }
    }

    public sealed class UiNodeDto
    {
        public long Address { get; set; }
        public string Text { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
        public bool Visible { get; set; }
        public int Depth { get; set; }
    }

    public sealed class NpcDialogDto
    {
        public bool IsOpen { get; set; }
        public string Title { get; set; } = "";
        public float CanvasWidth { get; set; }
        public float CanvasHeight { get; set; }
        public List<UiNodeDto>? Options { get; set; }
    }

    public sealed class QuestDto
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Detail { get; set; } = "";
        public int State { get; set; }
        public bool Completed { get; set; }
    }
}

public sealed class SnapshotRecorder : IDisposable
{
    private readonly TextWriter _writer;
    private readonly bool _leaveOpen;
    private readonly object _lock = new();
    private readonly HashSet<uint> _recordedTerrainHashes = new();
    private int _frameCount;
    private bool _disposed;

    public int FrameCount
    {
        get
        {
            lock (_lock) return _frameCount;
        }
    }

    public SnapshotRecorder(string filePath, string? sessionName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _writer = new StreamWriter(filePath, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _leaveOpen = false;
        WriteHeader(sessionName);
    }

    public SnapshotRecorder(TextWriter writer, bool leaveOpen = true, string? sessionName = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _leaveOpen = leaveOpen;
        WriteHeader(sessionName);
    }

    private void WriteHeader(string? sessionName)
    {
        var header = new SnapshotJsonModels.HeaderLine
        {
            Version = 1,
            Session = sessionName,
            RecordedAtUtc = DateTime.UtcNow,
        };
        _writer.WriteLine(JsonSerializer.Serialize(header, SnapshotJsonModels.SerializerOptions));
        _writer.Flush();
    }

    public void Record(ScriptGameSnapshot snapshot, long virtualTimeMs)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            int seq = _frameCount++;
            string? terrainRle = null;
            int? terrainW = null;
            int? terrainH = null;

            if (snapshot.Terrain is { } terrain && _recordedTerrainHashes.Add(snapshot.AreaHash))
            {
                terrainW = terrain.Width;
                terrainH = terrain.Height;
                terrainRle = TerrainRle.Encode(terrain.Walkable);
            }

            var frame = new SnapshotJsonModels.FrameLine
            {
                Seq = seq,
                T = virtualTimeMs,
                InGame = snapshot.InGame,
                IsFocused = snapshot.IsFocused,
                AreaCode = snapshot.AreaCode,
                AreaLevel = snapshot.AreaLevel,
                AreaHash = snapshot.AreaHash,
                MapVisible = snapshot.MapVisible,
                PlayerGrid = [snapshot.PlayerGrid.X, snapshot.PlayerGrid.Y],
                PlayerWorld = [snapshot.PlayerWorld.X, snapshot.PlayerWorld.Y, snapshot.PlayerWorld.Z],
                PlayerName = snapshot.PlayerName,
                PlayerLevel = snapshot.PlayerLevel,
                Vitals = snapshot.Vitals is { } v
                    ? new SnapshotJsonModels.VitalsDto
                    {
                        HpCur = v.HpCur,
                        HpUnreserved = v.HpUnreserved,
                        ManaCur = v.ManaCur,
                        ManaUnreserved = v.ManaUnreserved,
                        EsCur = v.EsCur,
                        EsUnreserved = v.EsUnreserved,
                    }
                    : null,
                Entities = snapshot.Entities.Count > 0
                    ? snapshot.Entities.Select(e => new SnapshotJsonModels.EntityDto
                    {
                        Id = e.Id,
                        Address = e.Address,
                        X = e.Grid.X,
                        Y = e.Grid.Y,
                        Wx = e.World.X,
                        Wy = e.World.Y,
                        Wz = e.World.Z,
                        Category = e.Category.ToString(),
                        Metadata = e.Metadata,
                        HpCur = e.HpCur,
                        HpMax = e.HpMax,
                        Poi = e.Poi,
                        Reaction = e.Reaction,
                        Rarity = e.Rarity.ToString(),
                        Opened = e.Opened,
                        IsBoss = e.IsBoss,
                        IsTargetable = e.IsTargetable,
                        IsLocked = e.IsLocked,
                        IsLarge = e.IsLarge,
                        Scale = e.Scale,
                        BaseSpeed = e.BaseSpeed,
                        League = e.League.ToString(),
                        IconComplete = e.IconComplete,
                        HasQuestMarker = e.HasQuestMarker,
                    }).ToList()
                    : null,
                Landmarks = snapshot.Landmarks.Count > 0
                    ? snapshot.Landmarks.Select(l => new SnapshotJsonModels.LandmarkDto
                    {
                        Name = l.Name,
                        Path = l.Path,
                        X = l.Center.X,
                        Y = l.Center.Y,
                        TileCount = l.TileCount,
                    }).ToList()
                    : null,
                TerrainWidth = terrainW,
                TerrainHeight = terrainH,
                TerrainRle = terrainRle,
                ExploredCount = snapshot.ExploredCount,
                CameraMatrix = snapshot.CameraMatrix,
                Window = [snapshot.WindowX, snapshot.WindowY, snapshot.WindowWidth, snapshot.WindowHeight],
                NpcDialog = snapshot.NpcDialog is { IsOpen: true } dlg
                    ? new SnapshotJsonModels.NpcDialogDto
                    {
                        IsOpen = true,
                        Title = dlg.Title,
                        CanvasWidth = dlg.CanvasWidth,
                        CanvasHeight = dlg.CanvasHeight,
                        Options = dlg.Options.Select(o => new SnapshotJsonModels.UiNodeDto
                        {
                            Address = o.Address,
                            Text = o.Text,
                            X = o.X,
                            Y = o.Y,
                            Width = o.Width,
                            Height = o.Height,
                            Visible = o.Visible,
                            Depth = o.Depth,
                        }).ToList(),
                    }
                    : null,
                Quests = snapshot.Quests is { Count: > 0 } qs
                    ? qs.Select(q => new SnapshotJsonModels.QuestDto
                    {
                        Id = q.Id,
                        Title = q.Title,
                        Detail = q.Detail,
                        State = q.State,
                        Completed = q.Completed,
                    }).ToList()
                    : null,
            };

            _writer.WriteLine(JsonSerializer.Serialize(frame, SnapshotJsonModels.SerializerOptions));
            _writer.Flush();
        }
    }

    public void Flush()
    {
        lock (_lock)
        {
            if (!_disposed)
                _writer.Flush();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _writer.Flush();
            if (!_leaveOpen)
                _writer.Dispose();
        }
    }
}

public sealed record ReplaySummary(
    int TotalFrames,
    int FramesPlayed,
    IReadOnlyList<string> AreasSeen,
    IReadOnlyList<DryRunAction> AttemptedActions);

public sealed class SessionReplayRuntime : IScriptRuntime
{
    private sealed record RecordedFrame(long VirtualTimeMs, ScriptGameSnapshot Snapshot);

    private readonly List<RecordedFrame> _frames;
    private readonly ExplorationTracker _exploration = new();
    private readonly object _lock = new();
    private readonly List<string> _areasSeen = new();
    private readonly HashSet<string> _areasSeenSet = new(StringComparer.OrdinalIgnoreCase);

    private int _currentFrameIndex;
    private int _framesPlayed;
    private long _virtualElapsedMs;
    private List<(int X, int Y)>? _highlightPath;
    private string? _highlightLabel;

    public VirtualClock Clock { get; }
    IClock IScriptRuntime.Clock => Clock;
    public DryRunInputGuard InputGuard { get; }
    public IScriptInput Input => InputGuard;
    public bool AutoRulesEnabled { get; set; } = true;

    public int FrameCount => _frames.Count;

    public int CurrentFrameIndex
    {
        get
        {
            lock (_lock) return _currentFrameIndex;
        }
    }

    public IReadOnlyList<(int X, int Y)>? ScriptPathHighlight
    {
        get
        {
            lock (_lock) return _highlightPath?.ToArray();
        }
    }

    public string? ScriptPathLabel
    {
        get
        {
            lock (_lock) return _highlightLabel;
        }
    }

    private SessionReplayRuntime(List<RecordedFrame> frames, Action<string>? dryRunLog, DateTime? initialUtc)
    {
        _frames = frames;
        Clock = new VirtualClock(initialUtc);
        Clock.OnSleep = OnClockSleep;
        InputGuard = new DryRunInputGuard(dryRunLog, utcNow: () => Clock.UtcNow);

        if (_frames.Count > 0)
        {
            _currentFrameIndex = 0;
            _virtualElapsedMs = _frames[0].VirtualTimeMs;
            _framesPlayed = 1;
            ApplyFrameLocked(_frames[0]);
        }
    }

    public static SessionReplayRuntime LoadFromFile(string path, Action<string>? dryRunLog = null, DateTime? initialUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return LoadFromLines(File.ReadLines(path), dryRunLog, initialUtc);
    }

    public static SessionReplayRuntime LoadFromLines(IEnumerable<string> lines, Action<string>? dryRunLog = null, DateTime? initialUtc = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var terrainCache = new Dictionary<uint, Poe2Live.TerrainData>();
        var frames = new List<RecordedFrame>();
        var explorationPlaceholder = new ExplorationTracker();

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            using var doc = JsonDocument.Parse(rawLine);
            if (doc.RootElement.TryGetProperty("type", out var typeProp) &&
                string.Equals(typeProp.GetString(), "header", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dto = doc.RootElement.Deserialize<SnapshotJsonModels.FrameLine>(SnapshotJsonModels.SerializerOptions)
                ?? throw new FormatException("Failed to deserialize snapshot frame line.");

            Poe2Live.TerrainData? terrain = null;
            if (!string.IsNullOrEmpty(dto.TerrainRle) && dto.TerrainWidth is > 0 && dto.TerrainHeight is > 0)
            {
                int w = dto.TerrainWidth.Value;
                int h = dto.TerrainHeight.Value;
                var walkable = TerrainRle.Decode(dto.TerrainRle, w * h);
                terrain = new Poe2Live.TerrainData(walkable, w, h);
                terrainCache[dto.AreaHash] = terrain;
            }
            else if (terrainCache.TryGetValue(dto.AreaHash, out var cached))
            {
                terrain = cached;
            }

            var entities = dto.Entities is { Count: > 0 }
                ? dto.Entities.Select(e => new Poe2Live.EntityDot(
                    Id: e.Id,
                    Address: (nint)e.Address,
                    Grid: new NumVec2(e.X, e.Y),
                    World: new GameVec3 { X = e.Wx, Y = e.Wy, Z = e.Wz },
                    Category: Enum.TryParse<Poe2Live.EntityCategory>(e.Category, true, out var cat) ? cat : Poe2Live.EntityCategory.Other,
                    Metadata: e.Metadata,
                    HpCur: e.HpCur,
                    HpMax: e.HpMax,
                    Poi: e.Poi,
                    Reaction: e.Reaction,
                    Rarity: Enum.TryParse<Poe2Live.Rarity>(e.Rarity, true, out var rar) ? rar : Poe2Live.Rarity.NonMonster,
                    Opened: e.Opened,
                    IsBoss: e.IsBoss,
                    IsTargetable: e.IsTargetable,
                    IsLocked: e.IsLocked,
                    IsLarge: e.IsLarge,
                    Scale: e.Scale,
                    BaseSpeed: e.BaseSpeed,
                    League: Enum.TryParse<Poe2Live.LeagueMechanic>(e.League, true, out var lm) ? lm : Poe2Live.LeagueMechanic.None,
                    IconComplete: e.IconComplete,
                    HasQuestMarker: e.HasQuestMarker)).ToArray()
                : Array.Empty<Poe2Live.EntityDot>();

            var landmarks = dto.Landmarks is { Count: > 0 }
                ? dto.Landmarks.Select(l => new Poe2Live.Landmark(l.Name, l.Path, new NumVec2(l.X, l.Y), l.TileCount)).ToArray()
                : Array.Empty<Poe2Live.Landmark>();

            Poe2Live.Vitals? vitals = dto.Vitals != null
                ? new Poe2Live.Vitals(
                    dto.Vitals.HpCur, dto.Vitals.HpUnreserved,
                    dto.Vitals.ManaCur, dto.Vitals.ManaUnreserved,
                    dto.Vitals.EsCur, dto.Vitals.EsUnreserved)
                : null;

            Poe2Live.NpcDialogInfo npcDialog = dto.NpcDialog is { IsOpen: true } d
                ? new Poe2Live.NpcDialogInfo(
                    IsOpen: true,
                    Title: d.Title,
                    Options: d.Options is { Count: > 0 }
                        ? d.Options.Select(o => new Poe2Live.UiNode(
                            (nint)o.Address, o.Text, o.X, o.Y, o.Width, o.Height, o.Visible, o.Depth)).ToArray()
                        : Array.Empty<Poe2Live.UiNode>(),
                    CanvasWidth: d.CanvasWidth,
                    CanvasHeight: d.CanvasHeight)
                : Poe2Live.NpcDialogInfo.Closed;

            IReadOnlyList<Poe2Live.QuestEntry> quests = dto.Quests is { Count: > 0 }
                ? dto.Quests.Select(q => new Poe2Live.QuestEntry(q.Id, q.Title, q.Detail, q.State, q.Completed)).ToArray()
                : Array.Empty<Poe2Live.QuestEntry>();

            var pg = dto.PlayerGrid.Length >= 2 ? new NumVec2(dto.PlayerGrid[0], dto.PlayerGrid[1]) : NumVec2.Zero;
            var pw = dto.PlayerWorld.Length >= 3
                ? new GameVec3 { X = dto.PlayerWorld[0], Y = dto.PlayerWorld[1], Z = dto.PlayerWorld[2] }
                : default;
            int wx = dto.Window.Length >= 4 ? dto.Window[0] : 0;
            int wy = dto.Window.Length >= 4 ? dto.Window[1] : 0;
            int ww = dto.Window.Length >= 4 ? dto.Window[2] : 0;
            int wh = dto.Window.Length >= 4 ? dto.Window[3] : 0;

            var snap = new ScriptGameSnapshot(
                InGame: dto.InGame,
                IsFocused: dto.IsFocused,
                AreaCode: dto.AreaCode,
                AreaLevel: dto.AreaLevel,
                AreaHash: dto.AreaHash,
                MapVisible: dto.MapVisible,
                PlayerGrid: pg,
                PlayerWorld: pw,
                PlayerName: dto.PlayerName,
                PlayerLevel: dto.PlayerLevel,
                Vitals: vitals,
                Entities: entities,
                Landmarks: landmarks,
                Terrain: terrain,
                ExploredCount: dto.ExploredCount,
                IsCellExplored: explorationPlaceholder.IsExplored,
                CameraMatrix: dto.CameraMatrix,
                WindowX: wx,
                WindowY: wy,
                WindowWidth: ww,
                WindowHeight: wh,
                NpcDialog: npcDialog,
                Quests: quests);

            frames.Add(new RecordedFrame(dto.T, snap));
        }

        return new SessionReplayRuntime(frames, dryRunLog, initialUtc);
    }

    public ScriptGameSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            if (_frames.Count == 0)
            {
                return new ScriptGameSnapshot(
                    InGame: false,
                    IsFocused: false,
                    AreaCode: "",
                    AreaLevel: 0,
                    AreaHash: 0,
                    MapVisible: false,
                    PlayerGrid: NumVec2.Zero,
                    PlayerWorld: default,
                    PlayerName: "",
                    PlayerLevel: 0,
                    Vitals: null,
                    Entities: Array.Empty<Poe2Live.EntityDot>(),
                    Landmarks: Array.Empty<Poe2Live.Landmark>(),
                    Terrain: null,
                    ExploredCount: 0,
                    IsCellExplored: _exploration.IsExplored,
                    CameraMatrix: null,
                    WindowX: 0,
                    WindowY: 0,
                    WindowWidth: 0,
                    WindowHeight: 0,
                    NpcDialog: Poe2Live.NpcDialogInfo.Closed,
                    Quests: Array.Empty<Poe2Live.QuestEntry>());
            }

            var current = _frames[_currentFrameIndex].Snapshot;
            return current with
            {
                ExploredCount = Math.Max(current.ExploredCount, _exploration.ExploredCount),
                IsCellExplored = _exploration.IsExplored,
            };
        }
    }

    public bool AdvanceFrame()
    {
        int clockAdvanceMs = 0;
        lock (_lock)
        {
            if (_frames.Count == 0 || _currentFrameIndex + 1 >= _frames.Count)
                return false;

            _currentFrameIndex++;
            var frame = _frames[_currentFrameIndex];
            if (frame.VirtualTimeMs > _virtualElapsedMs)
            {
                clockAdvanceMs = (int)Math.Min(int.MaxValue, frame.VirtualTimeMs - _virtualElapsedMs);
                _virtualElapsedMs = frame.VirtualTimeMs;
            }

            _framesPlayed = Math.Max(_framesPlayed, _currentFrameIndex + 1);
            ApplyFrameLocked(frame);
        }

        if (clockAdvanceMs > 0)
            Clock.AdvanceMs(clockAdvanceMs);
        return true;
    }

    public void SetScriptPathHighlight(List<(int X, int Y)>? path, string? label)
    {
        lock (_lock)
        {
            _highlightPath = path != null ? new List<(int X, int Y)>(path) : null;
            _highlightLabel = label;
        }
    }

    public ReplaySummary GetSummary()
    {
        lock (_lock)
        {
            return new ReplaySummary(
                TotalFrames: _frames.Count,
                FramesPlayed: _framesPlayed,
                AreasSeen: _areasSeen.ToArray(),
                AttemptedActions: InputGuard.RecordedActions);
        }
    }

    private void OnClockSleep(int ms)
    {
        if (ms <= 0) return;

        lock (_lock)
        {
            if (_frames.Count == 0) return;
            _virtualElapsedMs += ms;

            while (_currentFrameIndex + 1 < _frames.Count &&
                   _frames[_currentFrameIndex + 1].VirtualTimeMs <= _virtualElapsedMs)
            {
                _currentFrameIndex++;
                _framesPlayed = Math.Max(_framesPlayed, _currentFrameIndex + 1);
                ApplyFrameLocked(_frames[_currentFrameIndex]);
            }
        }
    }

    private void ApplyFrameLocked(RecordedFrame frame)
    {
        var s = frame.Snapshot;
        if (!string.IsNullOrEmpty(s.AreaCode) && _areasSeenSet.Add(s.AreaCode))
            _areasSeen.Add(s.AreaCode);

        if (s.InGame)
            _exploration.Update(s.PlayerGrid.X, s.PlayerGrid.Y, new AreaIdentity(s.AreaCode, s.AreaHash));
    }
}
