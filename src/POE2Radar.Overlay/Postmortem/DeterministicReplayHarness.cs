using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vector2 = System.Numerics.Vector2;
using POE2Radar.Core.Agent;
using POE2Radar.Core.Combat;
using POE2Radar.Core.Game;
using POE2Radar.Overlay.Simulation;

namespace POE2Radar.Overlay.Postmortem;

public sealed record ReplaySampleTick(
    int FrameIndex,
    long VirtualMs,
    float HpPct,
    SubsumptionBand Band,
    AgentIntentKind IntentKind,
    Vector2 TargetGrid,
    uint TargetEntityId,
    string ActiveHtnTask,
    string Summary);

public sealed record DeterministicReplayReport(
    string IncidentId,
    string AreaCode,
    int FramesReplayed,
    long WallTimeMs,
    string DigestSha256,
    IReadOnlyDictionary<string, int> BandCounts,
    IReadOnlyDictionary<string, int> IntentCounts,
    int HazardEvasionTicks,
    int SurvivalFlaskTicks,
    int CombatTicks,
    int ObjectiveTicks,
    int InvalidDecorClicks,
    IReadOnlyList<ReplaySampleTick> SampleTicks);

public static class DeterministicReplayHarness
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly string[] InvalidDecorMarkers =
    [
        "RitualRuneObject",
        "RitualRuneLight",
        "BloodPool",
        "BossRitualForceField",
        "ForceField",
    ];

    public static IncidentBundle LoadBundle(string jsonPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonPath);
        if (!File.Exists(jsonPath))
            throw new FileNotFoundException($"Incident bundle not found: {jsonPath}", jsonPath);

        var json = File.ReadAllText(jsonPath, Encoding.UTF8);
        return JsonSerializer.Deserialize<IncidentBundle>(json, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize IncidentBundle from {jsonPath}");
    }

    public static DeterministicReplayReport ReplayFile(
        string jsonPath,
        IReadOnlyList<MissionStepSpec>? mission = null,
        ReactiveAgentKernel? kernel = null,
        int costmapHalfExtent = 48)
    {
        var bundle = LoadBundle(jsonPath);
        return ReplayBundle(bundle, mission, kernel, costmapHalfExtent);
    }

    public static DeterministicReplayReport ReplayBundle(
        IncidentBundle bundle,
        IReadOnlyList<MissionStepSpec>? mission = null,
        ReactiveAgentKernel? kernel = null,
        int costmapHalfExtent = 48)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var sw = Stopwatch.StartNew();
        var activeKernel = kernel ?? new ReactiveAgentKernel();
        var blackboard = new AgentBlackboard();
        var velocityTracker = new TargetVelocityTracker();
        var terrain = DecodeTerrain(bundle.Terrain);

        var bandCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var intentCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var sampleTicks = new List<ReplaySampleTick>(16);
        var digestBuilder = new StringBuilder(Math.Max(256, bundle.Frames.Count * 72));

        var hazardEvasionTicks = 0;
        var survivalFlaskTicks = 0;
        var combatTicks = 0;
        var objectiveTicks = 0;
        var invalidDecorClicks = 0;
        uint lastAreaHash = 0;
        SubsumptionBand? lastBand = null;
        AgentIntentKind? lastIntent = null;

        for (int i = 0; i < bundle.Frames.Count; i++)
        {
            var rec = bundle.Frames[i];
            if (lastAreaHash != 0 && rec.AreaHash != 0 && rec.AreaHash != lastAreaHash)
            {
                velocityTracker.Clear();
                blackboard.OnZoneChanged();
            }
            if (rec.AreaHash != 0)
                lastAreaHash = rec.AreaHash;

            var entities = ConvertEntities(rec.Entities);
            for (int e = 0; e < entities.Count; e++)
                velocityTracker.ObserveOne(rec.VirtualMs, entities[e].Id, entities[e].Grid);

            var vitals = new Poe2Live.Vitals(
                HpCur: rec.HpCur,
                HpUnreserved: rec.HpMax,
                ManaCur: (int)MathF.Round(rec.ManaCur),
                ManaUnreserved: (int)MathF.Round(rec.ManaMax),
                EsCur: (int)MathF.Round(rec.EsPct),
                EsUnreserved: rec.EsPct > 0f ? 100 : 0);

            var inventoryUi = rec.IsVendorOpen || rec.IsInventoryOpen
                ? new Poe2Live.InventoryUiInfo(
                    IsInventoryOpen: rec.IsInventoryOpen,
                    IsVendorWindowOpen: rec.IsVendorOpen,
                    Gold: 0,
                    GridAbsX: 0f,
                    GridAbsY: 0f,
                    GridWidth: 0f,
                    GridHeight: 0f,
                    Items: Array.Empty<Poe2Live.InventorySlotItem>(),
                    OccupiedCells: 0)
                : null;
            var npcDialog = rec.IsDialogOpen
                ? new Poe2Live.NpcDialogInfo(true, "", Array.Empty<Poe2Live.UiNode>())
                : null;

            var frame = PerceptionProjection.Project(
                virtualMs: rec.VirtualMs,
                inGame: rec.InGame,
                areaCode: rec.AreaCode,
                areaHash: rec.AreaHash,
                playerGrid: new Vector2(rec.PlayerX, rec.PlayerY),
                vitals: vitals,
                entities: entities,
                terrain: terrain,
                velocityTracker: velocityTracker,
                inventoryUi: inventoryUi,
                npcDialog: npcDialog);

            var costmap = LayeredCostmap.Build(frame, halfExtent: costmapHalfExtent);
            var tick = activeKernel.Step(frame, costmap, blackboard, mission);

            var bandKey = tick.Band.ToString();
            bandCounts[bandKey] = bandCounts.TryGetValue(bandKey, out var bc) ? bc + 1 : 1;

            var intentKey = tick.Intent.Kind.ToString();
            intentCounts[intentKey] = intentCounts.TryGetValue(intentKey, out var ic) ? ic + 1 : 1;

            if (tick.Band == SubsumptionBand.HazardDodge)
                hazardEvasionTicks++;
            else if (tick.Band == SubsumptionBand.Survival && tick.Intent.Kind == AgentIntentKind.UseLifeFlask)
                survivalFlaskTicks++;
            else if (tick.Band == SubsumptionBand.Combat)
                combatTicks++;
            else if (tick.Band == SubsumptionBand.Objective)
                objectiveTicks++;

            if (IsInvalidDecorClick(tick.Intent, rec.Entities))
                invalidDecorClicks++;

            digestBuilder.Append(rec.VirtualMs.ToString(CultureInfo.InvariantCulture));
            digestBuilder.Append('|').Append(bandKey);
            digestBuilder.Append('|').Append(intentKey);
            digestBuilder.Append('|').Append(MathF.Round(tick.Intent.TargetGrid.X, 1).ToString("F1", CultureInfo.InvariantCulture));
            digestBuilder.Append(',').Append(MathF.Round(tick.Intent.TargetGrid.Y, 1).ToString("F1", CultureInfo.InvariantCulture));
            digestBuilder.Append('|').Append(tick.Intent.TargetEntityId.ToString(CultureInfo.InvariantCulture));
            digestBuilder.Append('|').Append(tick.ActiveHtnTask);
            digestBuilder.Append('\n');

            if (sampleTicks.Count < 16 && (lastBand != tick.Band || lastIntent != tick.Intent.Kind))
            {
                sampleTicks.Add(new ReplaySampleTick(
                    FrameIndex: i,
                    VirtualMs: rec.VirtualMs,
                    HpPct: frame.HpPct,
                    Band: tick.Band,
                    IntentKind: tick.Intent.Kind,
                    TargetGrid: tick.Intent.TargetGrid,
                    TargetEntityId: tick.Intent.TargetEntityId,
                    ActiveHtnTask: tick.ActiveHtnTask,
                    Summary: tick.Summary));
                lastBand = tick.Band;
                lastIntent = tick.Intent.Kind;
            }
        }

        sw.Stop();
        var digestBytes = SHA256.HashData(Encoding.UTF8.GetBytes(digestBuilder.ToString()));
        var digestHex = Convert.ToHexString(digestBytes).ToLowerInvariant();

        return new DeterministicReplayReport(
            IncidentId: bundle.IncidentId,
            AreaCode: bundle.AreaCode,
            FramesReplayed: bundle.Frames.Count,
            WallTimeMs: sw.ElapsedMilliseconds,
            DigestSha256: digestHex,
            BandCounts: bandCounts,
            IntentCounts: intentCounts,
            HazardEvasionTicks: hazardEvasionTicks,
            SurvivalFlaskTicks: survivalFlaskTicks,
            CombatTicks: combatTicks,
            ObjectiveTicks: objectiveTicks,
            InvalidDecorClicks: invalidDecorClicks,
            SampleTicks: sampleTicks);
    }

    public static string FormatReport(DeterministicReplayReport report)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine($"[BLACKBOX-REPLAY] Incident={report.IncidentId} Area={report.AreaCode} Frames={report.FramesReplayed} Elapsed={report.WallTimeMs}ms");
        sb.AppendLine($"  DigestSha256: {report.DigestSha256}");
        sb.AppendLine($"  Bands: {string.Join(", ", report.BandCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"))}");
        sb.AppendLine($"  Intents: {string.Join(", ", report.IntentCounts.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"))}");
        sb.AppendLine($"  Metrics: HazardEvasion={report.HazardEvasionTicks}, SurvivalFlask={report.SurvivalFlaskTicks}, Combat={report.CombatTicks}, Objective={report.ObjectiveTicks}, InvalidDecorClicks={report.InvalidDecorClicks}");
        for (int i = 0; i < report.SampleTicks.Count; i++)
        {
            var t = report.SampleTicks[i];
            sb.AppendLine(
                $"  [#{t.FrameIndex:D3} t={t.VirtualMs}ms hp={t.HpPct:F1}%] {t.Band} -> {t.IntentKind} @({t.TargetGrid.X:F1},{t.TargetGrid.Y:F1}) id={t.TargetEntityId} {t.Summary}");
        }
        return sb.ToString();
    }

    private static Poe2Live.TerrainData? DecodeTerrain(FlightRecorderTerrain? terrain)
    {
        if (terrain is null || terrain.Width <= 0 || terrain.Height <= 0 || string.IsNullOrWhiteSpace(terrain.WalkableRle))
            return null;

        var expectedLen = checked(terrain.Width * terrain.Height);
        var walkable = TerrainRle.Decode(terrain.WalkableRle, expectedLen);
        return new Poe2Live.TerrainData(walkable, terrain.Width, terrain.Height);
    }

    private static List<Poe2Live.EntityDot> ConvertEntities(IReadOnlyList<RecordedEntityState> recorded)
    {
        var list = new List<Poe2Live.EntityDot>(recorded.Count);
        for (int i = 0; i < recorded.Count; i++)
        {
            var e = recorded[i];
            var category = Enum.TryParse<Poe2Live.EntityCategory>(e.Category, ignoreCase: true, out var parsedCat)
                ? parsedCat
                : Poe2Live.EntityCategory.Other;
            var rarity = Enum.TryParse<Poe2Live.Rarity>(e.Rarity, ignoreCase: true, out var parsedRarity)
                ? parsedRarity
                : Poe2Live.Rarity.NonMonster;
            var action = ConvertAction(e.Action);
            var league = (e.Metadata ?? "").Contains("Ritual", StringComparison.OrdinalIgnoreCase)
                ? Poe2Live.LeagueMechanic.Ritual
                : Poe2Live.LeagueMechanic.None;

            list.Add(new Poe2Live.EntityDot(
                Id: e.Id,
                Address: (nint)e.Id,
                Grid: new Vector2(e.X, e.Y),
                World: default,
                Category: category,
                Metadata: e.Metadata ?? "",
                HpCur: e.HpCur,
                HpMax: e.HpMax,
                Poi: false,
                Reaction: (byte)(e.IsFriendly ? 1 : 0),
                Rarity: rarity,
                Opened: e.Opened,
                IsBoss: e.IsBoss,
                IsTargetable: e.IsTargetable,
                IsLocked: false,
                IsLarge: e.IsBoss,
                Scale: e.Scale > 0f ? e.Scale : 1f,
                BaseSpeed: -1,
                League: league,
                IconComplete: e.IconComplete,
                HasQuestMarker: false,
                Rotation: e.Rotation,
                Action: action,
                ModelHeightWorld: 0f,
                HasTargetableComponent: e.HasTargetableComponent));
        }
        return list;
    }

    private static Poe2Live.EntityActionState? ConvertAction(RecordedEntityAction? action)
    {
        if (action is null)
            return null;

        var phase = Enum.TryParse<Poe2Live.ActorActionPhase>(action.Phase, ignoreCase: true, out var parsedPhase)
            ? parsedPhase
            : Poe2Live.ActorActionPhase.Idle;
        Vector2? dest = action.DestX.HasValue && action.DestY.HasValue
            ? new Vector2(action.DestX.Value, action.DestY.Value)
            : null;

        return new Poe2Live.EntityActionState(
            SkillName: action.SkillName ?? "",
            SkillId: action.SkillId,
            Phase: phase,
            ElapsedMs: action.ElapsedMs,
            StartupMs: action.StartupMs,
            ActiveMs: action.ActiveMs,
            RecoveryMs: action.RecoveryMs,
            DestinationGrid: dest,
            ShapeHint: action.ShapeHint ?? "",
            Range: action.Range,
            WidthOrRadius: action.WidthOrRadius,
            HalfAngleDeg: action.HalfAngleDeg);
    }

    private static bool IsInvalidDecorClick(AgentIntent intent, IReadOnlyList<RecordedEntityState> entities)
    {
        if (intent.Kind is not (AgentIntentKind.InteractEntity or AgentIntentKind.TalkNpc) || intent.TargetEntityId == 0)
            return false;

        for (int i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Id != intent.TargetEntityId)
                continue;
            if (!e.IsTargetable || !e.HasTargetableComponent || e.IconComplete || e.Opened)
                return true;
            var meta = e.Metadata ?? "";
            for (int m = 0; m < InvalidDecorMarkers.Length; m++)
            {
                if (meta.Contains(InvalidDecorMarkers[m], StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        return false;
    }
}
