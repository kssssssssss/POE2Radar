using System.Text;

namespace POE2Radar.Core.Agent;

/// <summary>
/// Trial of the Sekhemas (絲克瑪試煉) room categories live-verified on PoE2 Floor 1 (<c>Sanctum_1_Foyer_1</c>).
/// </summary>
public enum SekhemaTrialRoomKind
{
    Unknown = 0,
    Escape = 1,
    Ritual = 2,
    Hourglass = 3,
    Chalice = 4,
    Gauntlet = 5,
    Boss = 6,
}

/// <summary>
/// Floor 1 Sanctum Map column coordinates calibrated on 1920x1080 client (<c>SanctumMapDevice</c> UI).
/// </summary>
public readonly record struct SekhemaMapColumnSpec(int Column, int ScreenX, int[] CandidateScreenYs);

/// <summary>
/// Single source of truth for Stage 1 Trial of the Sekhemas (絲克瑪試煉) automation:
/// live-verified entities, UI panel indices, room-type classifier, map selection grid,
/// and declarative built-in script renderer (<c>00_sekhema_trial.js</c>).
/// </summary>
public static class SekhemaTrialCatalog
{
    public const string FormalScriptVersion = "1.1.0";

    // Live-verified areas & entities (2026-12-30):
    public const string BalbalaAreaCode = "G2_2";
    public const string TrialLobbyAreaCode = "G2_13";
    public const string Floor1AreaCode = "Sanctum_1_Foyer_1";

    public const string BaryaItemMetadata = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";
    public const string BaryaDisplayNameZhTw = "芭芭拉的巨靈之幣";
    public const string BalbalaRetryOptionZhTw = "再次嘗試試煉";
    public const string BalbalaRetryOptionEn = "Attempt Trials Again";
    public const string SelectOneRewardEn = "Select One Reward";

    public const string BalbalaSealPattern = "BossChainAnchor";
    public const string BalbalaBossMetadata = "Metadata/Monsters/Balbala/Balbala";
    public const string BalbalaFogExcludePattern = "BalbalaFog";

    public const string LobbyBalbalaNpc = "BalbalaReleased";
    public const string LobbyRelicAltar = "SanctumEntranceAltar";
    public const string LobbyRelicDevice = "SanctumRelicDevice";
    public const string LobbyEntranceTransition = "SanctumEntranceTransition";

    public const string EscapeCrystalMetadata = "HourglassLethal";
    public const string RitualCasterMetadata = "PortalRitualCaster";
    public const string HourglassTimerMetadata = "SanctumEncounterTimer";
    public const string GauntletLeverMetadata = "SanctumGenericLever";
    public const string GauntletLogicDoorMetadata = "SanctumLogicDoor";
    public const string GauntletSpikeMetadata = "GroundSpike";
    public const string ExitMapDeviceMetadata = "SanctumMapDevice";
    public const string NextRoomTransitionMetadata = "AreaTransition_Sanctum";
    public const string BossArenaLandmark = "arena_01";
    public const string ExitChamberLandmark = "BuriedCity_TreasureEntrance_01";

    // Live-verified Floor 1 Boss & Ascendancy Treasure Room entities (2026-12-30 Run #6):
    public const string RattlecageBossMetadata = "SaltGolemBoss";
    public const string RattlecageVolcanoMetadata = "RattlecageVolcano";
    public const string AscendancyAltarFloor1Metadata = "SanctumAscendancyDeviceFloor1";
    public const string FloorEndPortalMetadata = "FloorEndPortal";

    // Calibrated 1920x1080 screen slots for UiRoot[54] Sanctum Relic Altar:
    public const int FreshBaryaSlotScreenX = 628;
    public const int FreshBaryaSlotScreenY = 510;
    public const int UnlockedRelicSlotScreenX = 576;
    public const int UnlockedRelicSlotScreenY = 530;
    public const int RelicAltarConfirmScreenX = 625;
    public const int RelicAltarConfirmScreenY = 688;

    /// <summary>
    /// Floor 1 Sanctum Map columns 1..7 (Col 0 is the entry room, Col 7 is Rattlecage Boss).
    /// Candidate Y order prefers central/fountain paths to maintain maximum route connectivity.
    /// </summary>
    public static readonly IReadOnlyList<SekhemaMapColumnSpec> Floor1Columns =
    [
        new(1, 671, [542, 431, 653, 494, 590, 444, 640, 396, 690]),
        new(2, 787, [542, 444, 640, 494, 590, 346, 738, 396, 690]),
        new(3, 902, [542, 494, 590, 444, 640, 396, 690, 346, 738]),
        new(4, 1018, [542, 494, 590, 444, 640, 396, 690, 346, 738]),
        new(5, 1133, [542, 444, 640, 494, 590, 396, 690, 346, 738]),
        new(6, 1249, [542, 431, 653, 494, 590, 444, 640, 396, 690]),
        new(7, 1376, [542, 494, 590]),
    ];

    /// <summary>
    /// Pure room-type classifier from live Sanctum quest tracker text, nearby entity metadata, and boss-room proximity.
    /// </summary>
    public static SekhemaTrialRoomKind ClassifyRoomKind(
        string? questText,
        IEnumerable<string>? reachableEntityMetadata = null,
        bool isBossColumnOrNearArena = false)
    {
        if (isBossColumnOrNearArena)
            return SekhemaTrialRoomKind.Boss;

        var q = questText ?? "";
        var metas = reachableEntityMetadata?.ToList() ?? [];

        if (metas.Any(m => m.Contains(EscapeCrystalMetadata, StringComparison.OrdinalIgnoreCase))
            || q.Contains("關閉水晶", StringComparison.OrdinalIgnoreCase)
            || q.Contains("死亡水晶", StringComparison.OrdinalIgnoreCase)
            || q.Contains("Deactivate all Crystals", StringComparison.OrdinalIgnoreCase))
        {
            return SekhemaTrialRoomKind.Escape;
        }

        if (metas.Any(m => m.Contains(HourglassTimerMetadata, StringComparison.OrdinalIgnoreCase))
            || q.Contains("沙漏", StringComparison.OrdinalIgnoreCase)
            || q.Contains("存活", StringComparison.OrdinalIgnoreCase)
            || q.Contains("Survive", StringComparison.OrdinalIgnoreCase))
        {
            return SekhemaTrialRoomKind.Hourglass;
        }

        if (metas.Any(m => m.Contains(RitualCasterMetadata, StringComparison.OrdinalIgnoreCase))
            || q.Contains("祭祀施法者", StringComparison.OrdinalIgnoreCase)
            || q.Contains("關閉傳送門", StringComparison.OrdinalIgnoreCase)
            || q.Contains("Ritual", StringComparison.OrdinalIgnoreCase))
        {
            return SekhemaTrialRoomKind.Ritual;
        }

        if (q.Contains("稀有怪物", StringComparison.OrdinalIgnoreCase)
            || q.Contains("聖杯", StringComparison.OrdinalIgnoreCase)
            || q.Contains("Rare Monsters", StringComparison.OrdinalIgnoreCase))
        {
            return SekhemaTrialRoomKind.Chalice;
        }

        if (metas.Any(m => m.Contains(GauntletLeverMetadata, StringComparison.OrdinalIgnoreCase)
                        || m.Contains(GauntletLogicDoorMetadata, StringComparison.OrdinalIgnoreCase)
                        || m.Contains(GauntletSpikeMetadata, StringComparison.OrdinalIgnoreCase))
            || q.Contains("拉桿", StringComparison.OrdinalIgnoreCase)
            || q.Contains("Gauntlet", StringComparison.OrdinalIgnoreCase))
        {
            return SekhemaTrialRoomKind.Gauntlet;
        }

        return SekhemaTrialRoomKind.Unknown;
    }

    /// <summary>
    /// Returns true when the given entity metadata is a non-combat Sanctum hazard/prop that must NOT
    /// be targeted as a monster (note: <c>PortalRitualCaster</c> lives under <c>Hazards/</c> yet IS killable!).
    /// </summary>
    public static bool IsNonCombatSanctumHazard(string? metadata)
    {
        if (string.IsNullOrWhiteSpace(metadata))
            return false;
        if (metadata.Contains(RitualCasterMetadata, StringComparison.OrdinalIgnoreCase))
            return false;
        return metadata.Contains(EscapeCrystalMetadata, StringComparison.OrdinalIgnoreCase)
            || metadata.Contains(GauntletSpikeMetadata, StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("PortalPlatform", StringComparison.OrdinalIgnoreCase)
            || metadata.EndsWith("PortalRitual", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains(BalbalaFogExcludePattern, StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("FlameJet", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("DartTrap", StringComparison.OrdinalIgnoreCase)
            || metadata.Contains("Sawblade", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Renders the built-in formal Trial of the Sekhemas automation script (<c>00_sekhema_trial.js</c>).
    /// </summary>
    public static string RenderTrialScript()
    {
        var sb = new StringBuilder(8192);
        sb.AppendLine($"// 丝克玛试炼（一阶段升华）正式版自动化脚本 v{FormalScriptVersion}");
        sb.AppendLine("// 由 SekhemaTrialCatalog 单一数据源生成：支持 G2_2 巴尔巴拉取币 -> G2_13 领币/放圣物 -> 一层全房型推进 -> 拉特尔凯奇首领战 -> 荣誉耗尽自动重开");
        sb.AppendLine("const SEKHEMA_CONFIG = {");
        sb.AppendLine("  floor1Area: \"" + Floor1AreaCode + "\",");
        sb.AppendLine("  lobbyArea: \"" + TrialLobbyAreaCode + "\",");
        sb.AppendLine("  balbalaArea: \"" + BalbalaAreaCode + "\",");
        sb.AppendLine("  maxRetries: 5,");
        sb.AppendLine("  freshBaryaSlot: { x: " + FreshBaryaSlotScreenX + ", y: " + FreshBaryaSlotScreenY + " },");
        sb.AppendLine("  relicSlot: { x: " + UnlockedRelicSlotScreenX + ", y: " + UnlockedRelicSlotScreenY + " },");
        sb.AppendLine("  confirmBtn: { x: " + RelicAltarConfirmScreenX + ", y: " + RelicAltarConfirmScreenY + " },");
        sb.AppendLine("  floor1Cols: {");
        for (int i = 0; i < Floor1Columns.Count; i++)
        {
            var c = Floor1Columns[i];
            sb.Append("    ").Append(c.Column).Append(": { x: ").Append(c.ScreenX).Append(", ys: [")
              .Append(string.Join(", ", c.CandidateScreenYs)).Append("] }");
            sb.AppendLine(i + 1 < Floor1Columns.Count ? "," : "");
        }
        sb.AppendLine("  }");
        sb.AppendLine("};");
        sb.AppendLine("""

combat.setAutoRules(false);
let lastFlaskMs = 0, lastManaMs = 0, lastRMs = 0, lastQMs = 0, lastTMs = 0, lastRollMs = 0;

function sekCheckFlasks() {
  const now = Date.now(), v = player.vitals();
  if (!player.isLifeFlaskActive() && v.hpPct <= 80 && (now - lastFlaskMs) >= 1000) {
    input.tap("1", 40); lastFlaskMs = now;
  }
  if (!player.isManaFlaskActive() && v.manaPct <= 14 && v.hpPct > 84 && (now - lastManaMs) >= 4500) {
    input.tap("2", 40); lastManaMs = now;
  }
}

function sekCountSrs() {
  const ents = world.entities() || [];
  let n = 0;
  for (let i = 0; i < ents.length; i++) {
    if ((ents[i].metadata || "").includes("RagingSpiritPlayerSummoned")) n++;
  }
  return n;
}

function sekIsTrialFailed() {
  return (typeof ui.modalKind === "function" && ui.modalKind() === "SanctumTrialFailed") || player.isDead();
}

function sekPathInfo(tx, ty) {
  const fp = nav.findPath ? nav.findPath(tx, ty) : null;
  if (!fp || !fp.points || fp.points.length === 0) return { ok: false, pts: 9999, err: 9999, points: [] };
  const last = fp.points[fp.points.length - 1];
  const err = Math.hypot(last.x - tx, last.y - ty);
  return { ok: err < 48, pts: fp.points.length, err: Math.round(err), points: fp.points };
}

function sekIsAtExitChamber() {
  const p = player.grid();
  return !!(world.entities() || []).find(e =>
    /SanctumMapDevice/i.test(e.metadata || "") && e.targetable && Math.hypot(e.x - p.x, e.y - p.y) < 260);
}

function sekGetQuests() {
  return (quest.list() || []).filter(q =>
    /絲克瑪|試煉|水晶|崛起|擊敗|生存|儀式|聖杯|關卡|沙漏|祭祀|終點|首領|完成|榮譽|門|開關/.test((q.title || "") + (q.detail || "")));
}

function sekIsRoomCleared() {
  if (sekIsAtExitChamber()) return true;
  return sekGetQuests().some(q => /試煉完成|Trial Complete/i.test((q.title || "") + " " + (q.detail || "")));
}

function sekIsTrapNearby(px, py) {
  const ents = world.entities() || [];
  for (let i = 0; i < ents.length; i++) {
    const m = ents[i].metadata || "";
    if (/GroundSpike|FlameJet|FireTrap|DartTrap|Sawblade|BeamTrap/i.test(m) && !/HourglassLethal|PortalRitual/i.test(m)) {
      if (Math.hypot(ents[i].x - px, ents[i].y - py) < 22) return true;
    }
  }
  return false;
}

function sekQuickFlameWall() {
  const now = Date.now();
  if ((now - lastRMs) < 1500 || sekCountSrs() >= 8) return;
  const p = player.grid();
  const mob = (world.entities() || []).find(e =>
    e.category === "Monster" && e.alive && !e.friendly && e.targetable && e.hpCur > 0
    && !/PlayerSummoned|Firewall|HourglassLethal|PortalRitual$|PortalPlatform|GroundSpike|Trap|Turret|Pillar/i.test(e.metadata || "")
    && Math.hypot(e.x - p.x, e.y - p.y) < 44);
  if (mob) {
    lastRMs = now;
    const aim = world.gridToScreen(p.x + (mob.x - p.x) * 0.72, p.y + (mob.y - p.y) * 0.72);
    if (aim && aim.onScreen) {
      input.moveMouse(Math.min(1760, Math.max(160, aim.screenX)), Math.min(815, Math.max(125, aim.screenY)));
      sleep(10); input.tap("R", 40); sleep(120);
    }
  }
}

function sekWalkAStar(tx, ty, arriveDist, maxMs, allowCast, rollTraps) {
  const t0 = Date.now();
  let anchor = player.grid(), lastMovedAt = Date.now(), stuck = 0, prev = anchor;
  while (isRunning() && Date.now() - t0 < maxMs) {
    if (sekIsTrialFailed() || game.areaCode() !== SEKHEMA_CONFIG.floor1Area) return false;
    sekCheckFlasks();
    if (allowCast) sekQuickFlameWall();
    const p = player.grid();
    if (Math.hypot(p.x - tx, p.y - ty) <= arriveDist) return true;
    if (Math.hypot(p.x - anchor.x, p.y - anchor.y) >= 10) { anchor = p; lastMovedAt = Date.now(); }
    if (Date.now() - lastMovedAt > 4800) {
      nav.moveTo(tx, ty, { arriveDist: arriveDist + 4, timeoutMs: 7500 });
      return Math.hypot(player.grid().x - tx, player.grid().y - ty) <= arriveDist + 14;
    }
    if (Math.hypot(p.x - prev.x, p.y - prev.y) < 2.5) stuck++; else { stuck = 0; prev = p; }
    const fp = nav.findPath ? nav.findPath(tx, ty) : null;
    let sx = tx, sy = ty;
    if (fp && fp.points && fp.points.length > 0) {
      const minD = stuck >= 2 ? 8 : 18;
      let chosen = fp.points[fp.points.length - 1];
      for (let i = 0; i < fp.points.length; i++) {
        if (Math.hypot(fp.points[i].x - p.x, fp.points[i].y - p.y) >= minD) { chosen = fp.points[i]; break; }
      }
      sx = chosen.x; sy = chosen.y;
    }
    if (rollTraps && (Date.now() - lastRollMs) >= 1500 && sekIsTrapNearby(sx, sy)) {
      const sc = world.gridToScreen(sx, sy);
      if (sc && sc.onScreen) {
        lastRollMs = Date.now();
        input.moveMouse(Math.min(1760, Math.max(160, sc.screenX)), Math.min(815, Math.max(125, sc.screenY)));
        sleep(10); input.tap("Space", 45); sleep(340);
        continue;
      }
    }
    if (stuck >= 3) {
      nav.moveTo(tx, ty, { arriveDist: arriveDist + 4, timeoutMs: 6500 });
      stuck = 0; anchor = player.grid(); lastMovedAt = Date.now();
    } else {
      nav.stepToward(sx, sy, { holdMs: 175, arriveDist: 4 }); sleep(45);
    }
  }
  return Math.hypot(player.grid().x - tx, player.grid().y - ty) <= arriveDist + 14;
}

function sekCastAt(t) {
  const now = Date.now(), p = player.grid(), srs = sekCountSrs();
  if (srs < 9 && (now - lastRMs) >= 850) {
    lastRMs = now;
    const aim = world.gridToScreen(p.x + (t.x - p.x) * 0.78, p.y + (t.y - p.y) * 0.78);
    if (aim && aim.onScreen) {
      input.moveMouse(Math.min(1760, Math.max(160, aim.screenX)), Math.min(815, Math.max(125, aim.screenY)));
      sleep(10); input.tap("R", 40); sleep(520);
    }
  } else if ((now - lastQMs) >= 6000 && t.hpMax > 700) {
    lastQMs = now;
    const aim = world.worldToScreen(t.worldX, t.worldY, t.worldZ);
    if (aim && aim.onScreen) {
      input.moveMouse(Math.min(1760, Math.max(160, aim.screenX)), Math.min(815, Math.max(125, aim.screenY)));
      sleep(10); input.tap("Q", 40); sleep(640);
    }
  } else if ((now - lastTMs) >= 1200) {
    lastTMs = now;
    const aim = world.worldToScreen(t.worldX, t.worldY, t.worldZ);
    if (aim && aim.onScreen) {
      input.moveMouse(Math.min(1760, Math.max(160, aim.screenX)), Math.min(815, Math.max(125, aim.screenY)));
      sleep(10); input.tap("T", 40); sleep(480);
    }
  }
}

function sekFindTrueExit() {
  const lms = (world.landmarks() || []).filter(l => /TreasureEntrance|Treasure/i.test(l.name || ""));
  let best = null;
  for (let i = 0; i < lms.length; i++) {
    const pi = sekPathInfo(lms[i].x, lms[i].y);
    if (pi.ok && (!best || pi.pts < best.pts)) best = { l: lms[i], pts: pi.pts, points: pi.points };
  }
  return best;
}

function sekClaimExitRewards() {
  const p = player.grid();
  const rewards = (world.entities() || []).filter(e =>
    /SanctumKeyDispenser|SanctumMinorWaterFountain|SanctumMajorWaterFountain|SanctumRestoreFountain|SanctumFountain|SanctumHonour/i.test(e.metadata || "")
    && !/Pledge|Affliction/i.test(e.metadata || "")
    && e.targetable && !e.opened && Math.hypot(e.x - p.x, e.y - p.y) < 280);
  for (let i = 0; i < rewards.length; i++) {
    const rw = rewards[i];
    log("[SEKHEMA] 领取出口室安全奖励: " + (rw.metadata || "").split("/").pop());
    nav.interact({ id: rw.id }, { arriveDist: 18, expectZoneChange: false, retries: 2, timeoutMs: 5000 });
    sleep(650);
    if (ui.isDialogOpen()) {
      const opts = ui.dialogOptions() || [];
      for (let j = 0; j < opts.length; j++) {
        const txt = typeof opts[j] === "string" ? opts[j] : (opts[j].text || "");
        if (/恢復|榮譽|Restore|Honour|Water|神聖/i.test(txt)) { ui.selectDialog(txt); sleep(500); break; }
      }
      if (ui.isDialogOpen()) { ui.closeDialog(); sleep(250); }
    }
  }
}

function sekSelectNextRoom(nextCol) {
  const spec = SEKHEMA_CONFIG.floor1Cols[nextCol];
  if (!spec) return false;
  const p0 = player.grid();
  let tr = (world.entities() || []).find(e => /AreaTransition_Sanctum/i.test(e.metadata || "") && e.targetable && Math.hypot(e.x - p0.x, e.y - p0.y) < 260);
  if (!tr) {
    const mapDev = (world.entities() || []).find(e => /SanctumMapDevice/i.test(e.metadata || "") && e.targetable && Math.hypot(e.x - p0.x, e.y - p0.y) < 300);
    if (!mapDev) return false;
    sekWalkAStar(mapDev.x, mapDev.y, 18, 12000, false, false);
    nav.interact({ id: mapDev.id }, { arriveDist: 22, expectZoneChange: false, retries: 1, timeoutMs: 5000 });
    sleep(900);
    for (let i = 0; i < spec.ys.length; i++) {
      input.moveMouse(spec.x, spec.ys[i], true); sleep(200);
      input.click(spec.x, spec.ys[i], "LMB", 75, true); sleep(900);
      tr = (world.entities() || []).find(e => /AreaTransition_Sanctum/i.test(e.metadata || "") && e.targetable && Math.hypot(e.x - player.grid().x, e.y - player.grid().y) < 260);
      if (tr) { log("[SEKHEMA] 已选择第 " + nextCol + " 列房间 -> 传送门 id=" + tr.id); break; }
    }
    if (!tr) { input.tap("Escape", 40); sleep(400); return false; }
  }
  const pBefore = player.grid();
  for (let et = 1; et <= 3; et++) {
    nav.interact({ id: tr.id }, { arriveDist: 20, expectZoneChange: false, retries: 2, timeoutMs: 7000 });
    sleep(2200);
    if (Math.hypot(player.grid().x - pBefore.x, player.grid().y - pBefore.y) > 250) return true;
  }
  return false;
}

function sekClearRoom(col) {
  const p0 = player.grid();
  const qText = sekGetQuests().map(q => (q.title || "") + " " + (q.detail || "")).join(" | ");
  script.setStep("[丝克玛试炼] 清理第 " + col + " 列房间");

  // Boss Room (Col 7 / arena_01: Rattlecage, the Earthbreaker)
  const arenaLm = (world.landmarks() || []).find(l => /arena_01/i.test(l.name || ""));
  if (col === 7 || (arenaLm && Math.hypot(p0.x - arenaLm.x, p0.y - arenaLm.y) < 900)) {
    script.setStep("[丝克玛试炼] 首领战：拉特尔凯奇");
    if (arenaLm) sekWalkAStar(arenaLm.x, arenaLm.y, 40, 20000, true, false);
    const bt0 = Date.now();
    let seen = false, deadTicks = 0;
    while (isRunning() && Date.now() - bt0 < 180000) {
      if (sekIsTrialFailed() || game.areaCode() !== SEKHEMA_CONFIG.floor1Area) return false;
      sekCheckFlasks();
      const p = player.grid();
      const boss = (world.entities() || []).find(e =>
        e.category === "Monster" && e.alive && !e.friendly && e.hpCur > 0
        && (e.isBoss || /Rattlecage|Earthbreaker|SanctumBoss/i.test(e.metadata || "") || e.hpMax > 3500)
        && !/PlayerSummoned|Firewall|HourglassLethal|Trap/i.test(e.metadata || "")
        && Math.hypot(e.x - p.x, e.y - p.y) < 550);
      if (!boss) {
        if (seen) { deadTicks++; if (deadTicks >= 15 || sekIsRoomCleared()) return true; }
        else if (arenaLm) sekWalkAStar(arenaLm.x, arenaLm.y, 20, 4000, true, false);
        sleep(200); continue;
      }
      seen = true; deadTicks = 0;
      const d = Math.hypot(boss.x - p.x, boss.y - p.y);
      if (d < 26) {
        const dx = p.x - boss.x, dy = p.y - boss.y, dl = Math.max(1, Math.hypot(dx, dy));
        nav.stepToward(p.x + (dx / dl) * 30, p.y + (dy / dl) * 30, { holdMs: 160, arriveDist: 5 });
      } else if (d > 48) {
        nav.stepToward(boss.x, boss.y, { holdMs: 160, arriveDist: 32 });
      } else {
        const ang = Math.atan2(p.y - boss.y, p.x - boss.x) + 0.45;
        nav.stepToward(boss.x + Math.cos(ang) * 36, boss.y + Math.sin(ang) * 36, { holdMs: 130, arriveDist: 5 });
      }
      sekCastAt(boss);
      sleep(55);
    }
    return sekIsRoomCleared();
  }

  // Escape Trial (HourglassLethal death crystals)
  const crystals = (world.entities() || []).filter(e => /HourglassLethal/i.test(e.metadata || "") && e.targetable && !e.opened && Math.hypot(e.x - p0.x, e.y - p0.y) < 850)
    .filter(c => sekPathInfo(c.x, c.y).ok);
  if (crystals.length > 0 || /關閉水晶|死亡水晶/.test(qText)) {
    const done = {};
    for (let step = 1; step <= 16 && isRunning() && !sekIsRoomCleared() && !sekIsTrialFailed(); step++) {
      const rem = (world.entities() || []).filter(e => /HourglassLethal/i.test(e.metadata || "") && e.targetable && !e.opened && !done[e.id] && Math.hypot(e.x - p0.x, e.y - p0.y) < 900)
        .map(c => ({ c, pi: sekPathInfo(c.x, c.y) })).filter(x => x.pi.ok).sort((a, b) => a.pi.pts - b.pi.pts);
      if (rem.length === 0) break;
      const target = rem[0].c;
      sekWalkAStar(target.x, target.y, 18, 18000, true, false);
      for (let tries = 1; tries <= 4; tries++) {
        const cur = (world.entities() || []).find(e => e.id === target.id);
        if (!cur || !cur.targetable || cur.opened) { done[target.id] = true; break; }
        const sc = world.worldToScreen(cur.worldX, cur.worldY, cur.worldZ + 12);
        if (sc && sc.onScreen) { input.click(sc.screenX, sc.screenY, "LMB", 55); sleep(300); }
        else { nav.stepToward(cur.x, cur.y, { holdMs: 130, arriveDist: 8 }); sleep(100); }
      }
      done[target.id] = true;
    }
    sleep(800);
    return sekIsRoomCleared();
  }

  // Hourglass Trial (SanctumEncounterTimer)
  const timerObj = (world.entities() || []).find(e => /SanctumEncounterTimer/i.test(e.metadata || "") && e.targetable && !e.opened && Math.hypot(e.x - p0.x, e.y - p0.y) < 850 && sekPathInfo(e.x, e.y).ok);
  if (timerObj || /沙漏|存活|倒數|生存/.test(qText)) {
    if (timerObj) {
      sekWalkAStar(timerObj.x, timerObj.y, 18, 18000, true, false);
      nav.interact({ id: timerObj.id }, { arriveDist: 20, expectZoneChange: false, retries: 3, timeoutMs: 6000 });
      sleep(600);
    }
    const ht0 = Date.now(), anchor = player.grid();
    while (isRunning() && Date.now() - ht0 < 110000 && !sekIsRoomCleared() && !sekIsTrialFailed()) {
      sekCheckFlasks();
      const p = player.grid(), now = Date.now();
      const hs = (world.entities() || []).filter(e => e.category === "Monster" && e.alive && !e.friendly && e.targetable && e.hpCur > 0
        && !/PlayerSummoned|Firewall|HourglassLethal|PortalRitual$|PortalPlatform|GroundSpike|Trap|Turret|Pillar/i.test(e.metadata || "")
        && Math.hypot(e.x - p.x, e.y - p.y) < 220).sort((a, b) => Math.hypot(a.x - p.x, a.y - p.y) - Math.hypot(b.x - p.x, b.y - p.y));
      if (hs.length > 0) {
        const t = hs[0], d = Math.hypot(t.x - p.x, t.y - p.y);
        if (d < 26) {
          const dx = p.x - t.x, dy = p.y - t.y, dl = Math.max(1, Math.hypot(dx, dy));
          nav.stepToward(p.x + (dx / dl) * 28, p.y + (dy / dl) * 28, { holdMs: 140, arriveDist: 5 });
        } else {
          const ang = (now - ht0) * 0.0018;
          nav.stepToward(anchor.x + Math.cos(ang) * 36, anchor.y + Math.sin(ang) * 36, { holdMs: 120, arriveDist: 5 });
        }
        sekCastAt(t);
      } else {
        const ang = (now - ht0) * 0.0018;
        nav.stepToward(anchor.x + Math.cos(ang) * 36, anchor.y + Math.sin(ang) * 36, { holdMs: 140, arriveDist: 5 });
      }
      sleep(60);
    }
    return sekIsRoomCleared();
  }

  // Universal Ritual / Chalice / Gauntlet clearer
  const isGauntlet = !/祭祀|稀有|聖杯/.test(qText);
  const rt0 = Date.now(), leverFailUntil = {}, visitedPockets = {};
  const offsets = [[220, 0], [220, -180], [220, 180], [0, -220], [0, 220], [-220, 0], [-220, -180], [-220, 180], [360, 0]];
  let expIdx = 0;
  while (isRunning() && Date.now() - rt0 < 150000) {
    if (sekIsTrialFailed() || game.areaCode() !== SEKHEMA_CONFIG.floor1Area) return false;
    if (sekIsRoomCleared()) return true;
    sekCheckFlasks();
    const p = player.grid(), now = Date.now();

    const sw = (world.entities() || []).filter(e => e.category === "Object" && e.targetable && !e.opened
      && (!leverFailUntil[e.id] || now >= leverFailUntil[e.id])
      && /SanctumGenericLever|Switch|Lever|Mechanism|Button|Plate|Wheel/i.test(e.metadata || "")
      && !/SmallChest|Airlock|MapDevice|RoomSelectorDoor|KeyPlinth|KeyDispenser|Fountain|Mote|Indicator|LogicDoor/i.test(e.metadata || "")
      && Math.hypot(e.x - p0.x, e.y - p0.y) < 950)
      .map(e => ({ e, pi: sekPathInfo(e.x, e.y) })).filter(x => x.pi.ok).sort((a, b) => a.pi.pts - b.pi.pts)[0];
    if (sw) {
      if (sekWalkAStar(sw.e.x, sw.e.y, 18, 22000, true, true)) {
        nav.interact({ id: sw.e.id }, { arriveDist: 22, expectZoneChange: false, retries: 3, timeoutMs: 6000 });
        sleep(550);
      } else {
        leverFailUntil[sw.e.id] = Date.now() + 20000;
      }
      continue;
    }

    const hostiles = (world.entities() || []).filter(e => e.category === "Monster" && e.alive && !e.friendly && e.targetable && e.hpCur > 0
      && !/PlayerSummoned|Firewall|HourglassLethal|PortalRitual$|PortalPlatform|GroundSpike|Trap|Turret|Pillar/i.test(e.metadata || "")
      && Math.hypot(e.x - p0.x, e.y - p0.y) < 950);
    hostiles.sort((a, b) => {
      const aP = /PortalRitualCaster/i.test(a.metadata || "") ? 0 : (a.hpMax > 1200 ? 1 : 2);
      const bP = /PortalRitualCaster/i.test(b.metadata || "") ? 0 : (b.hpMax > 1200 ? 1 : 2);
      if (aP !== bP) return aP - bP;
      return Math.hypot(a.x - p.x, a.y - p.y) - Math.hypot(b.x - p.x, b.y - p.y);
    });
    let target = null;
    for (let i = 0; i < Math.min(hostiles.length, 6); i++) {
      const h = hostiles[i], hd = Math.hypot(h.x - p.x, h.y - p.y);
      if (isGauntlet && hd > 48 && h.hpMax < 1200) continue;
      if (hd < 55 || sekPathInfo(h.x, h.y).ok) { target = h; break; }
    }
    if (target) {
      const d = Math.hypot(target.x - p.x, target.y - p.y);
      if (d > 52) { sekWalkAStar(target.x, target.y, 40, 4500, true, isGauntlet); continue; }
      if (d < 22) {
        const dx = p.x - target.x, dy = p.y - target.y, dl = Math.max(1, Math.hypot(dx, dy));
        nav.stepToward(p.x + (dx / dl) * 28, p.y + (dy / dl) * 28, { holdMs: 140, arriveDist: 5 });
      }
      sekCastAt(target);
      sleep(50);
      continue;
    }

    const exitInfo = sekFindTrueExit();
    if (exitInfo && expIdx % 2 === 0) {
      const chunkT0 = Date.now();
      let reachedExit = false;
      while (isRunning() && Date.now() - chunkT0 < 45000 && !sekIsTrialFailed()) {
        if (sekIsRoomCleared()) { reachedExit = true; break; }
        const pNow = player.grid();
        if (Math.hypot(pNow.x - exitInfo.l.x, pNow.y - exitInfo.l.y) <= 28) { reachedExit = true; break; }
        const nearSw = (world.entities() || []).find(e => e.category === "Object" && e.targetable && !e.opened
          && (!leverFailUntil[e.id] || Date.now() >= leverFailUntil[e.id])
          && /SanctumGenericLever|Switch|Lever/i.test(e.metadata || "")
          && Math.hypot(e.x - pNow.x, e.y - pNow.y) < 320 && sekPathInfo(e.x, e.y).ok);
        if (nearSw) break;
        if (!sekWalkAStar(exitInfo.l.x, exitInfo.l.y, 26, 12000, true, true)
            && Math.hypot(player.grid().x - pNow.x, player.grid().y - pNow.y) < 15) break;
      }
      if (reachedExit) {
        const piDeep = sekPathInfo(exitInfo.l.x + 150, exitInfo.l.y);
        if (piDeep.points.length > 2) sekWalkAStar(piDeep.points[piDeep.points.length - 1].x, piDeep.points[piDeep.points.length - 1].y, 18, 8000, false, false);
        if (sekIsRoomCleared()) return true;
      }
    }

    const pCur = player.grid();
    let movedPocket = false;
    for (let tries = 0; tries < offsets.length; tries++) {
      const idx = (expIdx + tries) % offsets.length;
      const piExp = sekPathInfo(pCur.x + offsets[idx][0], pCur.y + offsets[idx][1]);
      if (piExp.points.length > 3) {
        const ep = piExp.points[piExp.points.length - 1];
        const key = Math.round(ep.x / 70) + "," + Math.round(ep.y / 70);
        if (visitedPockets[key]) continue;
        visitedPockets[key] = true;
        expIdx = idx + 1;
        sekWalkAStar(ep.x, ep.y, 26, 10000, true, true);
        movedPocket = true;
        break;
      }
    }
    if (!movedPocket) { for (const k in visitedPockets) delete visitedPockets[k]; sleep(250); }
  }
  return sekIsRoomCleared();
}

function sekWalkToExitChamber() {
  if (sekIsAtExitChamber()) return true;
  const exitInfo = sekFindTrueExit();
  if (!exitInfo) return false;
  sekWalkAStar(exitInfo.l.x, exitInfo.l.y, 18, 25000, true, true);
  const piDeep = sekPathInfo(exitInfo.l.x + 150, exitInfo.l.y);
  if (piDeep.points.length > 2) sekWalkAStar(piDeep.points[piDeep.points.length - 1].x, piDeep.points[piDeep.points.length - 1].y, 16, 10000, false, false);
  sleep(600);
  return true;
}

function runSekhemaTrialMode() {
  log("[SEKHEMA] 丝克玛试炼模式启动 (dryRun=" + script.isDryRun() + ", area=" + game.areaCode() + ")");
  if (script.isDryRun()) {
    log("[SEKHEMA][DRY-RUN] 模式预检通过：已加载 7 列试炼地图表与 6 类房型状态机。");
    return;
  }

  for (let attempt = 1; attempt <= SEKHEMA_CONFIG.maxRetries && isRunning(); attempt++) {
    if (!game.inGame()) { game.ensureLoggedIn(150000); continue; }

    if (sekIsTrialFailed() && game.areaCode() === SEKHEMA_CONFIG.floor1Area) {
      log("[SEKHEMA] 检测到试炼荣誉归零，执行检查点重生返回 G2_13 大厅重开...");
      mission.respawnAtCheckpoint();
      sleep(2500);
    }

    if (game.areaCode() === "G2_town") {
      mission.enterZone("絲克瑪試煉|" + SEKHEMA_CONFIG.lobbyArea);
      sleep(2500);
    }

    if (game.areaCode() === SEKHEMA_CONFIG.lobbyArea) {
      let tr = (world.entities() || []).find(e => /SanctumEntranceTransition/i.test(e.metadata || ""));
      if (!tr || !tr.targetable) {
        const balNpc = (world.entities() || []).find(e => /BalbalaReleased/i.test(e.metadata || "") && e.targetable);
        if (balNpc) {
          nav.moveTo(balNpc.x, balNpc.y, { arriveDist: 18, timeoutMs: 12000 });
          nav.interact({ id: balNpc.id }, { arriveDist: 22, expectZoneChange: false, retries: 2, timeoutMs: 6000 });
          sleep(600);
          if (ui.isDialogOpen()) {
            const picked = ui.selectDialog("再次嘗試試煉|絲克瑪試煉|Retry");
            if (picked && picked.ok) {
              sleep(700);
              if (ui.modalKind() === "QuestReward") {
                input.moveMouse(961, 542, true); sleep(200);
                input.click(961, 542, "LMB", 70, true); sleep(700);
              }
            }
            if (ui.isDialogOpen()) { ui.closeDialog(); sleep(250); }
          }
        }
        const altar = (world.entities() || []).find(e => /SanctumEntranceAltar|SanctumRelicDevice/i.test(e.metadata || "") && e.targetable);
        if (altar) {
          nav.moveTo(altar.x, altar.y, { arriveDist: 16, timeoutMs: 12000 });
          nav.interact(altar.metadata.split("/").pop(), { arriveDist: 22, expectZoneChange: false, retries: 1, timeoutMs: 6000 });
          sleep(1200);
          if (loot.inventoryInfo().isOpen || ui.modalKind() === "SanctumRelicAltar") {
            input.moveMouse(SEKHEMA_CONFIG.confirmBtn.x, SEKHEMA_CONFIG.confirmBtn.y, true); sleep(200);
            input.click(SEKHEMA_CONFIG.confirmBtn.x, SEKHEMA_CONFIG.confirmBtn.y, "LMB", 85, true); sleep(3000);
          }
        }
        tr = (world.entities() || []).find(e => /SanctumEntranceTransition/i.test(e.metadata || ""));
      }
      if (tr && tr.targetable) {
        nav.interact("SanctumEntranceTransition", { arriveDist: 22, expectZoneChange: true, retries: 3, timeoutMs: 14000 });
        sleep(3000);
      }
    }

    if (game.areaCode() === SEKHEMA_CONFIG.floor1Area) {
      const c0 = sekClearRoom(0);
      if (c0) sekWalkToExitChamber();
      let completedBoss = false;
      for (let col = 1; col <= 7 && isRunning(); col++) {
        if (sekIsTrialFailed() || game.areaCode() !== SEKHEMA_CONFIG.floor1Area) break;
        sekClaimExitRewards();
        if (!sekSelectNextRoom(col)) break;
        if (!sekClearRoom(col)) break;
        if (col === 7) { completedBoss = true; break; }
        sekWalkToExitChamber();
      }
      if (completedBoss) {
        log("[SEKHEMA] === 第一阶段丝克玛试炼通关！首领拉特尔凯奇已击败，前往升华祭坛！ ===");
        break;
      }
    }
  }
}

runSekhemaTrialMode();
""");
        return sb.ToString();
    }
}
