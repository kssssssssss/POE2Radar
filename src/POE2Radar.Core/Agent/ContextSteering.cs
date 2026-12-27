using System.Numerics;
using Vector2 = System.Numerics.Vector2;

namespace POE2Radar.Core.Agent;

public readonly record struct SteeringGoal(
    Vector2? AnchorGrid,
    Vector2? ThreatFocusGrid,
    float PreferredMinRange,
    float PreferredMaxRange,
    float StepDistance,
    Vector2 LastHeading,
    float InertiaBonus = 0.14f,
    int OrbitSign = 1);

public readonly record struct SteeringResult(
    bool HasMove,
    Vector2 Direction,
    Vector2 TargetGrid,
    float BestInterest,
    float BestDanger,
    int ChosenSlot,
    bool NeedsRoll);

public static class ContextSteering
{
    public const int SlotCount = 16;

    private static readonly Vector2[] SlotDirs = BuildSlotDirections();

    private static Vector2[] BuildSlotDirections()
    {
        var dirs = new Vector2[SlotCount];
        for (int i = 0; i < SlotCount; i++)
        {
            var angle = (MathF.PI * 2f * i) / SlotCount;
            dirs[i] = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        }
        return dirs;
    }

    public static SteeringResult Evaluate(AgentFrame frame, LayeredCostmap costmap, in SteeringGoal goal)
    {
        Span<float> interest = stackalloc float[SlotCount];
        Span<float> danger = stackalloc float[SlotCount];
        var stepDist = MathF.Max(4f, goal.StepDistance);

        if (goal.ThreatFocusGrid is { } focus)
        {
            StampRangeOrbitInterest(interest, frame.PlayerGrid, focus, goal.PreferredMinRange, goal.PreferredMaxRange, goal.OrbitSign);
        }

        if (goal.AnchorGrid is { } anchor)
        {
            StampSeekInterest(interest, frame.PlayerGrid, anchor, weight: goal.ThreatFocusGrid.HasValue ? 0.55f : 1.0f);
        }

        if (!goal.ThreatFocusGrid.HasValue && !goal.AnchorGrid.HasValue)
        {
            var safeAnchor = costmap.FindSafestAnchor(frame.PlayerGrid, 8f, 32f, stride: 4);
            if (safeAnchor is { } fallback)
                StampSeekInterest(interest, frame.PlayerGrid, fallback, weight: 0.7f);
        }

        if (goal.LastHeading.LengthSquared() > 0.01f && goal.InertiaBonus > 0f)
        {
            StampDirectionalInertia(interest, Vector2.Normalize(goal.LastHeading), goal.InertiaBonus);
        }

        StampCostmapDanger(danger, costmap, frame.PlayerGrid, stepDist);

        var currentCell = costmap.Sample(frame.PlayerGrid);
        var minDanger = float.PositiveInfinity;
        for (int i = 0; i < SlotCount; i++)
        {
            if (danger[i] < minDanger)
                minDanger = danger[i];
        }

        var dangerCeiling = minDanger >= 1.0f ? minDanger + 0.25f : MathF.Min(0.95f, minDanger + 0.22f);
        var bestSlot = -1;
        var bestScore = float.NegativeInfinity;

        for (int i = 0; i < SlotCount; i++)
        {
            if (danger[i] > dangerCeiling)
                continue;
            var net = interest[i] - danger[i] * 0.75f;
            if (net > bestScore)
            {
                bestScore = net;
                bestSlot = i;
            }
        }

        if (bestSlot < 0)
        {
            bestSlot = 0;
            for (int i = 1; i < SlotCount; i++)
            {
                if (danger[i] < danger[bestSlot])
                    bestSlot = i;
            }
        }

        var smoothedDir = SmoothHeading(bestSlot, interest, danger, dangerCeiling);
        var target = frame.PlayerGrid + smoothedDir * stepDist;
        var needsRoll = currentCell.BurstCost >= 1.0f || (currentCell.TotalDangerCost >= 1.1f && danger[bestSlot] > 0.35f);

        return new SteeringResult(
            HasMove: smoothedDir.LengthSquared() > 0.01f,
            Direction: smoothedDir,
            TargetGrid: target,
            BestInterest: interest[bestSlot],
            BestDanger: danger[bestSlot],
            ChosenSlot: bestSlot,
            NeedsRoll: needsRoll);
    }

    private static void StampRangeOrbitInterest(
        Span<float> interest,
        Vector2 player,
        Vector2 focus,
        float minRange,
        float maxRange,
        int orbitSign)
    {
        var toFocus = focus - player;
        var dist = toFocus.Length();
        if (dist < 0.01f)
            return;

        var toward = toFocus / dist;
        var away = -toward;
        var sign = orbitSign < 0 ? -1f : 1f;
        var tangent = new Vector2(-toward.Y * sign, toward.X * sign);

        Vector2 desired;
        if (dist < minRange)
        {
            var urgency = Math.Clamp((minRange - dist) / MathF.Max(6f, minRange), 0.35f, 1f);
            desired = Vector2.Normalize(away * (0.75f + 0.25f * urgency) + tangent * 0.45f);
        }
        else if (dist > maxRange)
        {
            desired = Vector2.Normalize(toward * 0.85f + tangent * 0.30f);
        }
        else
        {
            desired = tangent;
        }

        for (int i = 0; i < SlotCount; i++)
        {
            var dot = Vector2.Dot(SlotDirs[i], desired);
            if (dot > 0f)
                interest[i] = MathF.Max(interest[i], dot);
        }
    }

    private static void StampSeekInterest(Span<float> interest, Vector2 player, Vector2 anchor, float weight)
    {
        var delta = anchor - player;
        var len = delta.Length();
        if (len < 1f)
            return;
        var dir = delta / len;
        for (int i = 0; i < SlotCount; i++)
        {
            var dot = Vector2.Dot(SlotDirs[i], dir);
            if (dot > 0f)
                interest[i] += dot * weight;
        }
    }

    private static void StampDirectionalInertia(Span<float> interest, Vector2 lastHeading, float bonus)
    {
        for (int i = 0; i < SlotCount; i++)
        {
            var dot = Vector2.Dot(SlotDirs[i], lastHeading);
            if (dot > 0.3f)
                interest[i] += dot * bonus;
        }
    }

    private static void StampCostmapDanger(Span<float> danger, LayeredCostmap costmap, Vector2 player, float stepDist)
    {
        ReadOnlySpan<float> probes = [0.35f, 0.70f, 1.0f];
        for (int i = 0; i < SlotCount; i++)
        {
            var dir = SlotDirs[i];
            var maxRayDanger = 0f;
            for (int p = 0; p < probes.Length; p++)
            {
                var sample = costmap.Sample(player + dir * (stepDist * probes[p]));
                if (sample.WallClearance <= 0f)
                {
                    maxRayDanger = MathF.Max(maxRayDanger, 2.5f);
                    break;
                }
                var cellDanger = sample.BurstCost * 1.4f
                    + sample.GroundDegenCost * 0.85f
                    + sample.WildPackCost * 0.55f
                    + (sample.WallClearance < 4f ? (4f - sample.WallClearance) * 0.25f : 0f);
                if (cellDanger > maxRayDanger)
                    maxRayDanger = cellDanger;
            }
            danger[i] = maxRayDanger;
        }
    }

    private static Vector2 SmoothHeading(int bestSlot, ReadOnlySpan<float> interest, ReadOnlySpan<float> danger, float ceiling)
    {
        var left = (bestSlot + SlotCount - 1) % SlotCount;
        var right = (bestSlot + 1) % SlotCount;
        var acc = SlotDirs[bestSlot] * 1.0f;
        if (danger[left] <= ceiling && interest[left] > 0f)
            acc += SlotDirs[left] * MathF.Min(0.45f, interest[left] * 0.35f);
        if (danger[right] <= ceiling && interest[right] > 0f)
            acc += SlotDirs[right] * MathF.Min(0.45f, interest[right] * 0.35f);
        return acc.LengthSquared() > 1e-4f ? Vector2.Normalize(acc) : SlotDirs[bestSlot];
    }
}
