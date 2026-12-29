using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NumVec2 = System.Numerics.Vector2;
using POE2Radar.Core;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Scripting;

namespace POE2Radar.Overlay.Postmortem;

public sealed record PositionedFloatCandidate(
    string OffsetHex,
    int Offset,
    int ChangeCount,
    float MinVal,
    float MaxVal,
    float MaxDelta,
    IReadOnlyList<float> Samples);

public sealed record ActorIntCandidate(
    string OffsetHex,
    int Offset,
    int ChangeCount,
    bool AllSmall,
    bool FlipsZeroNonZero,
    IReadOnlyList<int> Samples,
    IReadOnlyList<string> LowHighU16Samples);

public sealed record ActorPtrDerefFloat(string OffsetHex, float Value);

public sealed record ActorPtrDerefInt(string OffsetHex, int Value);

public sealed record ActorPtrDerefSnippet(
    string PtrHex,
    IReadOnlyList<ActorPtrDerefFloat> FloatsIn0To30,
    IReadOnlyList<ActorPtrDerefInt> NearbyInts);

public sealed record ActorPtrCandidate(
    string OffsetHex,
    int Offset,
    int ChangeCount,
    bool SawZero,
    int DistinctValidPtrCount,
    IReadOnlyList<string> SamplesHex,
    IReadOnlyList<ActorPtrDerefSnippet> Derefs);

public sealed record BossSysIdDiffResult(
    int PositionedSampleCount,
    int ActorSampleCount,
    IReadOnlyList<PositionedFloatCandidate> PositionedFloatCandidates,
    IReadOnlyList<ActorIntCandidate> ActorIntCandidates,
    IReadOnlyList<ActorPtrCandidate> ActorPtrCandidates);

/// <summary>
/// Read-only automatic 20Hz combat system identification probe embedded in Overlay.exe.
/// Triggers automatically when engaging a Boss/Unique and captures zero-filter entity
/// lifecycles, player HP-drop correlation, and differential Actor/Positioned memory scans
/// on a dedicated background thread without blocking RadarApp.Tick().
/// </summary>
public sealed class LiveBossSystemIdProbe : IDisposable
{
    public const int ActorBufferLength = 0x300;       // 768 bytes [0x000..0x300)
    public const int PositionedBufferLength = 0x2C0;  // 704 bytes [0x000..0x2C0)
    public const int HeapSnippetLength = 0x60;        // 96 bytes
    private const int MaxNodesPerTick = 4096;
    private const int MaxDerefsPerOffset = 4;
    private const int MaxLiveCachedSnippets = 128;
    private const float TriggerRadiusCells = 65f;
    private const float CloseEngageRadiusCells = 42f;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly MemoryReader _reader;
    private readonly string _outputDir;
    private readonly Action<string>? _log;
    private readonly int _durationSec;
    private readonly int _targetHz;
    private readonly int _triggerCooldownSec;

    private readonly object _gate = new();
    private readonly Dictionary<(uint AreaHash, string BossKey), DateTime> _lastTriggerUtc = new();
    private CancellationTokenSource? _cts;
    private Thread? _workerThread;
    private int _isRunning;
    private int _disposed;

    public bool IsRunning => Volatile.Read(ref _isRunning) != 0;
    public string? LastOutputPath { get; private set; }

    public LiveBossSystemIdProbe(
        MemoryReader reader,
        string outputDir,
        Action<string>? log = null,
        int durationSec = 10,
        int targetHz = 20,
        int triggerCooldownSec = 60)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _outputDir = string.IsNullOrWhiteSpace(outputDir)
            ? throw new ArgumentException("Output directory is required.", nameof(outputDir))
            : outputDir;
        _log = log;
        _durationSec = Math.Clamp(durationSec, 1, 120);
        _targetHz = Math.Clamp(targetHz, 1, 50);
        _triggerCooldownSec = Math.Max(1, triggerCooldownSec);
    }

    /// <summary>
    /// Non-blocking hot-path trigger invoked from RadarApp.Tick().
    /// Returns true only on the tick that launches a new background capture thread.
    /// </summary>
    public bool MaybeStartForActiveBoss(nint areaInstance, ScriptGameSnapshot snap)
    {
        if (Volatile.Read(ref _disposed) != 0
            || Volatile.Read(ref _isRunning) != 0
            || areaInstance == 0
            || !snap.InGame
            || snap.Entities is null
            || snap.Entities.Count == 0)
        {
            return false;
        }

        const float maxDistSq = TriggerRadiusCells * TriggerRadiusCells;
        const float closeDistSq = CloseEngageRadiusCells * CloseEngageRadiusCells;
        var playerDamaged = snap.Vitals is { HpPct: < 98f };

        Poe2Live.EntityDot bestBoss = default;
        var bestDistSq = float.MaxValue;
        var foundBoss = false;

        var entities = snap.Entities;
        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Category != Poe2Live.EntityCategory.Monster
                || !e.IsAlive
                || e.IsFriendly
                || (!e.IsBoss && e.Rarity != Poe2Live.Rarity.Unique))
            {
                continue;
            }

            var distSq = NumVec2.DistanceSquared(e.Grid, snap.PlayerGrid);
            if (distSq > maxDistSq)
                continue;

            var engaged = e.HpFraction < 0.995f || playerDamaged || distSq <= closeDistSq;
            if (!engaged)
                continue;

            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestBoss = e;
                foundBoss = true;
            }
        }

        if (!foundBoss)
            return false;

        var nowUtc = DateTime.UtcNow;
        var bossKey = ExtractShortName(bestBoss.Metadata).ToLowerInvariant();
        if (string.IsNullOrEmpty(bossKey))
            bossKey = $"id_{bestBoss.Id}";
        var key = (snap.AreaHash, bossKey);

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _isRunning) != 0)
                return false;

            if (_lastTriggerUtc.TryGetValue(key, out var lastUtc)
                && (nowUtc - lastUtc).TotalSeconds < _triggerCooldownSec)
            {
                return false;
            }

            if (_lastTriggerUtc.Count > 256)
                _lastTriggerUtc.Clear();
            _lastTriggerUtc[key] = nowUtc;

            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            Volatile.Write(ref _isRunning, 1);

            var startCtx = new ProbeStartContext(
                AreaInstance: areaInstance,
                AreaHash: snap.AreaHash,
                AreaCode: snap.AreaCode ?? "",
                PlayerName: snap.PlayerName ?? "",
                PlayerLevel: snap.PlayerLevel,
                InitialPlayerGrid: snap.PlayerGrid,
                BossId: bestBoss.Id,
                BossAddress: bestBoss.Address,
                BossMetadata: bestBoss.Metadata ?? "");

            var worker = new Thread(() => RunCaptureLoop(startCtx, ct))
            {
                Name = "BossSysIdProbe",
                IsBackground = true,
            };
            _workerThread = worker;
            worker.Start();
            return true;
        }
    }

    /// <summary>
    /// Pure static differential buffer analyzer for Positioned rotation floats,
    /// Actor int/short action/animation counters, and Actor 8-byte heap pointers.
    /// Deterministic and offline-testable with an optional heap snippet reader.
    /// </summary>
    public static BossSysIdDiffResult AnalyzeDifferentialBuffers(
        IReadOnlyList<byte[]> posSamples,
        IReadOnlyList<byte[]> actorSamples,
        Func<nint, byte[]?>? readHeapSnippet = null)
    {
        ArgumentNullException.ThrowIfNull(posSamples);
        ArgumentNullException.ThrowIfNull(actorSamples);

        var posCandidates = AnalyzePositionedFloats(posSamples);
        var actorInts = AnalyzeActorInts(actorSamples);
        var actorPtrs = AnalyzeActorPointers(actorSamples, readHeapSnippet);

        return new BossSysIdDiffResult(
            PositionedSampleCount: posSamples.Count,
            ActorSampleCount: actorSamples.Count,
            PositionedFloatCandidates: posCandidates,
            ActorIntCandidates: actorInts,
            ActorPtrCandidates: actorPtrs);
    }

    private static IReadOnlyList<PositionedFloatCandidate> AnalyzePositionedFloats(IReadOnlyList<byte[]> posSamples)
    {
        if (posSamples.Count < 2)
            return Array.Empty<PositionedFloatCandidate>();

        var minLen = int.MaxValue;
        for (var i = 0; i < posSamples.Count; i++)
        {
            var buf = posSamples[i];
            if (buf is null || buf.Length < 4)
                return Array.Empty<PositionedFloatCandidate>();
            if (buf.Length < minLen)
                minLen = buf.Length;
        }

        const float maxAllowedAbs = MathF.Tau + 0.1f;
        var results = new List<PositionedFloatCandidate>();

        for (var off = 0; off + 4 <= minLen; off += 4)
        {
            var allValid = true;
            var changeCount = 0;
            var minVal = float.PositiveInfinity;
            var maxVal = float.NegativeInfinity;
            var maxStepDelta = 0f;
            uint prevU32 = 0;
            float prevF32 = 0f;
            var distinct = new List<float>(8);

            for (var s = 0; s < posSamples.Count; s++)
            {
                var buf = posSamples[s];
                var u32 = BitConverter.ToUInt32(buf, off);
                var f32 = BitConverter.ToSingle(buf, off);

                if (!float.IsFinite(f32) || MathF.Abs(f32) > maxAllowedAbs)
                {
                    allValid = false;
                    break;
                }

                if (f32 < minVal) minVal = f32;
                if (f32 > maxVal) maxVal = f32;

                if (s == 0)
                {
                    distinct.Add(MathF.Round(f32, 4));
                }
                else if (u32 != prevU32)
                {
                    changeCount++;
                    var step = MathF.Abs(f32 - prevF32);
                    if (step > maxStepDelta)
                        maxStepDelta = step;

                    var rounded = MathF.Round(f32, 4);
                    if (distinct.Count < 8 && !ContainsApprox(distinct, rounded))
                        distinct.Add(rounded);
                }

                prevU32 = u32;
                prevF32 = f32;
            }

            if (!allValid || changeCount < 2)
                continue;

            var totalSpan = maxVal - minVal;
            var maxDelta = MathF.Max(maxStepDelta, totalSpan);
            if (maxDelta <= 0.01f)
                continue;

            results.Add(new PositionedFloatCandidate(
                OffsetHex: $"+0x{off:X3}",
                Offset: off,
                ChangeCount: changeCount,
                MinVal: MathF.Round(minVal, 4),
                MaxVal: MathF.Round(maxVal, 4),
                MaxDelta: MathF.Round(maxDelta, 4),
                Samples: distinct));
        }

        results.Sort((a, b) =>
        {
            var cmp = b.ChangeCount.CompareTo(a.ChangeCount);
            return cmp != 0 ? cmp : a.Offset.CompareTo(b.Offset);
        });
        return results;
    }

    private static IReadOnlyList<ActorIntCandidate> AnalyzeActorInts(IReadOnlyList<byte[]> actorSamples)
    {
        if (actorSamples.Count < 2)
            return Array.Empty<ActorIntCandidate>();

        var minLen = int.MaxValue;
        for (var i = 0; i < actorSamples.Count; i++)
        {
            var buf = actorSamples[i];
            if (buf is null || buf.Length < 4)
                return Array.Empty<ActorIntCandidate>();
            if (buf.Length < minLen)
                minLen = buf.Length;
        }

        var results = new List<ActorIntCandidate>();

        for (var off = 0; off + 4 <= minLen; off += 4)
        {
            var changeCount = 0;
            var allSmall = true;
            var sawZero = false;
            var sawNonZero = false;
            var prevI32 = 0;
            var distinct = new List<int>(8);

            for (var s = 0; s < actorSamples.Count; s++)
            {
                var curI32 = BitConverter.ToInt32(actorSamples[s], off);
                if (curI32 is < 0 or > 100_000)
                    allSmall = false;
                if (curI32 == 0)
                    sawZero = true;
                else
                    sawNonZero = true;

                if (s == 0)
                {
                    distinct.Add(curI32);
                }
                else if (curI32 != prevI32)
                {
                    changeCount++;
                    if (distinct.Count < 8 && !distinct.Contains(curI32))
                        distinct.Add(curI32);
                }

                prevI32 = curI32;
            }

            var flipsZero = sawZero && sawNonZero;
            if (changeCount < 2 || (!allSmall && !flipsZero))
                continue;

            var u16Samples = new List<string>(distinct.Count);
            for (var i = 0; i < distinct.Count; i++)
            {
                var v = distinct[i];
                u16Samples.Add($"({(ushort)(v & 0xFFFF)},{(ushort)((uint)v >> 16)})");
            }

            results.Add(new ActorIntCandidate(
                OffsetHex: $"+0x{off:X3}",
                Offset: off,
                ChangeCount: changeCount,
                AllSmall: allSmall,
                FlipsZeroNonZero: flipsZero,
                Samples: distinct,
                LowHighU16Samples: u16Samples));
        }

        results.Sort((a, b) =>
        {
            var cmp = b.ChangeCount.CompareTo(a.ChangeCount);
            return cmp != 0 ? cmp : a.Offset.CompareTo(b.Offset);
        });
        return results;
    }

    private static IReadOnlyList<ActorPtrCandidate> AnalyzeActorPointers(
        IReadOnlyList<byte[]> actorSamples,
        Func<nint, byte[]?>? readHeapSnippet)
    {
        if (actorSamples.Count < 2)
            return Array.Empty<ActorPtrCandidate>();

        var minLen = int.MaxValue;
        for (var i = 0; i < actorSamples.Count; i++)
        {
            var buf = actorSamples[i];
            if (buf is null || buf.Length < 8)
                return Array.Empty<ActorPtrCandidate>();
            if (buf.Length < minLen)
                minLen = buf.Length;
        }

        var results = new List<ActorPtrCandidate>();

        for (var off = 0; off + 8 <= minLen; off += 8)
        {
            var changeCount = 0;
            var sawZero = false;
            var sawValidPtr = false;
            long prevI64 = 0;
            var distinctI64 = new List<long>(6);
            var distinctValidPtrs = new List<long>(8);
            var distinctValidPtrSet = new HashSet<long>();

            for (var s = 0; s < actorSamples.Count; s++)
            {
                var curI64 = BitConverter.ToInt64(actorSamples[s], off);
                if (curI64 == 0)
                    sawZero = true;
                if (IsUserHeapPtr(curI64))
                {
                    sawValidPtr = true;
                    if (distinctValidPtrSet.Add(curI64) && distinctValidPtrs.Count < 16)
                        distinctValidPtrs.Add(curI64);
                }

                if (s == 0)
                {
                    distinctI64.Add(curI64);
                }
                else if (curI64 != prevI64)
                {
                    changeCount++;
                    if (distinctI64.Count < 6 && !distinctI64.Contains(curI64))
                        distinctI64.Add(curI64);
                }

                prevI64 = curI64;
            }

            if (changeCount < 1 || !sawValidPtr)
                continue;
            if (!sawZero && distinctValidPtrSet.Count < 2)
                continue;

            var derefs = new List<ActorPtrDerefSnippet>(MaxDerefsPerOffset);
            if (readHeapSnippet is not null)
            {
                for (var p = 0; p < distinctValidPtrs.Count && derefs.Count < MaxDerefsPerOffset; p++)
                {
                    var ptrVal = distinctValidPtrs[p];
                    byte[]? snippet;
                    try
                    {
                        snippet = readHeapSnippet((nint)ptrVal);
                    }
                    catch
                    {
                        snippet = null;
                    }

                    if (snippet is null || snippet.Length < 4)
                        continue;

                    var inspectLen = Math.Min(snippet.Length, HeapSnippetLength);
                    var floats = new List<ActorPtrDerefFloat>();
                    var ints = new List<ActorPtrDerefInt>();

                    for (var sOff = 0; sOff + 4 <= inspectLen; sOff += 4)
                    {
                        var fv = BitConverter.ToSingle(snippet, sOff);
                        if (float.IsFinite(fv) && fv > 1e-4f && fv <= 30f)
                            floats.Add(new ActorPtrDerefFloat($"+0x{sOff:X2}", MathF.Round(fv, 4)));

                        var iv = BitConverter.ToInt32(snippet, sOff);
                        if (iv is > 0 and <= 100_000)
                            ints.Add(new ActorPtrDerefInt($"+0x{sOff:X2}", iv));
                    }

                    derefs.Add(new ActorPtrDerefSnippet(
                        PtrHex: $"0x{ptrVal:X16}",
                        FloatsIn0To30: floats,
                        NearbyInts: ints));
                }
            }

            var hexSamples = new List<string>(distinctI64.Count);
            for (var i = 0; i < distinctI64.Count; i++)
                hexSamples.Add($"0x{distinctI64[i]:X16}");

            results.Add(new ActorPtrCandidate(
                OffsetHex: $"+0x{off:X3}",
                Offset: off,
                ChangeCount: changeCount,
                SawZero: sawZero,
                DistinctValidPtrCount: distinctValidPtrSet.Count,
                SamplesHex: hexSamples,
                Derefs: derefs));
        }

        results.Sort((a, b) =>
        {
            var cmp = b.ChangeCount.CompareTo(a.ChangeCount);
            return cmp != 0 ? cmp : a.Offset.CompareTo(b.Offset);
        });
        return results;
    }

    private void RunCaptureLoop(ProbeStartContext ctx, CancellationToken ct)
    {
        try
        {
            var safeBossName = SanitizeFileNameSegment(ExtractShortName(ctx.BossMetadata));
            _log?.Invoke($"[BOSS-SYSID] Probe started ({_durationSec}s @ {_targetHz}Hz) boss={safeBossName} id=0x{ctx.BossId:X8} area={ctx.AreaCode}");

            var intervalMs = Math.Clamp(1000 / _targetHz, 20, 200);
            var durationMs = (long)_durationSec * 1000L;

            var lpAddr = SafePtr(_reader, ctx.AreaInstance + Poe2.AreaInstance.LocalPlayer);
            var lpComps = lpAddr != 0 ? ResolveComponents(_reader, lpAddr) : default;
            var lpLifeAddr = lpAddr != 0 ? ResolveSingleComponent(_reader, lpAddr, "Life") : 0;
            var lpHealthOff = ResolveHealthOffset(_reader, lpLifeAddr);

            var bossAddr = ctx.BossAddress;
            var bossComps = bossAddr != 0 ? ResolveComponents(_reader, bossAddr) : default;

            var entCache = new Dictionary<nint, CachedEntityComponents>(1024);
            var lifecycles = new Dictionary<uint, TrackedEntityLifecycle>(2048);
            var hpDrops = new List<TrackedHpDrop>(32);

            var bossPosSamples = new List<byte[]>(_durationSec * _targetHz + 4);
            var bossActorSamples = new List<byte[]>(_durationSec * _targetHz + 4);
            var lpPosSamples = new List<byte[]>(_durationSec * _targetHz + 4);
            var lpActorSamples = new List<byte[]>(_durationSec * _targetHz + 4);
            var cachedHeapSnippets = new Dictionary<nint, byte[]?>();

            var nodeQueue = new Queue<nint>(512);
            var nodeVisited = new HashSet<nint>(1024);
            var nodeBuf = new byte[0x30];
            var actorScratch = new byte[ActorBufferLength];
            var posScratch = new byte[PositionedBufferLength];

            NumVec2? lastKnownPlayerGrid = ctx.InitialPlayerGrid;
            int? prevHpCur = null;
            var totalTicks = 0;
            var sw = Stopwatch.StartNew();

            while (!ct.IsCancellationRequested)
            {
                var tMs = sw.ElapsedMilliseconds;
                if (totalTicks > 0 && tMs >= durationMs)
                    break;

                // Stop gracefully if the zone changed or area instance became invalid.
                if (_reader.TryReadStruct<uint>(ctx.AreaInstance + Poe2.AreaInstance.CurrentAreaHash, out var liveHash)
                    && ctx.AreaHash != 0
                    && liveHash != ctx.AreaHash)
                {
                    break;
                }

                var tickIdx = totalTicks;

                // Update LocalPlayer position & HP drops.
                if (lpAddr != 0)
                {
                    if (lpComps.Render != 0
                        && _reader.TryReadStruct<Vector3>(lpComps.Render + Poe2.Render.CurrentWorldPosition, out var lpWorld)
                        && float.IsFinite(lpWorld.X) && float.IsFinite(lpWorld.Y))
                    {
                        lastKnownPlayerGrid = new NumVec2(
                            lpWorld.X / Poe2.WorldToGridRatio,
                            lpWorld.Y / Poe2.WorldToGridRatio);
                    }

                    if (lpLifeAddr != 0
                        && _reader.TryReadStruct<VitalStruct>(lpLifeAddr + lpHealthOff, out var hp)
                        && hp.Max > 0)
                    {
                        if (prevHpCur.HasValue && hp.Current < prevHpCur.Value)
                        {
                            hpDrops.Add(new TrackedHpDrop(
                                TMs: tMs,
                                PrevHp: prevHpCur.Value,
                                HpCur: hp.Current,
                                Drop: prevHpCur.Value - hp.Current,
                                PlayerGrid: lastKnownPlayerGrid));
                        }
                        prevHpCur = hp.Current;
                    }
                }

                // Walk AreaInstance.AwakeEntities (<= 4096 nodes) with ZERO filtering.
                var head = SafePtr(_reader, ctx.AreaInstance + Poe2.AreaInstance.AwakeEntities);
                _reader.TryReadStruct<int>(ctx.AreaInstance + Poe2.AreaInstance.AwakeEntities + 8, out var mapSize);
                if (head != 0 && mapSize > 0 && mapSize <= 200_000)
                {
                    var root = SafePtr(_reader, head + Poe2.StdMapNode.Parent);
                    nodeQueue.Clear();
                    nodeVisited.Clear();
                    if (root != 0)
                        nodeQueue.Enqueue(root);

                    while (nodeQueue.Count > 0 && nodeVisited.Count < MaxNodesPerTick)
                    {
                        var node = nodeQueue.Dequeue();
                        if (node == 0 || node == head || !nodeVisited.Add(node))
                            continue;
                        if (_reader.TryReadBytes(node, nodeBuf) < nodeBuf.Length)
                            continue;
                        if (nodeBuf[Poe2.StdMapNode.IsNil] != 0)
                            continue;

                        var id = BitConverter.ToUInt32(nodeBuf, Poe2.StdMapNode.KeyId);
                        var entAddr = (nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.ValueEntityPtr);
                        nodeQueue.Enqueue((nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.Left));
                        nodeQueue.Enqueue((nint)BitConverter.ToInt64(nodeBuf, Poe2.StdMapNode.Right));

                        if (entAddr == 0)
                            continue;

                        if (!entCache.TryGetValue(entAddr, out var cached) || cached.Id != id)
                        {
                            var meta = ReadEntityMetadata(_reader, entAddr);
                            var comps = ResolveComponents(_reader, entAddr);
                            cached = new CachedEntityComponents(id, meta, comps.Render, comps.Positioned, comps.Actor);
                            entCache[entAddr] = cached;
                        }

                        if (bossAddr == 0 && id == ctx.BossId)
                        {
                            bossAddr = entAddr;
                            bossComps = new EntityComponentAddrs(cached.Render, cached.Positioned, cached.Actor);
                        }

                        byte reaction = 0;
                        if (cached.Positioned != 0
                            && _reader.TryReadStruct<byte>(cached.Positioned + Poe2.Positioned.Reaction, out var rVal))
                        {
                            reaction = rVal;
                        }

                        NumVec2? gridPos = null;
                        float distToPlayer = -1f;
                        if (cached.Render != 0
                            && _reader.TryReadStruct<Vector3>(cached.Render + Poe2.Render.CurrentWorldPosition, out var wp)
                            && float.IsFinite(wp.X) && float.IsFinite(wp.Y) && float.IsFinite(wp.Z))
                        {
                            var gp = new NumVec2(wp.X / Poe2.WorldToGridRatio, wp.Y / Poe2.WorldToGridRatio);
                            gridPos = gp;
                            if (lastKnownPlayerGrid is { } pg)
                            {
                                var d = NumVec2.Distance(gp, pg);
                                if (float.IsFinite(d))
                                    distToPlayer = d;
                            }
                        }

                        if (!lifecycles.TryGetValue(id, out var lc))
                        {
                            lc = new TrackedEntityLifecycle(
                                Id: id,
                                Metadata: cached.Metadata,
                                HasRender: cached.Render != 0,
                                HasPositioned: cached.Positioned != 0,
                                HasActor: cached.Actor != 0,
                                FirstSeenMs: tMs,
                                SpawnedAfterStart: tickIdx > 0);
                            lifecycles[id] = lc;
                        }

                        lc.Observe(entAddr, reaction, gridPos, distToPlayer, tMs, tickIdx);
                    }
                }

                // Sample Boss Actor (768B) & Positioned (704B) raw byte buffers.
                if (bossComps.Positioned != 0
                    && _reader.TryReadBytes(bossComps.Positioned, posScratch) == PositionedBufferLength)
                {
                    var copy = new byte[PositionedBufferLength];
                    Buffer.BlockCopy(posScratch, 0, copy, 0, PositionedBufferLength);
                    bossPosSamples.Add(copy);
                }

                if (bossComps.Actor != 0
                    && _reader.TryReadBytes(bossComps.Actor, actorScratch) == ActorBufferLength)
                {
                    var copy = new byte[ActorBufferLength];
                    Buffer.BlockCopy(actorScratch, 0, copy, 0, ActorBufferLength);
                    bossActorSamples.Add(copy);
                    CacheTransientHeapPointers(_reader, copy, cachedHeapSnippets);
                }

                // Sample LocalPlayer Actor & Positioned raw byte buffers.
                if (lpComps.Positioned != 0
                    && _reader.TryReadBytes(lpComps.Positioned, posScratch) == PositionedBufferLength)
                {
                    var copy = new byte[PositionedBufferLength];
                    Buffer.BlockCopy(posScratch, 0, copy, 0, PositionedBufferLength);
                    lpPosSamples.Add(copy);
                }

                if (lpComps.Actor != 0
                    && _reader.TryReadBytes(lpComps.Actor, actorScratch) == ActorBufferLength)
                {
                    var copy = new byte[ActorBufferLength];
                    Buffer.BlockCopy(actorScratch, 0, copy, 0, ActorBufferLength);
                    lpActorSamples.Add(copy);
                    CacheTransientHeapPointers(_reader, copy, cachedHeapSnippets);
                }

                totalTicks++;

                var nextTargetMs = (long)totalTicks * intervalMs;
                if (nextTargetMs >= durationMs)
                    break;

                var sleepMs = (int)(nextTargetMs - sw.ElapsedMilliseconds);
                if (sleepMs > 0 && ct.WaitHandle.WaitOne(sleepMs))
                    break;
            }

            sw.Stop();
            var elapsedMs = sw.ElapsedMilliseconds;
            var actualHz = elapsedMs > 0 ? totalTicks * 1000.0 / elapsedMs : 0.0;

            foreach (var lc in lifecycles.Values)
                lc.DespawnedBeforeEnd = totalTicks > 0 && lc.LastSeenTick < totalTicks - 1;

            byte[]? ReadSnippet(nint ptr)
            {
                if (cachedHeapSnippets.TryGetValue(ptr, out var cachedBuf))
                    return cachedBuf;

                if (!IsUserHeapPtr((long)ptr))
                    return null;

                var buf = new byte[HeapSnippetLength];
                var read = _reader.TryReadBytes(ptr, buf);
                if (read < 4)
                    return null;
                if (read < buf.Length)
                    Array.Resize(ref buf, read);
                return buf;
            }

            var bossDiff = AnalyzeDifferentialBuffers(bossPosSamples, bossActorSamples, ReadSnippet);
            var lpDiff = AnalyzeDifferentialBuffers(lpPosSamples, lpActorSamples, ReadSnippet);

            var hpDropReports = BuildHpDropReports(hpDrops, lifecycles);
            var dynamicEntities = lifecycles.Values
                .Where(e => e.SpawnedAfterStart || e.DespawnedBeforeEnd)
                .OrderBy(e => SortDistKey(e.MinDistToPlayer))
                .ThenBy(e => e.FirstSeenMs)
                .Select(e => SerializeLifecycle(e))
                .ToList();

            var allEntities = lifecycles.Values
                .OrderByDescending(e => e.SpawnedAfterStart || e.DespawnedBeforeEnd)
                .ThenBy(e => SortDistKey(e.MinDistToPlayer))
                .ThenBy(e => e.Id)
                .Select(e => SerializeLifecycle(e))
                .ToList();

            var report = new
            {
                capturedAtUtc = DateTime.UtcNow.ToString("O"),
                summary = new
                {
                    areaCode = ctx.AreaCode,
                    areaHash = ctx.AreaHash,
                    playerName = ctx.PlayerName,
                    playerLevel = ctx.PlayerLevel,
                    bossId = ctx.BossId,
                    bossIdHex = $"0x{ctx.BossId:X8}",
                    bossMetadata = ctx.BossMetadata,
                    bossShortName = safeBossName,
                    durationSecRequested = _durationSec,
                    elapsedMs,
                    targetHz = _targetHz,
                    intervalMs,
                    totalTicks,
                    actualHz = Math.Round(actualHz, 2),
                    totalEntitiesSeen = lifecycles.Count,
                    spawnedAfterStartCount = lifecycles.Values.Count(e => e.SpawnedAfterStart),
                    despawnedBeforeEndCount = lifecycles.Values.Count(e => e.DespawnedBeforeEnd),
                    visualIdEntitiesCount = lifecycles.Values.Count(e => e.Id >= Poe2.EntityList.VisualIdThreshold),
                    noRenderEntitiesCount = lifecycles.Values.Count(e => !e.HasRender),
                    hpDropCount = hpDrops.Count,
                    cancelled = ct.IsCancellationRequested,
                },
                hpDrops = hpDropReports,
                spawnedOrDespawnedEntities = dynamicEntities,
                memoryDiff = new
                {
                    primaryBoss = new
                    {
                        id = ctx.BossId,
                        entityAddrHex = $"0x{bossAddr:X16}",
                        metadata = ctx.BossMetadata,
                        actorAddrHex = $"0x{bossComps.Actor:X16}",
                        positionedAddrHex = $"0x{bossComps.Positioned:X16}",
                        diff = bossDiff,
                    },
                    localPlayer = new
                    {
                        entityAddrHex = $"0x{lpAddr:X16}",
                        actorAddrHex = $"0x{lpComps.Actor:X16}",
                        positionedAddrHex = $"0x{lpComps.Positioned:X16}",
                        diff = lpDiff,
                    },
                },
                allEntities,
            };

            Directory.CreateDirectory(_outputDir);
            var fileName = $"boss_probe_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{safeBossName}.json";
            var outPath = Path.Combine(_outputDir, fileName);
            var json = JsonSerializer.Serialize(report, JsonOptions);
            File.WriteAllText(outPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            LastOutputPath = outPath;

            _log?.Invoke(
                $"[BOSS-SYSID] Saved {fileName}: ticks={totalTicks} ({actualHz:F1}Hz) ents={lifecycles.Count} " +
                $"spawned={lifecycles.Values.Count(e => e.SpawnedAfterStart)} hpDrops={hpDrops.Count} " +
                $"bossDiff(posF32={bossDiff.PositionedFloatCandidates.Count},actI32={bossDiff.ActorIntCandidates.Count},actPtr={bossDiff.ActorPtrCandidates.Count})");
        }
        catch (OperationCanceledException)
        {
            _log?.Invoke("[BOSS-SYSID] Probe cancelled.");
        }
        catch (Exception ex)
        {
            _log?.Invoke($"[BOSS-SYSID] Probe failed: {ex.Message}");
        }
        finally
        {
            Volatile.Write(ref _isRunning, 0);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        CancellationTokenSource? cts;
        Thread? worker;
        lock (_gate)
        {
            cts = _cts;
            worker = _workerThread;
        }

        try { cts?.Cancel(); } catch (ObjectDisposedException) { }

        if (worker is not null && worker.IsAlive && worker != Thread.CurrentThread)
        {
            try { worker.Join(1500); } catch { }
        }

        lock (_gate)
        {
            _cts?.Dispose();
            _cts = null;
            _workerThread = null;
        }
    }

    private static List<object> BuildHpDropReports(
        List<TrackedHpDrop> hpDrops,
        Dictionary<uint, TrackedEntityLifecycle> lifecycles)
    {
        var reports = new List<object>(hpDrops.Count);
        foreach (var drop in hpDrops)
        {
            var windowStart = drop.TMs - 1200L;
            var windowEnd = drop.TMs + 200L;

            var activeInWindow = lifecycles.Values
                .Where(e => e.FirstSeenMs <= windowEnd && e.LastSeenMs >= windowStart)
                .OrderBy(e => SortDistKey(e.MinDistToPlayer))
                .ThenByDescending(e => e.SpawnedAfterStart)
                .ThenBy(e => e.FirstSeenMs)
                .ToList();

            var spawnedInWindow = activeInWindow
                .Where(e => e.SpawnedAfterStart && e.FirstSeenMs >= windowStart && e.FirstSeenMs <= windowEnd)
                .ToList();

            var merged = new List<TrackedEntityLifecycle>();
            var seenIds = new HashSet<uint>();
            foreach (var e in spawnedInWindow)
            {
                if (seenIds.Add(e.Id))
                    merged.Add(e);
            }
            foreach (var e in activeInWindow.Take(60))
            {
                if (seenIds.Add(e.Id))
                    merged.Add(e);
            }

            merged.Sort((a, b) =>
            {
                var cmp = SortDistKey(a.MinDistToPlayer).CompareTo(SortDistKey(b.MinDistToPlayer));
                return cmp != 0 ? cmp : a.FirstSeenMs.CompareTo(b.FirstSeenMs);
            });

            reports.Add(new
            {
                tMs = drop.TMs,
                prevHp = drop.PrevHp,
                hpCur = drop.HpCur,
                drop = drop.Drop,
                playerGrid = drop.PlayerGrid is { } pg ? new[] { MathF.Round(pg.X, 2), MathF.Round(pg.Y, 2) } : null,
                spawnedInWindowCount = spawnedInWindow.Count,
                activeInWindowCount = activeInWindow.Count,
                correlatedEntities = merged.Select(e =>
                    SerializeLifecycle(e, spawnedInWindow: e.SpawnedAfterStart && e.FirstSeenMs >= windowStart && e.FirstSeenMs <= windowEnd)).ToList(),
            });
        }
        return reports;
    }

    private static object SerializeLifecycle(TrackedEntityLifecycle lc, bool? spawnedInWindow = null) => new
    {
        id = lc.Id,
        idHex = $"0x{lc.Id:X8}",
        isVisualId = lc.Id >= Poe2.EntityList.VisualIdThreshold,
        lastAddrHex = $"0x{lc.LastAddr:X16}",
        metadata = lc.Metadata,
        hasRender = lc.HasRender,
        hasPositioned = lc.HasPositioned,
        hasActor = lc.HasActor,
        reaction = lc.Reaction,
        firstSeenMs = lc.FirstSeenMs,
        lastSeenMs = lc.LastSeenMs,
        seenCount = lc.SeenCount,
        spawnedAfterStart = lc.SpawnedAfterStart,
        despawnedBeforeEnd = lc.DespawnedBeforeEnd,
        spawnedInWindow,
        minDistToPlayer = lc.MinDistToPlayer >= 0f ? MathF.Round(lc.MinDistToPlayer, 2) : -1f,
        lastPos = lc.LastGrid is { } g ? new[] { MathF.Round(g.X, 2), MathF.Round(g.Y, 2) } : null,
        movedCells = MathF.Round(lc.MovedCells, 2),
    };

    private static void CacheTransientHeapPointers(
        MemoryReader reader,
        byte[] actorBuf,
        Dictionary<nint, byte[]?> cache)
    {
        if (cache.Count >= MaxLiveCachedSnippets)
            return;

        for (var off = 0; off + 8 <= actorBuf.Length && cache.Count < MaxLiveCachedSnippets; off += 8)
        {
            var raw = BitConverter.ToInt64(actorBuf, off);
            if (!IsUserHeapPtr(raw))
                continue;
            var ptr = (nint)raw;
            if (cache.ContainsKey(ptr))
                continue;

            var snippet = new byte[HeapSnippetLength];
            var read = reader.TryReadBytes(ptr, snippet);
            if (read >= 4)
            {
                if (read < snippet.Length)
                    Array.Resize(ref snippet, read);
                cache[ptr] = snippet;
            }
            else
            {
                cache[ptr] = null;
            }
        }
    }

    private static int ResolveHealthOffset(MemoryReader reader, nint lifeComp)
    {
        if (lifeComp == 0)
            return Poe2.Life.Health;
        if (reader.TryReadStruct<VitalStruct>(lifeComp + Poe2.Life.Health, out var h) && h.LooksValid())
            return Poe2.Life.Health;

        for (var off = 0x80; off <= 0x400; off += 4)
        {
            if (reader.TryReadStruct<VitalStruct>(lifeComp + off, out var v) && v.LooksValid())
                return off;
        }
        return Poe2.Life.Health;
    }

    private static EntityComponentAddrs ResolveComponents(MemoryReader reader, nint entity)
    {
        nint render = 0, positioned = 0, actor = 0;
        var details = SafePtr(reader, entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return default;
        var lookup = SafePtr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr);
        if (lookup == 0) return default;
        if (!reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var compList)) return default;
        var compCount = ((long)compList.Last - (long)compList.First) / 8;
        if (compCount is <= 0 or > 256) return default;

        var bFirst = SafePtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
        if (!reader.TryReadStruct<nint>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8, out var bLast)) return default;
        var entries = ((long)bLast - (long)bFirst) / Poe2.ComponentLookUp.EntryStride;
        if (bFirst == 0 || entries is <= 0 or > 256) return default;

        for (long i = 0; i < entries; i++)
        {
            var e = bFirst + (nint)(i * Poe2.ComponentLookUp.EntryStride);
            if (!reader.TryReadStruct<int>(e + 8, out var index) || index < 0 || index >= compCount) continue;
            var name = reader.ReadStringUtf8(SafePtr(reader, e), 32);
            if (name == "Render")
                render = SafePtr(reader, compList.First + (nint)(index * 8));
            else if (name == "Positioned")
                positioned = SafePtr(reader, compList.First + (nint)(index * 8));
            else if (name == "Actor")
                actor = SafePtr(reader, compList.First + (nint)(index * 8));

            if (render != 0 && positioned != 0 && actor != 0)
                break;
        }

        return new EntityComponentAddrs(render, positioned, actor);
    }

    private static nint ResolveSingleComponent(MemoryReader reader, nint entity, string targetName)
    {
        var details = SafePtr(reader, entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return 0;
        var lookup = SafePtr(reader, details + Poe2.EntityDetails.ComponentLookUpPtr);
        if (lookup == 0) return 0;
        if (!reader.TryReadStruct<StdVector>(entity + Poe2.Entity.ComponentList, out var compList)) return 0;
        var compCount = ((long)compList.Last - (long)compList.First) / 8;
        if (compCount is <= 0 or > 256) return 0;

        var bFirst = SafePtr(reader, lookup + Poe2.ComponentLookUp.NameAndIndexBucket);
        if (!reader.TryReadStruct<nint>(lookup + Poe2.ComponentLookUp.NameAndIndexBucket + 8, out var bLast)) return 0;
        var entries = ((long)bLast - (long)bFirst) / Poe2.ComponentLookUp.EntryStride;
        if (bFirst == 0 || entries is <= 0 or > 256) return 0;

        for (long i = 0; i < entries; i++)
        {
            var e = bFirst + (nint)(i * Poe2.ComponentLookUp.EntryStride);
            if (!reader.TryReadStruct<int>(e + 8, out var index) || index < 0 || index >= compCount) continue;
            if (reader.ReadStringUtf8(SafePtr(reader, e), 32) == targetName)
                return SafePtr(reader, compList.First + (nint)(index * 8));
        }

        return 0;
    }

    private static string ReadEntityMetadata(MemoryReader reader, nint entity)
    {
        var details = SafePtr(reader, entity + Poe2.Entity.EntityDetailsPtr);
        if (details == 0) return string.Empty;
        return ReadStdWString(reader, details + Poe2.EntityDetails.Name);
    }

    private static string ReadStdWString(MemoryReader reader, nint addr)
    {
        if (!reader.TryReadStruct<int>(addr + 0x10, out var len) || len <= 0 || len > 1024)
            return string.Empty;
        if (len < 8)
            return reader.ReadStringUtf16(addr, len);
        var ptr = SafePtr(reader, addr);
        return ptr == 0 ? string.Empty : reader.ReadStringUtf16(ptr, len);
    }

    private static nint SafePtr(MemoryReader reader, nint addr)
    {
        if (addr == 0 || !reader.TryReadStruct<nint>(addr, out var p))
            return 0;
        return IsUserHeapPtr((long)p) ? p : 0;
    }

    private static bool IsUserHeapPtr(long value) => value > 0x10000L && value < 0x7FFFFFFFFFFFL;

    private static bool ContainsApprox(List<float> values, float candidate)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (MathF.Abs(values[i] - candidate) < 1e-4f)
                return true;
        }
        return false;
    }

    private static float SortDistKey(float dist) => dist >= 0f ? dist : float.MaxValue;

    private static string ExtractShortName(string metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return "unknown_boss";
        var slash = metadata.LastIndexOf('/');
        var tail = slash >= 0 && slash + 1 < metadata.Length ? metadata[(slash + 1)..] : metadata;
        var at = tail.IndexOf('@');
        if (at >= 0)
            tail = tail[..at];
        return string.IsNullOrWhiteSpace(tail) ? "unknown_boss" : tail;
    }

    private static string SanitizeFileNameSegment(string raw)
    {
        var sb = new StringBuilder(Math.Min(raw.Length, 48));
        foreach (var ch in raw)
        {
            if (sb.Length >= 48) break;
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-')
                sb.Append(ch);
        }
        return sb.Length > 0 ? sb.ToString() : "boss";
    }

    private readonly record struct EntityComponentAddrs(nint Render, nint Positioned, nint Actor);

    private sealed record CachedEntityComponents(uint Id, string Metadata, nint Render, nint Positioned, nint Actor);

    private sealed record TrackedHpDrop(long TMs, int PrevHp, int HpCur, int Drop, NumVec2? PlayerGrid);

    private sealed record ProbeStartContext(
        nint AreaInstance,
        uint AreaHash,
        string AreaCode,
        string PlayerName,
        int PlayerLevel,
        NumVec2 InitialPlayerGrid,
        uint BossId,
        nint BossAddress,
        string BossMetadata);

    private sealed class TrackedEntityLifecycle
    {
        public uint Id { get; }
        public nint LastAddr { get; private set; }
        public string Metadata { get; }
        public bool HasRender { get; }
        public bool HasPositioned { get; }
        public bool HasActor { get; }
        public byte Reaction { get; private set; }
        public long FirstSeenMs { get; }
        public long LastSeenMs { get; private set; }
        public int LastSeenTick { get; private set; }
        public int SeenCount { get; private set; }
        public bool SpawnedAfterStart { get; }
        public bool DespawnedBeforeEnd { get; set; }
        public float MinDistToPlayer { get; private set; } = -1f;
        public NumVec2? LastGrid { get; private set; }
        public float MovedCells { get; private set; }

        public TrackedEntityLifecycle(
            uint Id,
            string Metadata,
            bool HasRender,
            bool HasPositioned,
            bool HasActor,
            long FirstSeenMs,
            bool SpawnedAfterStart)
        {
            this.Id = Id;
            this.Metadata = Metadata;
            this.HasRender = HasRender;
            this.HasPositioned = HasPositioned;
            this.HasActor = HasActor;
            this.FirstSeenMs = FirstSeenMs;
            LastSeenMs = FirstSeenMs;
            this.SpawnedAfterStart = SpawnedAfterStart;
        }

        public void Observe(nint addr, byte reaction, NumVec2? gridPos, float distToPlayer, long tMs, int tickIdx)
        {
            LastAddr = addr;
            Reaction = reaction;
            LastSeenMs = tMs;
            LastSeenTick = tickIdx;
            SeenCount++;

            if (distToPlayer >= 0f && (MinDistToPlayer < 0f || distToPlayer < MinDistToPlayer))
                MinDistToPlayer = distToPlayer;

            if (gridPos is { } gp)
            {
                if (LastGrid is { } prev)
                {
                    var step = NumVec2.Distance(prev, gp);
                    if (float.IsFinite(step))
                        MovedCells += step;
                }
                LastGrid = gp;
            }
        }
    }
}
