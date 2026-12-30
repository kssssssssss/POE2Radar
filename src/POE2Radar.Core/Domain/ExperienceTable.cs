namespace POE2Radar.Core.Domain;

public readonly record struct LevelExperienceProgress(
    int Level,
    long CurrentXp,
    long LevelStartXp,
    long NextLevelXp,
    long XpIntoLevel,
    long XpRequiredForLevel,
    long XpToNextLevel,
    double ProgressPct);

/// <summary>
/// Official Path of Exile 2 cumulative experience thresholds for character levels 1..100.
/// </summary>
public static class ExperienceTable
{
    public const int MinLevel = 1;
    public const int MaxLevel = 100;

    private static readonly long[] CumulativeXpByLevel =
    [
        0L,
        0L,          // 1
        525L,        // 2
        1760L,       // 3
        3781L,       // 4
        7184L,       // 5
        12186L,      // 6
        19324L,      // 7
        29377L,      // 8
        43181L,      // 9
        61693L,      // 10
        85990L,      // 11
        117506L,     // 12
        157384L,     // 13
        207736L,     // 14
        269997L,     // 15
        346462L,     // 16
        439268L,     // 17
        551295L,     // 18
        685171L,     // 19
        843709L,     // 20
        1030734L,    // 21
        1249629L,    // 22
        1504995L,    // 23
        1800847L,    // 24
        2142652L,    // 25
        2535122L,    // 26
        2984677L,    // 27
        3496798L,    // 28
        4080655L,    // 29
        4742836L,    // 30
        5490247L,    // 31
        6334393L,    // 32
        7283446L,    // 33
        8348398L,    // 34
        9541110L,    // 35
        10874351L,   // 36
        12361842L,   // 37
        14018289L,   // 38
        15859432L,   // 39
        17905634L,   // 40
        20171471L,   // 41
        22679999L,   // 42
        25456123L,   // 43
        28517857L,   // 44
        31897771L,   // 45
        35621447L,   // 46
        39721017L,   // 47
        44225461L,   // 48
        49176560L,   // 49
        54607467L,   // 50
        60565335L,   // 51
        67094245L,   // 52
        74247659L,   // 53
        82075627L,   // 54
        90631041L,   // 55
        99984974L,   // 56
        110197515L,  // 57
        121340161L,  // 58
        133497202L,  // 59
        146749362L,  // 60
        161191120L,  // 61
        176922628L,  // 62
        194049893L,  // 63
        212684946L,  // 64
        232956711L,  // 65
        255001620L,  // 66
        278952403L,  // 67
        304972236L,  // 68
        333233648L,  // 69
        363906163L,  // 70
        397194041L,  // 71
        433312945L,  // 72
        472476370L,  // 73
        514937180L,  // 74
        560961898L,  // 75
        610815862L,  // 76
        664824416L,  // 77
        723298169L,  // 78
        786612664L,  // 79
        855129128L,  // 80
        929261318L,  // 81
        1009443795L, // 82
        1096169525L, // 83
        1189918242L, // 84
        1291270350L, // 85
        1400795257L, // 86
        1519130326L, // 87
        1646943474L, // 88
        1784977296L, // 89
        1934009687L, // 90
        2094900291L, // 91
        2268549086L, // 92
        2455921256L, // 93
        2658074992L, // 94
        2876116901L, // 95
        3111280300L, // 96
        3364828162L, // 97
        3638186694L, // 98
        3932818530L, // 99
        4250334444L, // 100
    ];

    public static long GetLevelStartXp(int level)
    {
        if (level <= MinLevel) return CumulativeXpByLevel[MinLevel];
        if (level >= MaxLevel) return CumulativeXpByLevel[MaxLevel];
        return CumulativeXpByLevel[level];
    }

    public static long GetNextLevelXp(int level)
    {
        if (level < MinLevel) return CumulativeXpByLevel[MinLevel + 1];
        if (level >= MaxLevel) return CumulativeXpByLevel[MaxLevel];
        return CumulativeXpByLevel[level + 1];
    }

    public static LevelExperienceProgress ComputeProgress(int level, long currentXp)
    {
        long xp = Math.Max(0L, currentXp);
        if (level <= 0)
            return new LevelExperienceProgress(0, xp, 0L, 0L, 0L, 0L, 0L, 0.0);

        int clampedLevel = Math.Clamp(level, MinLevel, MaxLevel);
        long startXp = CumulativeXpByLevel[clampedLevel];
        if (clampedLevel >= MaxLevel)
        {
            return new LevelExperienceProgress(
                Level: MaxLevel,
                CurrentXp: xp,
                LevelStartXp: startXp,
                NextLevelXp: startXp,
                XpIntoLevel: 0L,
                XpRequiredForLevel: 0L,
                XpToNextLevel: 0L,
                ProgressPct: 100.0);
        }

        long nextXp = CumulativeXpByLevel[clampedLevel + 1];
        long required = Math.Max(1L, nextXp - startXp);
        long into = Math.Clamp(xp - startXp, 0L, required);
        long toNext = Math.Max(0L, nextXp - Math.Max(xp, startXp));
        double pct = Math.Clamp(100.0 * into / required, 0.0, 100.0);

        return new LevelExperienceProgress(
            Level: clampedLevel,
            CurrentXp: xp,
            LevelStartXp: startXp,
            NextLevelXp: nextXp,
            XpIntoLevel: into,
            XpRequiredForLevel: required,
            XpToNextLevel: toNext,
            ProgressPct: pct);
    }
}
