using System.Numerics;
using Vector2 = System.Numerics.Vector2;

namespace POE2Radar.Core.Agent;

public enum ResponseCurveKind
{
    Linear,
    Quadratic,
    InverseQuadratic,
    Logistic,
    Step,
}

public readonly record struct ResponseCurve(
    ResponseCurveKind Kind,
    float Slope = 1f,
    float Offset = 0f,
    float Threshold = 0.5f,
    bool Invert = false)
{
    public float Evaluate(float normalizedInput)
    {
        var x = Math.Clamp(normalizedInput, 0f, 1f);
        var raw = Kind switch
        {
            ResponseCurveKind.Linear => Slope * x + Offset,
            ResponseCurveKind.Quadratic => MathF.Pow(x, MathF.Max(0.2f, Slope)) + Offset,
            ResponseCurveKind.InverseQuadratic => 1f - MathF.Pow(1f - x, MathF.Max(0.2f, Slope)) + Offset,
            ResponseCurveKind.Logistic => 1f / (1f + MathF.Exp(-MathF.Max(0.5f, Slope) * (x - Threshold))),
            ResponseCurveKind.Step => x >= Threshold ? 1f : 0f,
            _ => x,
        };
        var clamped = Math.Clamp(raw, 0f, 1f);
        return Invert ? 1f - clamped : clamped;
    }

    public static float Normalize(float value, float min, float max)
    {
        if (max <= min) return value >= max ? 1f : 0f;
        return Math.Clamp((value - min) / (max - min), 0f, 1f);
    }
}

public sealed record Consideration<TContext>(
    string Name,
    Func<TContext, float> InputSelector,
    ResponseCurve Curve);

public sealed record DecisionEvaluator<TContext>(
    string ActionId,
    float BaseWeight,
    IReadOnlyList<Consideration<TContext>> Considerations,
    int CooldownMs = 0,
    int MaxRuntimeMs = 0,
    float InertiaBonus = 0.08f,
    bool OneShot = false);

public sealed record FactorScore(string Name, float RawInput, float CurvedScore);

public sealed record ActionScoreBreakdown(
    string ActionId,
    float FinalScore,
    bool Vetoed,
    string VetoReason,
    IReadOnlyList<FactorScore> Factors);

public sealed record UtilityDecisionResult(
    string? ChosenActionId,
    float ChosenScore,
    IReadOnlyList<ActionScoreBreakdown> Breakdown)
{
    public string FormatCompactSummary(int topN = 3)
    {
        if (Breakdown.Count == 0) return "none";
        var ordered = Breakdown.OrderByDescending(b => b.FinalScore).Take(topN);
        return string.Join(" | ", ordered.Select(b =>
            b.Vetoed ? $"{b.ActionId}:0({b.VetoReason})" : $"{b.ActionId}:{b.FinalScore:F2}"));
    }
}

public sealed class UtilityMemory
{
    public string? CurrentActionId { get; private set; }
    public long CurrentActionStartedMs { get; private set; }
    private readonly Dictionary<string, long> _lastEndedMs = new(StringComparer.Ordinal);

    public long GetActiveRuntimeMs(string actionId, long nowMs)
        => string.Equals(CurrentActionId, actionId, StringComparison.Ordinal)
            ? Math.Max(0L, nowMs - CurrentActionStartedMs)
            : 0L;

    public long GetCooldownRemainingMs(string actionId, int cooldownMs, long nowMs)
    {
        if (cooldownMs <= 0) return 0L;
        if (string.Equals(CurrentActionId, actionId, StringComparison.Ordinal)) return 0L;
        if (!_lastEndedMs.TryGetValue(actionId, out var endedMs)) return 0L;
        var elapsed = nowMs - endedMs;
        return elapsed >= cooldownMs ? 0L : cooldownMs - elapsed;
    }

    public void CommitChoice(string? chosenActionId, long nowMs, bool isOneShot = false)
    {
        if (isOneShot && !string.IsNullOrEmpty(chosenActionId))
        {
            if (!string.IsNullOrEmpty(CurrentActionId) && !string.Equals(CurrentActionId, chosenActionId, StringComparison.Ordinal))
                _lastEndedMs[CurrentActionId] = nowMs;
            _lastEndedMs[chosenActionId] = nowMs;
            CurrentActionId = null;
            CurrentActionStartedMs = nowMs;
            return;
        }
        if (string.Equals(CurrentActionId, chosenActionId, StringComparison.Ordinal))
            return;
        if (!string.IsNullOrEmpty(CurrentActionId))
            _lastEndedMs[CurrentActionId] = nowMs;
        CurrentActionId = chosenActionId;
        CurrentActionStartedMs = nowMs;
    }

    public void ClearActiveAction()
    {
        CurrentActionId = null;
        CurrentActionStartedMs = 0L;
    }

    public void Reset()
    {
        CurrentActionId = null;
        CurrentActionStartedMs = 0L;
        _lastEndedMs.Clear();
    }
}

public sealed class UtilityDecisionEngine<TContext>
{
    private readonly IReadOnlyList<DecisionEvaluator<TContext>> _evaluators;

    public UtilityDecisionEngine(IReadOnlyList<DecisionEvaluator<TContext>> evaluators)
    {
        _evaluators = evaluators;
    }

    public UtilityDecisionResult Evaluate(TContext context, UtilityMemory memory, long nowMs, bool commitChoice = true)
    {
        var breakdown = new List<ActionScoreBreakdown>(_evaluators.Count);
        string? bestId = null;
        var bestScore = 0f;
        var bestOneShot = false;

        for (int i = 0; i < _evaluators.Count; i++)
        {
            var eval = _evaluators[i];
            var factors = new List<FactorScore>(eval.Considerations.Count);

            var cdRemain = memory.GetCooldownRemainingMs(eval.ActionId, eval.CooldownMs, nowMs);
            if (cdRemain > 0)
            {
                breakdown.Add(new ActionScoreBreakdown(eval.ActionId, 0f, true, $"cooldown:{cdRemain}ms", factors));
                continue;
            }

            if (eval.MaxRuntimeMs > 0)
            {
                var runtime = memory.GetActiveRuntimeMs(eval.ActionId, nowMs);
                if (runtime >= eval.MaxRuntimeMs)
                {
                    breakdown.Add(new ActionScoreBreakdown(eval.ActionId, 0f, true, $"runtime_cap:{runtime}ms", factors));
                    continue;
                }
            }

            var product = 1f;
            var vetoed = false;
            var vetoReason = "";

            for (int c = 0; c < eval.Considerations.Count; c++)
            {
                var cons = eval.Considerations[c];
                var raw = cons.InputSelector(context);
                var curved = cons.Curve.Evaluate(raw);
                factors.Add(new FactorScore(cons.Name, raw, curved));
                if (curved <= 0.0001f)
                {
                    product = 0f;
                    vetoed = true;
                    vetoReason = cons.Name;
                    break;
                }
                product *= curved;
            }

            if (vetoed)
            {
                breakdown.Add(new ActionScoreBreakdown(eval.ActionId, 0f, true, vetoReason, factors));
                continue;
            }

            var count = Math.Max(1, eval.Considerations.Count);
            var modFactor = 1f - (1f / count);
            var makeup = (1f - product) * modFactor;
            var compensated = product + makeup * product;
            var finalScore = compensated * eval.BaseWeight;

            if (string.Equals(memory.CurrentActionId, eval.ActionId, StringComparison.Ordinal) && eval.InertiaBonus > 0f)
                finalScore += eval.InertiaBonus;

            breakdown.Add(new ActionScoreBreakdown(eval.ActionId, finalScore, false, "", factors));
            if (finalScore > bestScore)
            {
                bestScore = finalScore;
                bestId = eval.ActionId;
                bestOneShot = eval.OneShot;
            }
        }

        if (commitChoice)
            memory.CommitChoice(bestId, nowMs, bestOneShot);

        return new UtilityDecisionResult(bestId, bestScore, breakdown);
    }
}

public sealed record CombatUtilityContext(
    AgentFrame Frame,
    LayeredCostmap Costmap,
    SteeringResult Steering,
    ProjectedActor? PrimaryTarget,
    float PreferredMinRange,
    float PreferredMaxRange);

public static class CombatUtilityPolicies
{
    public const string ActionUseLifeFlask = "use_life_flask";
    public const string ActionEvadeHazard = "evade_hazard";
    public const string ActionKiteReposition = "kite_reposition";
    public const string ActionAttackTarget = "attack_target";

    public static UtilityDecisionEngine<CombatUtilityContext> CreateDefault()
    {
        var flask = new DecisionEvaluator<CombatUtilityContext>(
            ActionUseLifeFlask,
            BaseWeight: 1.25f,
            Considerations:
            [
                new("hp_below_threshold", ctx => ctx.Frame.HpPct <= 65f ? 1f : 0f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
                new("hp_deficit", ctx => 1f - ResponseCurve.Normalize(ctx.Frame.HpPct, 0f, 100f),
                    new ResponseCurve(ResponseCurveKind.Logistic, Slope: 14f, Threshold: 0.42f)),
                new("not_dead", ctx => ctx.Frame.IsDead ? 0f : 1f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
                new("not_in_town", ctx => ctx.Frame.Ui.IsTownArea ? 0f : 1f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
            ],
            CooldownMs: 1200,
            InertiaBonus: 0f,
            OneShot: true);

        var evade = new DecisionEvaluator<CombatUtilityContext>(
            ActionEvadeHazard,
            BaseWeight: 1.35f,
            Considerations:
            [
                new("standing_danger", ctx => ResponseCurve.Normalize(ctx.Costmap.Sample(ctx.Frame.PlayerGrid).TotalDangerCost, 0.25f, 1.35f),
                    new ResponseCurve(ResponseCurveKind.InverseQuadratic, Slope: 2.2f)),
                new("has_escape", ctx => ctx.Steering.HasMove ? 1f : 0f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
            ],
            CooldownMs: 0,
            MaxRuntimeMs: 0,
            InertiaBonus: 0.08f);

        var kite = new DecisionEvaluator<CombatUtilityContext>(
            ActionKiteReposition,
            BaseWeight: 0.85f,
            Considerations:
            [
                new("has_target", ctx => ctx.PrimaryTarget.HasValue ? 1f : 0f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
                new("range_error", ctx =>
                {
                    if (!ctx.PrimaryTarget.HasValue) return 0f;
                    var d = ctx.PrimaryTarget.Value.Distance;
                    if (d < ctx.PreferredMinRange)
                        return ResponseCurve.Normalize(ctx.PreferredMinRange - d, 0f, ctx.PreferredMinRange);
                    if (d > ctx.PreferredMaxRange)
                        return ResponseCurve.Normalize(d - ctx.PreferredMaxRange, 0f, 30f);
                    return 0.15f;
                }, new ResponseCurve(ResponseCurveKind.Linear, Slope: 1f)),
                new("has_move", ctx => ctx.Steering.HasMove ? 1f : 0f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
            ],
            CooldownMs: 0,
            MaxRuntimeMs: 2400,
            InertiaBonus: 0.10f);

        var attack = new DecisionEvaluator<CombatUtilityContext>(
            ActionAttackTarget,
            BaseWeight: 0.82f,
            Considerations:
            [
                new("has_target", ctx => ctx.PrimaryTarget.HasValue ? 1f : 0f,
                    new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
                new("in_attack_range", ctx =>
                {
                    if (!ctx.PrimaryTarget.HasValue) return 0f;
                    var d = ctx.PrimaryTarget.Value.Distance;
                    return d <= ctx.PreferredMaxRange + 6f ? 1f : 0f;
                }, new ResponseCurve(ResponseCurveKind.Step, Threshold: 0.5f)),
                new("safe_enough_to_cast", ctx => 1f - ResponseCurve.Normalize(ctx.Costmap.Sample(ctx.Frame.PlayerGrid).BurstCost, 0f, 1.0f),
                    new ResponseCurve(ResponseCurveKind.Quadratic, Slope: 1.5f)),
            ],
            CooldownMs: 0,
            MaxRuntimeMs: 0,
            InertiaBonus: 0.08f);

        return new UtilityDecisionEngine<CombatUtilityContext>([flask, evade, kite, attack]);
    }
}
