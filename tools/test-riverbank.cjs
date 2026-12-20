"use strict";

// node tools/test-riverbank.cjs [--published]
// 完整运行剧情入口。所有宿主调用仅操作本轮的内存场景，不使用游戏、输入设备或服务。
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { test } = require("node:test");
const vm = require("node:vm");

const filename = path.join(__dirname, "..", process.argv.includes("--published")
  ? "publish/config/scripts/campaign_act1.js"
  : "src/POE2Radar.Overlay/Scripting/BuiltInScripts/campaign_act1.js");
const campaign = new vm.Script(fs.readFileSync(filename, "utf8"), { filename });
const hash = 101;
const oldNpcKey = `a1:h:${hash}:obj:riverbank_tutorial_npc`;
const millerKey = "act1:normal:a1_miller_killed";
const empty = () => [];
const noop = () => {};

function entity(id, shortName, dist, category = "Object") {
  return {
    id, shortName, dist, category, metadata: "Metadata/" + shortName,
    x: 100 + dist, y: 100, targetable: true, opened: false, hpPct: 100,
  };
}

function play({
  start = "G1_1", stop = true, run, boss = false, gateDist = 100,
  npc = false, blocker = false, saved = {}, priorRules = true,
} = {}) {
  let area = start;
  let rules = priorRules;
  const actions = [];
  const writes = [];
  const state = { max_ticks: 12, stop_at_first_town: stop, ...saved };
  const record = action => actions.push(`${area}:${action}`);
  const miller = entity(10, "BloatedMiller", 32, "Monster");
  const town = entity(20, "ClearfellEncampment", gateDist, "AreaTransition");
  const wilderness = entity(21, "Clearfell", 12, "AreaTransition");
  const tutorial = entity(30, "TutorialNPCZombie", 9);
  const wall = entity(31, "TutorialBlocker1", 27);
  const transitions = () => {
    if (area === "G1_town") return [wilderness];
    return area === "G1_1" && gateDist != null ? [town] : [];
  };
  function entities(query) {
    const q = typeof query === "string" ? { pattern: query } : query || {};
    const items = transitions();
    if (area === "G1_1") {
      if (boss) items.push(miller);
      if (npc) items.push(tutorial);
      if (blocker) items.push(wall);
    }
    return items.filter(e =>
      (q.id == null || q.id === e.id) && (!q.category || q.category === e.category) &&
      (q.targetable == null || q.targetable === e.targetable) &&
      (!q.pattern || new RegExp(q.pattern, "i").test(e.metadata))
    ).sort((a, b) => a.dist - b.dist);
  }
  const host = {
    ...(run && { RIVERBANK_RUN: run }),
    log: noop, sleep: noop, isRunning: () => area !== "G1_2",
    waitUntil: predicate => predicate(), // 场景只在下方显式操作时更新
    script: {
      isDryRun: () => false, characterScope: () => "offline", setStep: noop,
      get: (key, fallback) => state[key] ?? fallback,
      set(key, value) { state[key] = value; writes.push([key, value]); },
    },
    game: {
      inGame: () => true, areaCode: () => area, areaLevel: () => 1,
      areaHash: () => area === "G1_1" ? hash : area === "G1_town" ? 102 : 103,
    },
    player: { grid: () => ({ x: 100, y: 100 }), isDead: () => false, hpPct: () => 100, manaPct: () => 100 },
    ui: { isDialogOpen: () => false, isResurrectOpen: () => false },
    quest: { active: empty, isAvailable: () => true },
    world: {
      entities, findNearest: query => entities(query)[0] || null,
      findTransitions: transitions, findBosses: () => entities({ id: miller.id }),
      findQuestNpcs: empty, findMonsters: empty, findPortals: empty,
      inHazard: () => false, nearestLandmark: () => null,
    },
    build: {
      getProfile: () => ({ className: "Witch" }),
      checkLevelUpProgression: () => record("progression"),
      assistPassiveAllocation: () => record("passives"),
    },
    combat: {
      isAutoRulesEnabled: () => rules, setAutoRules: value => { rules = value; },
      fightBoss(target) {
        assert.equal(target.id, miller.id);
        record("Miller");
        boss = false;
        return { confirmedKilled: true, defeated: true, reason: "boss_defeated" };
      },
    },
    loot: {
      findGroundItems: empty,
      pickupNearby() { record("loot"); return { picked: 0 }; },
    },
    input: { tap: key => record("key:" + key) },
    nav: {
      clearHighlight: noop,
      exploreNext() { record("explore"); return { moved: false }; },
      moveTo() { record("move"); return { arrived: false }; },
      interact(query) {
        const target = entities(query)[0];
        assert.ok(target, "Unknown interact target " + JSON.stringify(query));
        record("interact:" + target.shortName);
        // NPC 点击成功，但无对话、掉落、怪物或实体变化。
        if (target === tutorial) return { ok: true, reason: "clicked" };
        assert.ok(target === town || target === wilderness);
        area = target === town ? "G1_town" : "G1_2";
        return { ok: true, zoneChanged: true };
      },
    },
  };
  campaign.runInNewContext(host, { timeout: 2000 });
  if (stop || run?.stopAtFirstTown) {
    assert.equal(rules, priorRules, "应恢复进入脚本前的自动规则设置");
  }
  assert.deepEqual(writes.filter(([key]) => key.endsWith("act1_completed")), []);
  return { area, actions, writes, state };
}

function assertStoppedInTown(result) {
  assert.equal(result.area, "G1_town", result.actions.join(", "));
  assert.deepEqual(result.actions.filter(a => a.startsWith("G1_town:")), []);
}

test("河岸只看到米勒和出口，先击杀再进城，进城后不再操作", () => {
  const result = play({ boss: true });
  assertStoppedInTown(result);
  assert.deepEqual(result.actions.filter(a => /Miller|interact:/.test(a)),
    ["G1_1:Miller", "G1_1:interact:ClearfellEncampment"]);
  assert.equal(result.state[millerKey], true);
});

test("击杀后在营地门旁重启，不把近处出口当成回退门", () => {
  const result = play({ gateDist: 9, saved: { [millerKey]: true } });
  assertStoppedInTown(result);
  assert.ok(result.actions.includes("G1_1:interact:ClearfellEncampment"));
});

test("已在营地启动时，优先停止，禁止成长、输入与出城", () => {
  assertStoppedInTown(play({ start: "G1_town", priorRules: false }));
});

test("旧终战标记不能提前结束河岸任务或写入整章完成", () => {
  const result = play({ boss: true, saved: {
    "act1:normal:a1_geonor_killed": true, "act1:normal:a1_geonor_turnin": true,
  } });
  assertStoppedInTown(result);
  assert.equal(result.state[millerKey], true);
});

test("未启用河岸停止条件时，全章路线仍可离开营地", () => {
  const result = play({ start: "G1_town", stop: false });
  assert.equal(result.area, "G1_2");
  assert.ok(result.actions.includes("G1_town:progression"));
  assert.ok(result.actions.includes("G1_town:interact:Clearfell"));
});

for (const blocker of [true, false]) {
  test(`NPC 点击无反馈且有旧完成标记，仍应有限重试（屏障${blocker ? "可见" : "不可见"}）`, () => {
    const result = play({ npc: true, blocker, gateDist: null, saved: { [oldNpcKey]: true } });
    const clicks = result.actions.filter(a => a === "G1_1:interact:TutorialNPCZombie");
    assert.ok(clicks.length >= 2 && clicks.length < 12, result.actions.join(", ") || "未尝试 NPC");
    assert.equal(result.area, "G1_1");
    assert.ok(!result.actions.includes("G1_1:key:I"), "无交互结果时不应假设已获得装备");
    assert.deepEqual(result.writes.filter(([key, value]) => key === oldNpcKey && value === true), []);
  });
}

test("已核验主手与右键时忽略残留引导物件，仅收起一次背包并进城停止", () => {
  const result = play({
    stop: false, run: { stopAtFirstTown: true, areaHash: hash, starterRmb: true, inventoryOpen: true },
    npc: true, blocker: true, boss: true,
  });
  assertStoppedInTown(result);
  assert.deepEqual(result.actions.filter(a => /key:|TutorialNPC/.test(a)), ["G1_1:key:I"]);
});

test("河岸实例已变化时，旧实例的装备核验不再生效，直接停止", () => {
  const result = play({
    stop: false, run: { stopAtFirstTown: true, areaHash: hash + 1, starterRmb: true, inventoryOpen: true },
    npc: true, blocker: true, boss: true,
  });
  assert.equal(result.area, "G1_1");
  assert.deepEqual(result.actions, []);
});
