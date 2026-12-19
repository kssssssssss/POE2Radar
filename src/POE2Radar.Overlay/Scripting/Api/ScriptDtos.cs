namespace POE2Radar.Overlay.Scripting;

public sealed record ScriptEntity(
    uint id,
    string address,
    string category,
    string metadata,
    string shortName,
    double x,
    double y,
    double worldX,
    double worldY,
    double worldZ,
    double dist,
    int hpCur,
    int hpMax,
    double hpPct,
    bool alive,
    bool friendly,
    string rarity,
    bool isBoss,
    bool opened,
    bool locked,
    bool targetable,
    bool poi,
    bool iconComplete,
    string league,
    bool hasQuestMarker = false);

public sealed record ScriptUiOption(
    int index,
    string text,
    double x,
    double y,
    double width,
    double height,
    int screenX,
    int screenY,
    bool visible);

public sealed record ScriptQuest(
    string id,
    string title,
    string detail,
    int state,
    bool completed);

public sealed record ScriptLandmark(
    string name,
    string path,
    double x,
    double y,
    int tiles,
    double dist);

public sealed record ScriptScreenPoint(
    int x,
    int y,
    int screenX,
    int screenY,
    bool onScreen);

public sealed record ScriptGridPoint(
    int x,
    int y,
    double dist);
