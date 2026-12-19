using POE2Radar.Core.Game;

namespace POE2Radar.Overlay.Simulation;

public sealed record SimQuestSpec(
    string Id,
    string Title,
    string Detail,
    int State = 0,
    bool Completed = false);

public sealed record SimLandmarkSpec(
    string Name,
    string Path,
    float X,
    float Y,
    int TileCount = 1);

public sealed record SimDialogOptionSpec(
    string Text,
    float X,
    float Y,
    float Width,
    float Height,
    bool ClosesDialog = false,
    string? AdvancesQuestId = null,
    bool MarksQuestComplete = false);

public sealed record SimDialogSpec(
    string Title,
    IReadOnlyList<SimDialogOptionSpec> Options);

public sealed record SimEntitySpec(
    uint Id,
    Poe2Live.EntityCategory Category,
    string Metadata,
    float X,
    float Y,
    int HpMax = 0,
    Poe2Live.Rarity Rarity = Poe2Live.Rarity.NonMonster,
    bool IsBoss = false,
    bool IsFriendly = false,
    bool IsTargetable = true,
    bool Poi = false,
    bool IconComplete = false,
    bool HasQuestMarker = false,
    bool Opened = false,
    bool Locked = false,
    string? TargetZoneCode = null,
    float WakeupDistance = 0f,
    int WakeupDelayMs = 0,
    SimDialogSpec? Dialog = null,
    string? CompletesQuestId = null);

public sealed record SimZoneSpec(
    string AreaCode,
    int AreaLevel,
    uint AreaHash,
    int Width,
    int Height,
    byte[] Walkable,
    float SpawnX,
    float SpawnY,
    IReadOnlyList<SimEntitySpec> Entities,
    IReadOnlyList<SimLandmarkSpec> Landmarks);

public sealed record SimScenario(
    string Name,
    int Seed,
    string StartZoneCode,
    int WindowX,
    int WindowY,
    int WindowWidth,
    int WindowHeight,
    float UiCanvasWidth,
    float UiCanvasHeight,
    IReadOnlyList<SimZoneSpec> Zones,
    IReadOnlyList<SimQuestSpec> InitialQuests,
    string PlayerName = "SimExile",
    int PlayerLevel = 12,
    int PlayerHpMax = 400,
    int PlayerManaMax = 200);

public static class SimScenarios
{
    public static SimScenario ClearfellCampaign()
    {
        var townGrid = CreateOpenRoom(120, 120, border: 2);
        var clearfellGrid = CreateOpenRoom(160, 160, border: 2);

        var unaDialog = new SimDialogSpec(
            Title: "Una",
            Options:
            [
                new SimDialogOptionSpec(
                    Text: "Secrets in the Dark",
                    X: 1020f, Y: 620f, Width: 520f, Height: 56f,
                    ClosesDialog: true,
                    AdvancesQuestId: "a1q1_clearfell",
                    MarksQuestComplete: false),
                new SimDialogOptionSpec(
                    Text: "Buy or Sell items",
                    X: 1020f, Y: 690f, Width: 520f, Height: 56f,
                    ClosesDialog: false),
                new SimDialogOptionSpec(
                    Text: "Goodbye",
                    X: 1020f, Y: 760f, Width: 520f, Height: 56f,
                    ClosesDialog: true),
            ]);

        var town = new SimZoneSpec(
            AreaCode: "G1_town",
            AreaLevel: 1,
            AreaHash: 0x1001u,
            Width: 120,
            Height: 120,
            Walkable: townGrid,
            SpawnX: 30f,
            SpawnY: 30f,
            Entities:
            [
                new SimEntitySpec(
                    Id: 101,
                    Category: Poe2Live.EntityCategory.Npc,
                    Metadata: "Metadata/NPC/Act1/Una",
                    X: 46f, Y: 32f,
                    IsFriendly: true,
                    IsTargetable: true,
                    Poi: true,
                    HasQuestMarker: true,
                    Dialog: unaDialog),
                new SimEntitySpec(
                    Id: 102,
                    Category: Poe2Live.EntityCategory.Transition,
                    Metadata: "Metadata/MiscellaneousObjects/AreaTransition/Clearfell",
                    X: 76f, Y: 36f,
                    IsTargetable: true,
                    Poi: true,
                    TargetZoneCode: "G1_2"),
            ],
            Landmarks:
            [
                new SimLandmarkSpec(
                    Name: "Clearfell Exit",
                    Path: "Art/Models/Terrain/Act1/Town/AreaTransition_Clearfell.tdt",
                    X: 76f, Y: 36f, TileCount: 4),
            ]);

        var clearfell = new SimZoneSpec(
            AreaCode: "G1_2",
            AreaLevel: 2,
            AreaHash: 0x1002u,
            Width: 160,
            Height: 160,
            Walkable: clearfellGrid,
            SpawnX: 20f,
            SpawnY: 80f,
            Entities:
            [
                new SimEntitySpec(
                    Id: 201,
                    Category: Poe2Live.EntityCategory.Monster,
                    Metadata: "Metadata/Monsters/Undead/RottingZombie",
                    X: 45f, Y: 78f,
                    HpMax: 120,
                    Rarity: Poe2Live.Rarity.Normal),
                new SimEntitySpec(
                    Id: 202,
                    Category: Poe2Live.EntityCategory.Monster,
                    Metadata: "Metadata/Monsters/Undead/RottingZombie",
                    X: 55f, Y: 84f,
                    HpMax: 120,
                    Rarity: Poe2Live.Rarity.Normal),
                new SimEntitySpec(
                    Id: 203,
                    Category: Poe2Live.EntityCategory.Monster,
                    Metadata: "Metadata/Monsters/Beasts/FungalWolf",
                    X: 72f, Y: 76f,
                    HpMax: 240,
                    Rarity: Poe2Live.Rarity.Magic),
                new SimEntitySpec(
                    Id: 210,
                    Category: Poe2Live.EntityCategory.Monster,
                    Metadata: "Metadata/Monsters/Bosses/BeiraOfTheRottenPack",
                    X: 105f, Y: 80f,
                    HpMax: 360,
                    Rarity: Poe2Live.Rarity.Unique,
                    IsBoss: true,
                    IsTargetable: false,
                    Poi: true,
                    WakeupDistance: 35f,
                    WakeupDelayMs: 400,
                    CompletesQuestId: "a1q1_clearfell"),
                new SimEntitySpec(
                    Id: 220,
                    Category: Poe2Live.EntityCategory.Transition,
                    Metadata: "Metadata/MiscellaneousObjects/AreaTransition/MudBurrowExit",
                    X: 138f, Y: 80f,
                    IsTargetable: true,
                    Poi: true,
                    TargetZoneCode: "G1_town"),
            ],
            Landmarks:
            [
                new SimLandmarkSpec(
                    Name: "Mud Burrow",
                    Path: "Art/Models/Terrain/Act1/Clearfell/MudBurrow_BossRoom.tdt",
                    X: 105f, Y: 80f, TileCount: 12),
            ]);

        return new SimScenario(
            Name: "ClearfellCampaign",
            Seed: 1001,
            StartZoneCode: "G1_town",
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            UiCanvasWidth: 2560f,
            UiCanvasHeight: 1600f,
            Zones: [town, clearfell],
            InitialQuests:
            [
                new SimQuestSpec(
                    Id: "a1q1_clearfell",
                    Title: "Secrets in the Dark",
                    Detail: "Speak with Una and defeat Beira in Clearfell",
                    State: 1,
                    Completed: false),
            ]);
    }

    public static SimScenario MultiPhaseBoss()
    {
        var arenaGrid = CreateOpenRoom(120, 120, border: 2);

        var arena = new SimZoneSpec(
            AreaCode: "G1_boss_arena",
            AreaLevel: 5,
            AreaHash: 0x2001u,
            Width: 120,
            Height: 120,
            Walkable: arenaGrid,
            SpawnX: 30f,
            SpawnY: 60f,
            Entities:
            [
                new SimEntitySpec(
                    Id: 301,
                    Category: Poe2Live.EntityCategory.Monster,
                    Metadata: "Metadata/Monsters/Bosses/TheDevourer",
                    X: 80f, Y: 60f,
                    HpMax: 360,
                    Rarity: Poe2Live.Rarity.Unique,
                    IsBoss: true,
                    IsTargetable: false,
                    Poi: true,
                    WakeupDistance: 35f,
                    WakeupDelayMs: 400,
                    CompletesQuestId: "boss_hunt"),
            ],
            Landmarks:
            [
                new SimLandmarkSpec(
                    Name: "Boss Arena",
                    Path: "Art/Models/Terrain/Act1/BossArena/Devourer_Arena.tdt",
                    X: 80f, Y: 60f, TileCount: 16),
            ]);

        return new SimScenario(
            Name: "MultiPhaseBoss",
            Seed: 2002,
            StartZoneCode: "G1_boss_arena",
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            UiCanvasWidth: 2560f,
            UiCanvasHeight: 1600f,
            Zones: [arena],
            InitialQuests:
            [
                new SimQuestSpec(
                    Id: "boss_hunt",
                    Title: "Slay the Devourer",
                    Detail: "Approach the dormant boss, survive its awakening, and kill it",
                    State: 1,
                    Completed: false),
            ]);
    }

    public static SimScenario NarrowCorridorMaze()
    {
        const int width = 120;
        const int height = 100;
        var grid = new byte[width * height];

        // U-shaped corridor:
        // Left arm:   x in [4..39],  y in [4..95]
        // Top bridge: x in [4..115], y in [4..29]
        // Right arm:  x in [80..115], y in [4..95]
        // Solid wall barrier in the center: x in [40..79], y in [30..99]
        for (int y = 4; y < height - 4; y++)
        {
            for (int x = 4; x < width - 4; x++)
            {
                bool inCenterWall = x >= 40 && x <= 79 && y >= 30;
                if (!inCenterWall)
                    grid[y * width + x] = 1;
            }
        }

        var maze = new SimZoneSpec(
            AreaCode: "G1_maze",
            AreaLevel: 4,
            AreaHash: 0x3001u,
            Width: width,
            Height: height,
            Walkable: grid,
            SpawnX: 20f,
            SpawnY: 75f,
            Entities:
            [
                new SimEntitySpec(
                    Id: 401,
                    Category: Poe2Live.EntityCategory.Chest,
                    Metadata: "Metadata/Chests/MazeRewardChest",
                    X: 100f, Y: 75f,
                    IsTargetable: true,
                    Poi: true,
                    CompletesQuestId: "maze_nav"),
            ],
            Landmarks:
            [
                new SimLandmarkSpec(
                    Name: "Maze Goal",
                    Path: "Art/Models/Terrain/Act1/Maze/Vault_Reward.tdt",
                    X: 100f, Y: 75f, TileCount: 6),
            ]);

        return new SimScenario(
            Name: "NarrowCorridorMaze",
            Seed: 3003,
            StartZoneCode: "G1_maze",
            WindowX: 0,
            WindowY: 0,
            WindowWidth: 1920,
            WindowHeight: 1080,
            UiCanvasWidth: 2560f,
            UiCanvasHeight: 1600f,
            Zones: [maze],
            InitialQuests:
            [
                new SimQuestSpec(
                    Id: "maze_nav",
                    Title: "Navigate the Maze",
                    Detail: "Path around the central barrier to reach the Maze Goal",
                    State: 1,
                    Completed: false),
            ]);
    }

    public static SimScenario HighDpiTownDialog()
    {
        var townGrid = CreateOpenRoom(100, 100, border: 2);

        var unaDialog = new SimDialogSpec(
            Title: "Una",
            Options:
            [
                new SimDialogOptionSpec(
                    Text: "Buy or Sell items",
                    X: 1020f, Y: 620f, Width: 520f, Height: 56f,
                    ClosesDialog: false),
                new SimDialogOptionSpec(
                    Text: "Secrets in the Dark",
                    X: 1020f, Y: 690f, Width: 520f, Height: 56f,
                    ClosesDialog: true,
                    AdvancesQuestId: "secrets_in_the_dark",
                    MarksQuestComplete: true),
                new SimDialogOptionSpec(
                    Text: "Goodbye",
                    X: 1020f, Y: 760f, Width: 520f, Height: 56f,
                    ClosesDialog: true),
            ]);

        var town = new SimZoneSpec(
            AreaCode: "G1_town",
            AreaLevel: 1,
            AreaHash: 0x4001u,
            Width: 100,
            Height: 100,
            Walkable: townGrid,
            SpawnX: 40f,
            SpawnY: 40f,
            Entities:
            [
                // Hidden phasing copy closer to player: scripts must ignore IsTargetable=false
                new SimEntitySpec(
                    Id: 501,
                    Category: Poe2Live.EntityCategory.Npc,
                    Metadata: "Metadata/NPC/Act1/UnaVisitedAct2",
                    X: 44f, Y: 40f,
                    IsFriendly: true,
                    IsTargetable: false,
                    Poi: false,
                    HasQuestMarker: false),
                new SimEntitySpec(
                    Id: 502,
                    Category: Poe2Live.EntityCategory.Npc,
                    Metadata: "Metadata/NPC/Act1/Una",
                    X: 48f, Y: 40f,
                    IsFriendly: true,
                    IsTargetable: true,
                    Poi: true,
                    HasQuestMarker: true,
                    Dialog: unaDialog),
            ],
            Landmarks: Array.Empty<SimLandmarkSpec>());

        return new SimScenario(
            Name: "HighDpiTownDialog",
            Seed: 4004,
            StartZoneCode: "G1_town",
            WindowX: 0,
            WindowY: 23,
            WindowWidth: 1706,
            WindowHeight: 897,
            UiCanvasWidth: 2560f,
            UiCanvasHeight: 1600f,
            Zones: [town],
            InitialQuests:
            [
                new SimQuestSpec(
                    Id: "secrets_in_the_dark",
                    Title: "Secrets in the Dark",
                    Detail: "Speak with Una in Clearfell Encampment",
                    State: 1,
                    Completed: false),
            ]);
    }

    public static byte[] CreateOpenRoom(int width, int height, int border = 2)
    {
        var grid = new byte[width * height];
        for (int y = border; y < height - border; y++)
        {
            for (int x = border; x < width - border; x++)
                grid[y * width + x] = 1;
        }
        return grid;
    }
}
