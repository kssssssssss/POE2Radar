using POE2Radar.Core.Game;
using Vector2 = System.Numerics.Vector2;

namespace POE2Radar.Core.Agent;

public enum FloorTransitionDirection
{
    Unknown = 0,
    Down = 1,
    Up = 2,
    BossArena = 3,
    ExitZone = 4,
}

public sealed record FloorNodeSnapshot(
    int FloorId,
    int CoarseCells,
    Vector2 Centroid,
    bool Visited,
    int VisitOrder);

public sealed record FloorTransitionEdgeSnapshot(
    uint TransitionId,
    int FromFloorId,
    int ToFloorId,
    Vector2 EntryGrid,
    Vector2 ArrivalGrid,
    uint PairedReturnId,
    FloorTransitionDirection Direction,
    string Metadata,
    bool Traversed);

public sealed record FloorArrivalPoint(
    int FloorId,
    int FromFloorId,
    uint OutgoingTransitionId,
    Vector2 ArrivalGrid,
    Vector2 FromGrid = default);

public sealed record FloorNavigationAdvice(
    bool ShouldTakeTransition,
    uint TransitionId,
    int TargetFloorId,
    Vector2 EntryGrid,
    string Reason)
{
    public static readonly FloorNavigationAdvice None = new(false, 0, -1, Vector2.Zero, "none");
}

public sealed class ZoneFloorGraphSnapshot
{
    public static readonly ZoneFloorGraphSnapshot Empty = new(
        0, "", -1, Array.Empty<FloorNodeSnapshot>(), Array.Empty<FloorTransitionEdgeSnapshot>(),
        Array.Empty<FloorArrivalPoint>(), 8, 0, 0, Array.Empty<int>());

    public uint AreaHash { get; }
    public string AreaCode { get; }
    public int CurrentFloorId { get; }
    public IReadOnlyList<FloorNodeSnapshot> Floors { get; }
    public IReadOnlyList<FloorTransitionEdgeSnapshot> Edges { get; }
    public IReadOnlyList<FloorArrivalPoint> Arrivals { get; }
    public int CoarseStep { get; }
    public int CoarseWidth { get; }
    public int CoarseHeight { get; }
    private readonly int[] _coarseFloorIds;

    public ZoneFloorGraphSnapshot(
        uint areaHash,
        string areaCode,
        int currentFloorId,
        IReadOnlyList<FloorNodeSnapshot> floors,
        IReadOnlyList<FloorTransitionEdgeSnapshot> edges,
        IReadOnlyList<FloorArrivalPoint> arrivals,
        int coarseStep,
        int coarseWidth,
        int coarseHeight,
        int[] coarseFloorIds)
    {
        AreaHash = areaHash;
        AreaCode = areaCode;
        CurrentFloorId = currentFloorId;
        Floors = floors;
        Edges = edges;
        Arrivals = arrivals;
        CoarseStep = Math.Max(1, coarseStep);
        CoarseWidth = coarseWidth;
        CoarseHeight = coarseHeight;
        _coarseFloorIds = coarseFloorIds;
    }

    public bool HasFloorPartition => CoarseWidth > 0 && CoarseHeight > 0 && _coarseFloorIds.Length == CoarseWidth * CoarseHeight;

    public int GetFloorId(Vector2 grid)
    {
        if (!HasFloorPartition)
            return -1;
        return ZoneFloorGraphTracker.LookupFloorId(_coarseFloorIds, CoarseWidth, CoarseHeight, CoarseStep, grid);
    }

    public bool IsSameFloor(Vector2 a, Vector2 b)
    {
        var fa = GetFloorId(a);
        var fb = GetFloorId(b);
        return fa >= 0 && fa == fb;
    }

    public bool IsFloorVisited(int floorId)
    {
        for (int i = 0; i < Floors.Count; i++)
        {
            if (Floors[i].FloorId == floorId)
                return Floors[i].Visited;
        }
        return false;
    }

    public bool IsNearArrivalLanding(int floorId, Vector2 grid, float radius = 60f)
    {
        var rSq = radius * radius;
        for (int i = 0; i < Arrivals.Count; i++)
        {
            var a = Arrivals[i];
            if ((floorId < 0 || a.FloorId < 0 || a.FloorId == floorId)
                && Vector2.DistanceSquared(a.ArrivalGrid, grid) <= rSq)
            {
                return true;
            }
        }
        return false;
    }

    public bool IsReturnOrBacktrackTransition(uint transitionId, Vector2 transitionGrid, int currentFloorId, int goalFloorId = -1)
    {
        if (goalFloorId >= 0 && currentFloorId >= 0 && currentFloorId == goalFloorId)
            return true;

        var bfsNext = goalFloorId >= 0 ? FindShortestPathFirstEdge(currentFloorId, goalFloorId) : null;
        if (bfsNext is not null && bfsNext.TransitionId == transitionId)
            return false;

        for (int i = 0; i < Edges.Count; i++)
        {
            var e = Edges[i];
            if (e.TransitionId != transitionId)
                continue;
            if (e.Direction is FloorTransitionDirection.Up or FloorTransitionDirection.ExitZone)
                return true;
            if (e.ToFloorId >= 0 && e.ToFloorId != goalFloorId && IsFloorVisited(e.ToFloorId))
                return true;
            break;
        }

        return IsNearArrivalLanding(currentFloorId, transitionGrid, 60f);
    }

    public FloorTransitionEdgeSnapshot? FindShortestPathFirstEdge(
        int startFloorId,
        int goalFloorId,
        IReadOnlySet<uint>? excludeTransitionIds = null)
    {
        if (startFloorId < 0 || goalFloorId < 0 || startFloorId == goalFloorId || Edges.Count == 0)
            return null;

        var queue = new Queue<int>();
        var firstEdgeByFloor = new Dictionary<int, FloorTransitionEdgeSnapshot>();
        var seen = new HashSet<int> { startFloorId };
        queue.Enqueue(startFloorId);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            for (int i = 0; i < Edges.Count; i++)
            {
                var e = Edges[i];
                if (e.FromFloorId != cur || e.ToFloorId < 0 || e.Direction == FloorTransitionDirection.ExitZone)
                    continue;
                if (cur == startFloorId && excludeTransitionIds is not null && excludeTransitionIds.Contains(e.TransitionId))
                    continue;
                if (!seen.Add(e.ToFloorId))
                    continue;
                var first = cur == startFloorId ? e : firstEdgeByFloor[cur];
                if (e.ToFloorId == goalFloorId)
                    return first;
                firstEdgeByFloor[e.ToFloorId] = first;
                queue.Enqueue(e.ToFloorId);
            }
        }
        return null;
    }

    public FloorNavigationAdvice PlanNextTransition(
        int goalFloorId,
        Vector2 playerGrid,
        float maxDist = float.MaxValue,
        IReadOnlySet<uint>? excludeTransitionIds = null,
        IReadOnlyList<Vector2>? excludeLandingZones = null,
        float excludeLandingRadius = 110f)
    {
        var curFloor = CurrentFloorId >= 0 ? CurrentFloorId : GetFloorId(playerGrid);
        if (goalFloorId >= 0 && curFloor >= 0 && curFloor == goalFloorId)
            return new FloorNavigationAdvice(false, 0, curFloor, Vector2.Zero, "already_on_goal_floor");

        if (goalFloorId >= 0 && curFloor >= 0)
        {
            var bfsEdge = FindShortestPathFirstEdge(curFloor, goalFloorId, excludeTransitionIds);
            if (bfsEdge is not null && Vector2.Distance(bfsEdge.EntryGrid, playerGrid) <= maxDist)
            {
                return new FloorNavigationAdvice(
                    true, bfsEdge.TransitionId, bfsEdge.ToFloorId, bfsEdge.EntryGrid, "known_graph_shortest_path");
            }
        }

        FloorTransitionEdgeSnapshot? best = null;
        var bestRank = int.MaxValue;
        var bestDist = float.MaxValue;

        for (int i = 0; i < Edges.Count; i++)
        {
            var e = Edges[i];
            if (curFloor >= 0 && e.FromFloorId >= 0 && e.FromFloorId != curFloor)
                continue;
            if (excludeTransitionIds is not null && excludeTransitionIds.Contains(e.TransitionId))
                continue;
            if (e.Direction is FloorTransitionDirection.ExitZone or FloorTransitionDirection.Up)
                continue;
            if (e.ToFloorId >= 0 && e.ToFloorId != goalFloorId && IsFloorVisited(e.ToFloorId))
                continue;
            if (e.Direction != FloorTransitionDirection.BossArena
                && IsNearArrivalLanding(curFloor, e.EntryGrid, 60f))
                continue;
            if (e.Direction != FloorTransitionDirection.BossArena
                && excludeLandingZones is { Count: > 0 }
                && excludeLandingZones.Any(z => Vector2.Distance(z, e.EntryGrid) <= excludeLandingRadius))
                continue;

            var dist = Vector2.Distance(e.EntryGrid, playerGrid);
            if (dist > maxDist)
                continue;

            var rank = e.Direction switch
            {
                FloorTransitionDirection.BossArena => 0,
                FloorTransitionDirection.Down => 1,
                _ => e.Traversed ? 3 : 2,
            };
            if (rank < bestRank || (rank == bestRank && dist < bestDist))
            {
                bestRank = rank;
                bestDist = dist;
                best = e;
            }
        }

        return best is not null
            ? new FloorNavigationAdvice(true, best.TransitionId, best.ToFloorId, best.EntryGrid, $"frontier_{best.Direction.ToString().ToLowerInvariant()}")
            : FloorNavigationAdvice.None;
    }

    public Poe2Live.Landmark? FindCurrentFloorDescentLandmark(
        IReadOnlyList<Poe2Live.Landmark> landmarks,
        Vector2 playerGrid,
        IReadOnlyList<Vector2>? visitedLandmarks = null,
        IReadOnlyList<Vector2>? excludeLandingZones = null,
        float excludeLandingRadius = 160f)
    {
        if (!HasFloorPartition || landmarks.Count == 0)
            return null;

        var curFloor = CurrentFloorId >= 0 ? CurrentFloorId : GetFloorId(playerGrid);
        if (curFloor < 0)
            return null;

        Poe2Live.Landmark? best = null;
        var bestDist = float.MaxValue;
        for (int i = 0; i < landmarks.Count; i++)
        {
            var lm = landmarks[i];
            if (!ZoneFloorGraphTracker.IsDescentLandmark(lm))
                continue;

            if (GetFloorId(lm.Center) != curFloor)
                continue;
            if (IsNearArrivalLanding(curFloor, lm.Center, 55f))
                continue;
            if (excludeLandingZones is { Count: > 0 } && excludeLandingZones.Any(z => Vector2.Distance(z, lm.Center) <= excludeLandingRadius))
                continue;
            if (visitedLandmarks is { Count: > 0 } && visitedLandmarks.Any(v => Vector2.Distance(v, lm.Center) <= 45f))
                continue;

            var dist = Vector2.Distance(lm.Center, playerGrid);
            if (dist <= 20f || dist >= bestDist)
                continue;
            bestDist = dist;
            best = lm;
        }
        return best;
    }
}

public sealed class ZoneFloorGraphTracker
{
    private const int DefaultCoarseStep = 8;
    private readonly object _gate = new();
    private uint _areaHash;
    private string _areaCode = "";
    private int _terrainRevision = -1;
    private int _coarseWidth;
    private int _coarseHeight;
    private int[] _coarseFloorIds = Array.Empty<int>();
    private readonly Dictionary<int, MutableFloorNode> _floors = new();
    private readonly Dictionary<uint, MutableEdge> _edges = new();
    private readonly List<FloorArrivalPoint> _arrivals = new();
    private int _visitCounter;
    private bool _hasPrevPos;
    private Vector2 _prevPos;
    private int _prevFloorId = -1;
    private int _currentFloorId = -1;
    private bool _dirty = true;
    private ZoneFloorGraphSnapshot _snapshot = ZoneFloorGraphSnapshot.Empty;

    private sealed class MutableFloorNode
    {
        public int FloorId;
        public int CoarseCells;
        public Vector2 Centroid;
        public Vector2 SampleWalkableGrid;
        public bool Visited;
        public int VisitOrder;
    }

    private sealed class MutableEdge
    {
        public uint TransitionId;
        public int FromFloorId = -1;
        public int ToFloorId = -1;
        public Vector2 EntryGrid;
        public Vector2 ArrivalGrid;
        public uint PairedReturnId;
        public FloorTransitionDirection Direction;
        public string Metadata = "";
        public bool Traversed;
    }

    public ZoneFloorGraphSnapshot Snapshot
    {
        get
        {
            lock (_gate)
                return _snapshot;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            ResetUnsafe(0, "");
            _snapshot = ZoneFloorGraphSnapshot.Empty;
        }
    }

    public ZoneFloorGraphSnapshot Observe(
        uint areaHash,
        string areaCode,
        Vector2 playerGrid,
        Poe2Live.TerrainData? terrain,
        IReadOnlyList<Poe2Live.EntityDot>? entities,
        IReadOnlyList<Poe2Live.Landmark>? landmarks)
    {
        lock (_gate)
        {
            if (areaHash == 0)
            {
                ResetUnsafe(0, "");
                _snapshot = ZoneFloorGraphSnapshot.Empty;
                return _snapshot;
            }

            if (areaHash != _areaHash)
            {
                ResetUnsafe(areaHash, areaCode);
                _dirty = true;
            }
            else if (!string.IsNullOrEmpty(areaCode) && !string.Equals(_areaCode, areaCode, StringComparison.Ordinal))
            {
                _areaCode = areaCode;
                _dirty = true;
            }

            if (terrain is not null && (terrain.Revision != _terrainRevision || _coarseFloorIds.Length == 0))
            {
                RebuildFloorPartitionUnsafe(terrain);
                _dirty = true;
            }

            var curFloor = LookupFloorIdUnsafe(playerGrid);
            if (curFloor >= 0 && _floors.TryGetValue(curFloor, out var curNode))
            {
                curNode.SampleWalkableGrid = playerGrid;
                if (!curNode.Visited)
                {
                    curNode.Visited = true;
                    curNode.VisitOrder = ++_visitCounter;
                    _dirty = true;
                }
            }

            if (entities is { Count: > 0 })
            {
                for (int i = 0; i < entities.Count; i++)
                {
                    var e = entities[i];
                    if (e.Category != Poe2Live.EntityCategory.Transition || string.IsNullOrEmpty(e.Metadata))
                        continue;

                    if (!_edges.TryGetValue(e.Id, out var edge))
                    {
                        edge = new MutableEdge { TransitionId = e.Id };
                        _edges[e.Id] = edge;
                        _dirty = true;
                    }
                    if (!string.Equals(edge.Metadata, e.Metadata, StringComparison.Ordinal))
                    {
                        edge.Metadata = e.Metadata;
                        _dirty = true;
                    }
                    if (Vector2.DistanceSquared(edge.EntryGrid, e.Grid) > 0.25f)
                    {
                        edge.EntryGrid = e.Grid;
                        _dirty = true;
                    }
                    var ef = LookupFloorIdUnsafe(e.Grid);
                    if (ef >= 0 && edge.FromFloorId != ef)
                    {
                        edge.FromFloorId = ef;
                        _dirty = true;
                    }

                    var classified = ClassifyTransitionDirection(e.Metadata, e.Grid, _areaCode, landmarks);
                    if ((edge.Direction == FloorTransitionDirection.Unknown || classified is FloorTransitionDirection.ExitZone or FloorTransitionDirection.BossArena)
                        && edge.Direction != classified)
                    {
                        edge.Direction = classified;
                        _dirty = true;
                    }
                }
            }

            if (_hasPrevPos)
            {
                var jumpDist = Vector2.Distance(playerGrid, _prevPos);
                var changedFloor = curFloor >= 0 && _prevFloorId >= 0 && curFloor != _prevFloorId;
                if ((changedFloor && jumpDist >= 45f) || (jumpDist >= 110f && (curFloor < 0 || _prevFloorId < 0)))
                    RecordFloorJumpUnsafe(_prevFloorId, _prevPos, curFloor, playerGrid);
            }

            BindPendingArrivalReturnEdgesUnsafe();

            if (_currentFloorId != curFloor)
                _dirty = true;

            _hasPrevPos = true;
            _prevPos = playerGrid;
            _prevFloorId = curFloor;
            _currentFloorId = curFloor;

            if (_dirty)
            {
                _snapshot = BuildSnapshotUnsafe();
                _dirty = false;
            }
            return _snapshot;
        }
    }

    private void ResetUnsafe(uint areaHash, string areaCode)
    {
        _areaHash = areaHash;
        _areaCode = areaCode ?? "";
        _terrainRevision = -1;
        _coarseWidth = 0;
        _coarseHeight = 0;
        _coarseFloorIds = Array.Empty<int>();
        _floors.Clear();
        _edges.Clear();
        _arrivals.Clear();
        _visitCounter = 0;
        _hasPrevPos = false;
        _prevPos = Vector2.Zero;
        _prevFloorId = -1;
        _currentFloorId = -1;
        _dirty = true;
    }

    private void RebuildFloorPartitionUnsafe(Poe2Live.TerrainData terrain)
    {
        _terrainRevision = terrain.Revision;
        var cw = (terrain.Width + DefaultCoarseStep - 1) / DefaultCoarseStep;
        var ch = (terrain.Height + DefaultCoarseStep - 1) / DefaultCoarseStep;
        var passable = new bool[cw * ch];

        for (int y = 0; y < terrain.Height; y++)
        {
            var cy = y / DefaultCoarseStep;
            var rowOff = y * terrain.Width;
            var cRowOff = cy * cw;
            for (int x = 0; x < terrain.Width; x++)
            {
                if (terrain.Walkable[rowOff + x] != 0)
                    passable[cRowOff + (x / DefaultCoarseStep)] = true;
            }
        }

        var oldVisitedAnchors = _floors.Values
            .Where(f => f.Visited)
            .Select(f => (f.SampleWalkableGrid != Vector2.Zero ? f.SampleWalkableGrid : f.Centroid, f.VisitOrder))
            .ToList();

        var labels = new int[cw * ch];
        Array.Fill(labels, -1);
        var queue = new Queue<int>();
        var smallIsland = new int[4];
        var nextId = 0;
        var newFloors = new Dictionary<int, MutableFloorNode>();

        for (int idx = 0; idx < passable.Length; idx++)
        {
            if (!passable[idx] || labels[idx] >= 0)
                continue;

            var floorId = nextId++;
            labels[idx] = floorId;
            queue.Enqueue(idx);
            double sumX = 0;
            double sumY = 0;
            var count = 0;
            var firstCellCenter = new Vector2(((idx % cw) + 0.5f) * DefaultCoarseStep, ((idx / cw) + 0.5f) * DefaultCoarseStep);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                var cx = cur % cw;
                var cy = cur / cw;
                sumX += (cx + 0.5) * DefaultCoarseStep;
                sumY += (cy + 0.5) * DefaultCoarseStep;
                if (count < smallIsland.Length)
                    smallIsland[count] = cur;
                count++;

                if (cx > 0)
                {
                    var n = cur - 1;
                    if (passable[n] && labels[n] < 0) { labels[n] = floorId; queue.Enqueue(n); }
                }
                if (cx + 1 < cw)
                {
                    var n = cur + 1;
                    if (passable[n] && labels[n] < 0) { labels[n] = floorId; queue.Enqueue(n); }
                }
                if (cy > 0)
                {
                    var n = cur - cw;
                    if (passable[n] && labels[n] < 0) { labels[n] = floorId; queue.Enqueue(n); }
                }
                if (cy + 1 < ch)
                {
                    var n = cur + cw;
                    if (passable[n] && labels[n] < 0) { labels[n] = floorId; queue.Enqueue(n); }
                }
            }

            if (count < 4)
            {
                for (int k = 0; k < count; k++)
                    labels[smallIsland[k]] = -1;
                nextId--;
                continue;
            }

            newFloors[floorId] = new MutableFloorNode
            {
                FloorId = floorId,
                CoarseCells = count,
                Centroid = new Vector2((float)(sumX / count), (float)(sumY / count)),
                SampleWalkableGrid = firstCellCenter,
            };
        }

        _coarseWidth = cw;
        _coarseHeight = ch;
        _coarseFloorIds = labels;
        _floors.Clear();
        foreach (var kv in newFloors)
            _floors[kv.Key] = kv.Value;

        foreach (var (anchor, order) in oldVisitedAnchors)
        {
            var remapped = LookupFloorIdUnsafe(anchor);
            if (remapped >= 0 && _floors.TryGetValue(remapped, out var fn) && !fn.Visited)
            {
                fn.Visited = true;
                fn.VisitOrder = order;
                fn.SampleWalkableGrid = anchor;
            }
        }

        foreach (var edge in _edges.Values)
        {
            edge.FromFloorId = LookupFloorIdUnsafe(edge.EntryGrid);
            if (edge.ArrivalGrid != Vector2.Zero)
                edge.ToFloorId = LookupFloorIdUnsafe(edge.ArrivalGrid);
        }

        for (int i = 0; i < _arrivals.Count; i++)
        {
            var a = _arrivals[i];
            var nf = LookupFloorIdUnsafe(a.ArrivalGrid);
            var nFrom = a.FromGrid != Vector2.Zero ? LookupFloorIdUnsafe(a.FromGrid) : a.FromFloorId;
            if (nf != a.FloorId || nFrom != a.FromFloorId)
            {
                _arrivals[i] = a with
                {
                    FloorId = nf,
                    FromFloorId = nFrom,
                };
            }
        }

        if (_hasPrevPos)
        {
            _prevFloorId = LookupFloorIdUnsafe(_prevPos);
            _currentFloorId = _prevFloorId;
        }
    }

    private void RecordFloorJumpUnsafe(int fromFloorId, Vector2 fromPos, int toFloorId, Vector2 toPos)
    {
        MutableEdge? outEdge = null;
        var bestOutDist = 70f;
        foreach (var e in _edges.Values)
        {
            if (e.Direction == FloorTransitionDirection.ExitZone)
                continue;
            if (fromFloorId >= 0 && e.FromFloorId >= 0 && e.FromFloorId != fromFloorId)
                continue;
            var d = Vector2.Distance(e.EntryGrid, fromPos);
            if (d < bestOutDist)
            {
                bestOutDist = d;
                outEdge = e;
            }
        }

        if (outEdge is null)
            return;

        if ((outEdge.PairedReturnId != 0 || outEdge.Traversed)
            && outEdge.ToFloorId >= 0
            && toFloorId >= 0
            && outEdge.ToFloorId != toFloorId)
        {
            return;
        }

        if (fromFloorId >= 0) outEdge.FromFloorId = fromFloorId;
        if (toFloorId >= 0) outEdge.ToFloorId = toFloorId;
        outEdge.ArrivalGrid = toPos;
        outEdge.Traversed = true;
        _dirty = true;

        var hasSimilarArrival = _arrivals.Any(a =>
            a.FloorId == toFloorId && Vector2.Distance(a.ArrivalGrid, toPos) <= 45f);
        if (!hasSimilarArrival)
            _arrivals.Add(new FloorArrivalPoint(toFloorId, fromFloorId, outEdge.TransitionId, toPos, outEdge.EntryGrid));
    }

    private void BindPendingArrivalReturnEdgesUnsafe()
    {
        for (int i = 0; i < _arrivals.Count; i++)
        {
            var arrival = _arrivals[i];
            if (arrival.FromFloorId < 0)
                continue;

            MutableEdge? outEdge = null;
            if (arrival.OutgoingTransitionId != 0)
                _edges.TryGetValue(arrival.OutgoingTransitionId, out outEdge);

            MutableEdge? retEdge = null;
            var bestDist = 60f;
            foreach (var e in _edges.Values)
            {
                if (e.Direction is FloorTransitionDirection.ExitZone
                    or FloorTransitionDirection.Down
                    or FloorTransitionDirection.BossArena)
                    continue;
                if (e.TransitionId == arrival.OutgoingTransitionId)
                    continue;
                if (e.Traversed || (e.ToFloorId >= 0 && e.ToFloorId != arrival.FromFloorId))
                    continue;
                if (e.PairedReturnId != 0 && e.PairedReturnId != arrival.OutgoingTransitionId)
                    continue;
                if (outEdge is not null && outEdge.PairedReturnId != 0 && outEdge.PairedReturnId != e.TransitionId)
                    continue;
                if (arrival.FloorId >= 0 && e.FromFloorId >= 0 && e.FromFloorId != arrival.FloorId)
                    continue;
                var d = Vector2.Distance(e.EntryGrid, arrival.ArrivalGrid);
                if (d < bestDist)
                {
                    bestDist = d;
                    retEdge = e;
                }
            }

            if (retEdge is null)
                continue;

            if (retEdge.ToFloorId < 0)
            {
                retEdge.ToFloorId = arrival.FromFloorId;
                _dirty = true;
            }
            if (retEdge.ArrivalGrid == Vector2.Zero && arrival.FromGrid != Vector2.Zero)
            {
                retEdge.ArrivalGrid = arrival.FromGrid;
                _dirty = true;
            }
            if (arrival.OutgoingTransitionId != 0)
            {
                if (retEdge.PairedReturnId != arrival.OutgoingTransitionId)
                {
                    retEdge.PairedReturnId = arrival.OutgoingTransitionId;
                    _dirty = true;
                }
                if (outEdge is not null)
                {
                    if (outEdge.PairedReturnId != retEdge.TransitionId)
                    {
                        outEdge.PairedReturnId = retEdge.TransitionId;
                        _dirty = true;
                    }
                    if (retEdge.Direction == FloorTransitionDirection.Unknown
                        && outEdge.Direction is FloorTransitionDirection.Down or FloorTransitionDirection.BossArena)
                    {
                        retEdge.Direction = FloorTransitionDirection.Up;
                        _dirty = true;
                    }
                }
            }
        }
    }

    private int LookupFloorIdUnsafe(Vector2 grid)
        => LookupFloorId(_coarseFloorIds, _coarseWidth, _coarseHeight, DefaultCoarseStep, grid);

    internal static int LookupFloorId(int[] coarseFloorIds, int coarseWidth, int coarseHeight, int coarseStep, Vector2 grid)
    {
        if (coarseWidth <= 0 || coarseHeight <= 0 || coarseFloorIds.Length != coarseWidth * coarseHeight)
            return -1;
        var cx = Math.Clamp((int)MathF.Floor(grid.X / coarseStep), 0, coarseWidth - 1);
        var cy = Math.Clamp((int)MathF.Floor(grid.Y / coarseStep), 0, coarseHeight - 1);
        var direct = coarseFloorIds[cy * coarseWidth + cx];
        if (direct >= 0)
            return direct;

        var bestId = -1;
        var bestDistSq = int.MaxValue;
        var minX = Math.Max(0, cx - 3);
        var maxX = Math.Min(coarseWidth - 1, cx + 3);
        var minY = Math.Max(0, cy - 3);
        var maxY = Math.Min(coarseHeight - 1, cy + 3);
        for (int y = minY; y <= maxY; y++)
        {
            var dy = y - cy;
            var rowOff = y * coarseWidth;
            for (int x = minX; x <= maxX; x++)
            {
                var id = coarseFloorIds[rowOff + x];
                if (id < 0)
                    continue;
                var dx = x - cx;
                var dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestId = id;
                }
            }
        }
        return bestId;
    }

    public static bool IsDedicatedBossDownMetadata(string? metadata)
    {
        if (string.IsNullOrEmpty(metadata))
            return false;
        return metadata.Contains("BossElevatorTransitionDown", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("BossArenaTransition", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("BossTransitionDown", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("BossTransition_Default", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsDescentLandmark(Poe2Live.Landmark lm)
    {
        var name = lm.Name ?? "";
        var path = lm.Path ?? "";
        var isDown = name.Contains("Stairs Down", StringComparison.OrdinalIgnoreCase)
            || path.Contains("StairsDown", StringComparison.OrdinalIgnoreCase)
            || path.Contains("BossElevatorTransitionDown", StringComparison.OrdinalIgnoreCase)
            || path.Contains("ElevatorDown", StringComparison.OrdinalIgnoreCase);
        return isDown
            && !name.Contains("Stairs Up", StringComparison.OrdinalIgnoreCase)
            && !path.Contains("StairsUp", StringComparison.OrdinalIgnoreCase);
    }

    public static FloorTransitionDirection ClassifyTransitionDirection(
        string metadata,
        Vector2 grid,
        string areaCode,
        IReadOnlyList<Poe2Live.Landmark>? landmarks)
    {
        if (IsDedicatedBossDownMetadata(metadata))
            return FloorTransitionDirection.BossArena;

        if (metadata.Contains("BossElevatorTransitionUp", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("ElevatorUp", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("StairsUp", StringComparison.OrdinalIgnoreCase))
        {
            return FloorTransitionDirection.Up;
        }

        if (metadata.Contains("StairsDown", StringComparison.OrdinalIgnoreCase))
            return FloorTransitionDirection.Down;

        var hasSameAreaTag = false;
        var atIdx = metadata.IndexOf('@');
        if (atIdx >= 0)
        {
            var tail = metadata.AsSpan(atIdx + 1);
            var pipeIdx = tail.IndexOf('|');
            var destCode = pipeIdx >= 0 ? tail[..pipeIdx] : tail;
            if (!string.IsNullOrEmpty(areaCode))
            {
                if (!destCode.Equals(areaCode.AsSpan(), StringComparison.OrdinalIgnoreCase))
                    return FloorTransitionDirection.ExitZone;
                hasSameAreaTag = true;
            }
        }

        if (!hasSameAreaTag
            && (metadata.Contains("Portal", StringComparison.OrdinalIgnoreCase)
                || metadata.Contains("Town", StringComparison.OrdinalIgnoreCase)))
        {
            return FloorTransitionDirection.ExitZone;
        }

        if (landmarks is { Count: > 0 })
        {
            Poe2Live.Landmark? nearest = null;
            var bestDist = 65f;
            for (int i = 0; i < landmarks.Count; i++)
            {
                var lm = landmarks[i];
                var d = Vector2.Distance(lm.Center, grid);
                if (d < bestDist)
                {
                    var name = lm.Name ?? "";
                    var path = lm.Path ?? "";
                    if (name.Contains("Stairs Up", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Stairs Down", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("StairsDown", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("StairsUp", StringComparison.OrdinalIgnoreCase))
                    {
                        bestDist = d;
                        nearest = lm;
                    }
                }
            }
            if (nearest is { } lmMatch)
            {
                var n = lmMatch.Name ?? "";
                var p = lmMatch.Path ?? "";
                if (n.Contains("Stairs Up", StringComparison.OrdinalIgnoreCase) || p.Contains("StairsUp", StringComparison.OrdinalIgnoreCase))
                    return FloorTransitionDirection.Up;
                if (n.Contains("Stairs Down", StringComparison.OrdinalIgnoreCase) || p.Contains("StairsDown", StringComparison.OrdinalIgnoreCase))
                    return FloorTransitionDirection.Down;
            }
        }

        return FloorTransitionDirection.Unknown;
    }

    private ZoneFloorGraphSnapshot BuildSnapshotUnsafe()
    {
        var floorSnaps = _floors.Values
            .OrderBy(f => f.FloorId)
            .Select(f => new FloorNodeSnapshot(f.FloorId, f.CoarseCells, f.Centroid, f.Visited, f.VisitOrder))
            .ToArray();
        var edgeSnaps = _edges.Values
            .OrderBy(e => e.TransitionId)
            .Select(e => new FloorTransitionEdgeSnapshot(
                e.TransitionId, e.FromFloorId, e.ToFloorId, e.EntryGrid, e.ArrivalGrid,
                e.PairedReturnId, e.Direction, e.Metadata, e.Traversed))
            .ToArray();
        return new ZoneFloorGraphSnapshot(
            _areaHash,
            _areaCode,
            _currentFloorId,
            floorSnaps,
            edgeSnaps,
            _arrivals.ToArray(),
            DefaultCoarseStep,
            _coarseWidth,
            _coarseHeight,
            _coarseFloorIds);
    }
}
