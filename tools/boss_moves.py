"""Build Act 1 move tables from public PoE2DB HTML. Never execute page code or Lua."""
import argparse
import datetime
import html
import json
from pathlib import Path
import re

BASE = "https://poe2db.tw/us/"
OUTPUT = Path(__file__).resolve().parents[1] / "src/POE2Radar.Overlay/Combat/act1_boss_moves.json"
# Encounter id, area(s), page slug, included forms. + denotes a secondary actor.
# Keep the whitelist explicit. Some pages also contain atlas, cruel or standalone variants.
CAMPAIGN = [
    ("miller", "G1_1", "The_Bloated_Miller", "SwollenMillerBoss"),
    ("beira", "G1_2", "Beira_of_the_Rotten_Pack", "UrchinHagBoss"),
    ("devourer", "G1_3", "The_Devourer", "MudBurrowerHeadBoss +MudBurrowerTailBoss_ +MudBurrowerHeadTrap +MudBurrowerHeadTrap2"),
    ("brambleghast", "G1_4", "The_Brambleghast", "CarnivorousPlantEaterOldForest_"),
    ("rust_king", "G1_5", "The_Rust_King", "TheRustKingBoss"),
    ("ervig", "G1_6 G1_10", "The_Rotten_Druid", "FungusBehemoth"),
    ("lachlann", "G1_7", "Lachlann_of_Endless_Lament", "BitterGuyBoss"),
    ("draven", "G1_8", "Draven%2C_the_Eternal_Praetor", "HusbandMonster +HusbandMonsterApparition"),
    ("asinia", "G1_9", "Asinia%2C_the_Praetors_Consort", "WifeMonster +WifeMonsterApparition_"),
    ("crowbell", "G1_11", "The_Crowbell", "CrowBellBoss_"),
    ("mist_king", "G1_12", "The_King_in_the_Mists", "VoodooKingBoss2 VoodooKingBoss3"),
    ("executioner", "G1_13_2", "The_Executioner", "GuillotineExecutioner"),
    ("candlemass", "G1_15", "Candlemass%2C_the_Living_Rite", "ManorGargoyleBoss"),
    ("geonor", "G1_15", "Count_Geonor", "BaronBossHumanForm BaronBossHumanFormWolf"),
    ("geonor", "G1_15", "Geonor%2C_the_Putrid_Wolf", "BaronBossCorruptedWolfForm"),
]
EXTRA = [
    ("stenor", "Conquerors_NobleCemetery", "Stenor%2C_the_Dusk_Bringer", "SentinelMaceConquerorsBoss"),
    ("trivian", "Conquerors_NobleCemetery", "Trivian%2C_the_Dawn_Caller", "SentinelUnarmedConquerorsBoss"),
    ("moricar", "Conquerors_Prison", "Moricar%2C_the_Fell_Warden", "FrozenOneConquerorsBoss"),
]
LANDMARKS = [
    ("areagne", "G1_4", "Areagne%2C_Forgotten_Witch", "WitchHutBanshee"),
    ("vargir", "G1_13_1", "Vargir%2C_the_Feral_Mutt", "RabidDogLargeFarmlands"),
    ("yseld", "G1_13_2", "Yseld%2C_the_Burning_Sister", "WraithSpookyFireLANDMARK"),
]
GROUPS = {"campaign": CAMPAIGN, "conquerors": EXTRA, "landmark": LANDMARKS}

# Local interpretations, not timing or geometry supplied by PoE2DB. Effects such as
# ChargeFootstep, ChargeEnd, stationary cleaves and no-movement curses aren't dashes.
CHARGES = set("""
TCSwollenMillerCharge TCSwollenMillerChargeEnraged SwollenMillerChargeNear
SwollenMillerChargeMediumNear SwollenMillerChargeFar DTTHusbandDash CrowbellBellCharge TCCrowbell
TCBaronBossHumanImpale EAABaronWolfBloodBallDash TCBaronBossHowlChargeOut GABaronBossFogDash
VoodooKingDashForward GraveyardGhostDashToTarget GraveyardGhostDashToTargetFar
""".split())
LEAPS = set("""
DTTCrowbellLeapSlam DTTCrowbellLeapSlamEnraged CrowbellLeapSlam CrowbellLeapSlamEnraged
EAAExecutionerLeapSlam DTTManorGargoyleLeapSlam EASBaronWolfLeapMid EASBaronWolfLeapLong
EASBaronWolfLeapLong2 DTTBaronBossCorruptWolfJump
""".split())


# Optional local templates for snapshots that contain a destination but no shape.
# These are qualitative hypotheses. Radii and angles live in BossMovePredictor.
LINES = set("""
SwollenMillerSlam SwollenMillerSlamTriggerGA HagBossIceSpear TBRustKingBeam
HusbandMonsterBlazingLance CrowbellSlamWave GAVoodooKingVineSlam
MPABaronHumanEpicThrustProj GABaronWolfDashDangerRectangle
""".split())
CONES = set("""
GSWifeMonsterBoneCone MPSBaronBossCorruptWolfIceBreath
GAMarakethSentinelUnarmedBossFistSlamFrontalCone
""".split())
IMPACTS = set("""
GTCarrionCroneIceSpikeFieldEnemyTargeted GSCarrionCroneSpikeExplode
GAMudBurrowerHeadSlam EASCarnivorousPlantBossHammerSlam
GSFungusBehemothRockSmash BitterGuySlam BitterGuyBrutusSlam
GSWifeMonsterDelayedBlast GSWifeMonsterDelayedBlastLarge EASWifeMonsterDelayedBlast
GACrowbellLeapSlamImpact GACrowbellLeapSlamImpactEnraged
GAExecutionerSlam GAExecutionerMegaSlam ExecutionerChannelledSlam
GABaronWolfBloodTeleSlam GABaronCorruptWolfBloodTeleSlam
GAMarakethMaceBossHeavySlam GAMarakethSentinelUnarmedBossFistSlam GAFrozenOneCascadeSlam
""".split())


def classify(key, types):
    if key in CHARGES:
        return "charge"
    if key in LEAPS:
        return "leap"
    if re.search("Summon|Spawn|Revive|RaiseWolves", key):
        return "summon"
    if re.search("Slam|Stomp|Crush|Smash", key):
        return "slam"
    if re.search("Projectile|Mortar|Barrage|Volley|IceSpear", key) or (
            "Projectile" in types and "Melee" not in types and "Hit" in types):
        return "projectile"
    if re.search("DelayedBlast|Ground|Explosion|Detonate|Spike|Geyser|Fissure|Nova|Eruption|Rune", key):
        return "area"
    if "Melee" in types:
        return "melee"
    return "other"


def card_properties(markup):
    fields = {}
    for prop in re.findall(r'<div class="property">(.*?)</div>', markup, re.S):
        label, _, value = html.unescape(re.sub("<[^>]+>", "", prop)).partition(":")
        if label in ("Attack Time", "Cast Time", "Cooldown Time"):
            if value.strip() == "Instant":
                ms = 0
            else:
                m = re.fullmatch(r"([0-9.]+) sec", value.strip())
                if not m:
                    raise ValueError(f"Unknown {label}: {value}")
                ms = round(float(m[1]) * 1000)
            fields[{"Attack Time": "attackMs", "Cast Time": "castMs", "Cooldown Time": "cooldownMs"}[label]] = ms
        elif label == "Attack Damage" and value.strip().endswith("%"):
            fields["attackDamagePct"] = float(value.strip()[:-1])
    return fields


def parse_page(text, include):
    end = 0
    forms = {}
    # The page lists cards in a different order than skillList. Join by ID within one form.
    for match in re.finditer(r'<pre>-- src\\Data\\Spectres\.lua.*?</pre>', text, re.S):
        page, end = text[end:match.start()], match.end()
        lua = html.unescape(match[0])
        meta = re.search(r'minions\["([^"]+)"\]', lua)[1]
        form = meta.rsplit("/", 1)[-1]
        if form not in include:
            continue
        cards = {}
        chunks = re.split(r'<div class="TitleBar TextGem">([^<]+)</div>', page)
        for key, content in zip(chunks[1::2], chunks[2::2]):
            if key in cards:
                raise ValueError(f"Duplicate card {form}/{key}")
            cards[key] = card_properties(content)
        keys = re.findall(r'"([^"]+)"', re.search(r'skillList = \{(.*?)\}', lua, re.S)[1])
        definitions = re.findall(r'skills\["([^"]+)"\] = \{(.*?)\n\}', lua, re.S)
        blocks = dict(definitions)
        if (len(keys) != len(set(keys)) or len(definitions) != len(keys) or
                set(keys) != set(blocks) or set(keys) != set(cards) or form in forms):
            raise ValueError(f"Skill/card mismatch for {meta}")
        if not keys and form != "BaronBossHumanFormWolf":
            raise ValueError(f"Unexpected empty skillList for {meta}")
        moves = []
        for key in keys:
            block = blocks[key]
            types = re.findall(r'\[SkillType\.(\w+)\] = true', block)
            flags = [flag for flag in ("base_cannot_be_blocked", "base_cannot_be_parried",
                     "base_skill_cannot_be_avoided_by_dodge_roll_or_blocked",
                     "base_skill_can_be_avoided_by_dodge_roll", "base_skill_cannot_be_parried",
                     "base_skill_can_be_blocked", "base_deal_no_damage",
                     "action_attack_or_cast_time_uses_animation_length", "is_area_damage")
                     if f'"{flag}"' in block]
            shape = ("Line" if key in LINES | CHARGES else "Cone" if key in CONES else
                     "Circle" if key in IMPACTS | LEAPS else None)
            moves.append({"id": key, "kind": classify(key, types), "types": types,
                          **({"estimatedShape": shape} if shape else {}),
                          **cards[key], **({"flags": flags} if flags else {})})
        forms[form] = {"metadata": meta, "name": re.search(r'\bname = "([^"]+)"', lua)[1],
                       "component": include[form], "skills": moves}
    if forms.keys() != include.keys():
        raise ValueError(f"Missing forms: {include.keys() - forms.keys()}")
    return list(forms.values())


def build(cache):
    records = []
    for category, pages in GROUPS.items():
        for boss, areas, slug, names in pages:
            expected = {n.lstrip("+"): n.startswith("+") for n in names.split()}
            text = (cache / (slug + ".html")).read_text(encoding="utf8")
            for form in parse_page(text, expected):
                records.append({"boss": boss, "group": category, "areas": areas.split(),
                                "source": BASE + slug, **form})
    if len({r["metadata"] for r in records}) != len(records):
        raise ValueError("Duplicate monster metadata")
    known = {s["id"] for r in records for s in r["skills"]}
    missing = (CHARGES | LEAPS | IMPACTS | LINES | CONES) - known
    if missing:
        raise ValueError(f"Review missing move IDs: {missing}")
    return records


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--sources", action="store_true")
    p.add_argument("--cache", type=Path)
    p.add_argument("--output", type=Path, default=OUTPUT)
    args = p.parse_args()
    if args.sources:
        for pages in GROUPS.values():
            for _, _, slug, _ in pages:
                print(slug)
        return
    if not args.cache:
        p.error("--cache required")
    records = build(args.cache)
    stamp = max((args.cache / (r["source"].split("/")[-1] + ".html")).stat().st_mtime for r in records)
    day = datetime.datetime.fromtimestamp(stamp, datetime.timezone.utc).date().isoformat()
    header = {"schema": 1, "retrievedUtc": day, "index": BASE + "Act_1",
              "credit": "PoE2DB (CC BY-NC-SA 3.0), game data Grinding Gear Games. Local estimates: kind, estimatedShape.",
              "license": "https://creativecommons.org/licenses/by-nc-sa/3.0/"}
    lines = [json.dumps(header)[:-1] + ', "forms": [']
    for record in records:
        start = json.dumps({k: v for k, v in record.items() if k != "skills"})[:-1]
        lines.append("  " + start + ', "skills": [')
        lines.append(",\n".join("    " + json.dumps(move) for move in record["skills"]))
        lines.append("  ]}" + ("," if record is not records[-1] else ""))
    lines.append("]}")
    tmp = args.output.with_suffix(".json.tmp")
    tmp.write_text("\n".join(lines) + "\n", encoding="utf8", newline="\n")
    if json.loads(tmp.read_text(encoding="utf8"))["forms"] != records:
        raise ValueError("Round trip failed")
    tmp.replace(args.output)
    for group in GROUPS:
        rows = [r for r in records if r["group"] == group]
        print(group, len({r["boss"] for r in rows}), "encounters,", len(rows), "forms,",
              sum(len(r["skills"]) for r in rows), "skill references")


if __name__ == "__main__":
    main()
