namespace POE2Radar.Core.BuildEngine;

public static class StageResolver
{
    public static (BuildStage Active, BuildStage? Next) Resolve(BuildProfile profile, CharacterState character)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(character);

        if (profile.Stages.Count == 0)
            throw new InvalidOperationException($"Build profile '{profile.Id}' does not define any stages.");

        int bestExactIndex = -1;
        int bestExactScore = int.MinValue;
        int bestExactSpan = int.MaxValue;

        for (int i = 0; i < profile.Stages.Count; i++)
        {
            var stage = profile.Stages[i];
            if (character.Level < stage.MinLevel || character.Level > stage.MaxLevel)
                continue;

            int score = ScoreActAndArea(stage, character);
            int span = Math.Max(0, stage.MaxLevel - stage.MinLevel);

            if (bestExactIndex < 0
                || score > bestExactScore
                || (score == bestExactScore && span < bestExactSpan))
            {
                bestExactIndex = i;
                bestExactScore = score;
                bestExactSpan = span;
            }
        }

        if (bestExactIndex >= 0)
            return BuildResult(profile.Stages, bestExactIndex);

        int bestFallbackIndex = -1;
        int bestDistance = int.MaxValue;
        int bestFallbackScore = int.MinValue;
        int bestMinLevel = int.MinValue;

        for (int i = 0; i < profile.Stages.Count; i++)
        {
            var stage = profile.Stages[i];
            if (stage.MinLevel > character.Level)
                continue;

            int distance = Math.Max(0, character.Level - stage.MaxLevel);
            int score = ScoreActAndArea(stage, character);

            if (bestFallbackIndex < 0
                || distance < bestDistance
                || (distance == bestDistance && score > bestFallbackScore)
                || (distance == bestDistance && score == bestFallbackScore && stage.MinLevel > bestMinLevel))
            {
                bestFallbackIndex = i;
                bestDistance = distance;
                bestFallbackScore = score;
                bestMinLevel = stage.MinLevel;
            }
        }

        int resolvedIndex = bestFallbackIndex >= 0 ? bestFallbackIndex : 0;
        return BuildResult(profile.Stages, resolvedIndex);
    }

    private static (BuildStage Active, BuildStage? Next) BuildResult(List<BuildStage> stages, int activeIndex)
    {
        var active = stages[activeIndex];
        var next = activeIndex + 1 < stages.Count ? stages[activeIndex + 1] : null;
        return (active, next);
    }

    private static int ScoreActAndArea(BuildStage stage, CharacterState character)
    {
        int score = 0;

        if (stage.Acts.Count > 0 && stage.Acts.Contains(character.Act))
            score += 40;

        if (!string.IsNullOrWhiteSpace(character.AreaCode) && stage.AreaPrefixes.Count > 0)
        {
            int longestPrefix = 0;
            foreach (var prefix in stage.AreaPrefixes)
            {
                if (string.IsNullOrWhiteSpace(prefix))
                    continue;

                if (character.AreaCode.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && prefix.Length > longestPrefix)
                {
                    longestPrefix = prefix.Length;
                }
            }

            if (longestPrefix > 0)
                score += 25 + Math.Min(longestPrefix, 15);
        }

        return score;
    }
}
