#!/usr/bin/env node
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { z } from "zod";

const API = process.env.POE2RADAR_API || "http://localhost:7777";

async function api(path, method = "GET", body = null) {
  const opts = { method, headers: {} };
  if (body) {
    opts.headers["Content-Type"] = "application/json";
    opts.body = JSON.stringify(body);
  }
  const r = await fetch(`${API}${path}`, opts);
  return await r.json();
}

const server = new McpServer({
  name: "poe2radar",
  version: "1.0.0",
});

// ── Game State ──

server.tool("game_state", "Get current game state: area, HP, mana, entity counts", {}, async () => {
  const s = await api("/state");
  return { content: [{ type: "text", text: JSON.stringify(s, null, 2) }] };
});

// ── Entities ──

server.tool("get_entities",
  "List entities in the current zone. Filter by category, alive status, search text, radius from player",
  {
    category: z.string().optional().describe("Filter: Monster, Npc, Chest, Transition, Player, Other"),
    alive: z.boolean().optional().describe("Only alive entities"),
    search: z.string().optional().describe("Search metadata path"),
    radius: z.number().optional().describe("Max grid distance from player"),
    limit: z.number().optional().describe("Max results (default 100)"),
  },
  async ({ category, alive, search, radius, limit }) => {
    let q = `?limit=${limit || 100}`;
    if (category) q += `&category=${category}`;
    if (alive) q += `&alive=true`;
    if (radius) q += `&radius=${radius}`;
    let entities = await api(`/entities${q}`);
    if (search) entities = entities.filter(e => e.metadata.toLowerCase().includes(search.toLowerCase()));
    return { content: [{ type: "text", text: JSON.stringify(entities, null, 2) }] };
  }
);

// ── Landmarks ──

server.tool("get_landmarks", "List terrain landmarks in the current zone", {}, async () => {
  const lm = await api("/landmarks");
  return { content: [{ type: "text", text: JSON.stringify(lm, null, 2) }] };
});

// ── Watched Entities ──

server.tool("get_watched", "List all watched entity patterns with nicknames", {}, async () => {
  const w = await api("/api/watched");
  return { content: [{ type: "text", text: JSON.stringify(w, null, 2) }] };
});

server.tool("watch_entity",
  "Add an entity pattern to the watchlist with a custom nickname shown on the radar",
  {
    pattern: z.string().describe("Metadata path or substring to match"),
    label: z.string().describe("Nickname to display on the radar overlay"),
    color: z.string().optional().describe("Hex color like #ff5555"),
    size: z.number().optional().describe("Dot size on radar (default 7)"),
  },
  async ({ pattern, label, color, size }) => {
    await api("/api/watched", "POST", { pattern, label, color: color || "#ff5555", enabled: true, size: size || 7 });
    return { content: [{ type: "text", text: `Watching: ${pattern} as "${label}"` }] };
  }
);

server.tool("unwatch_entity",
  "Remove an entity pattern from the watchlist",
  { pattern: z.string().describe("The pattern to remove") },
  async ({ pattern }) => {
    await api(`/api/watched?pattern=${encodeURIComponent(pattern)}`, "DELETE");
    return { content: [{ type: "text", text: `Removed: ${pattern}` }] };
  }
);

// ── Settings ──

server.tool("get_settings", "Get all radar settings (visibility, sizes, colors, calibration, etc.)", {}, async () => {
  const s = await api("/api/settings");
  return { content: [{ type: "text", text: JSON.stringify(s, null, 2) }] };
});

server.tool("update_settings",
  "Update radar settings. Pass any subset of settings to change.",
  { settings: z.record(z.any()).describe("Key-value pairs to update, e.g. {showMinimap: true, minimapSize: 300}") },
  async ({ settings }) => {
    const result = await api("/api/settings", "POST", settings);
    return { content: [{ type: "text", text: JSON.stringify(result, null, 2) }] };
  }
);

// ── Pathing ──

server.tool("get_pathing", "Get pathing targets and which one is currently active", {}, async () => {
  const p = await api("/api/pathing");
  return { content: [{ type: "text", text: JSON.stringify(p, null, 2) }] };
});

server.tool("set_path_target",
  "Set what entity type to path toward on the radar",
  {
    pattern: z.string().describe("Entity metadata pattern to path to"),
    label: z.string().optional().describe("Display label"),
  },
  async ({ pattern, label }) => {
    await api("/api/pathing", "POST", { pattern, label: label || pattern, enabled: true });
    return { content: [{ type: "text", text: `Pathing to: ${pattern}` }] };
  }
);

// ── Auto-Skill Rules ──

server.tool("get_rules", "Get auto-skill rules configuration", {}, async () => {
  const r = await api("/api/rules");
  return { content: [{ type: "text", text: JSON.stringify(r, null, 2) }] };
});

server.tool("add_rule",
  "Add an auto-skill rule: if conditions met, press key",
  {
    name: z.string().describe("Rule name"),
    key: z.string().describe("Key to press: Q, W, E, R, 1, 2, 3, etc."),
    cooldown: z.number().optional().describe("Seconds between presses (default 2)"),
    hpBelow: z.number().optional().describe("Trigger when HP below this %"),
    manaBelow: z.number().optional().describe("Trigger when mana below this %"),
    enemiesNearby: z.number().optional().describe("Trigger when this many enemies nearby"),
  },
  async ({ name, key, cooldown, hpBelow, manaBelow, enemiesNearby }) => {
    const vk = key.length === 1 ? key.toUpperCase().charCodeAt(0) : 0x51;
    await api("/api/rules", "POST", {
      name, key: vk, enabled: true,
      cooldownSec: cooldown || 2,
      hpBelow: hpBelow || null,
      manaBelow: manaBelow || null,
      enemiesNearby: enemiesNearby || null,
    });
    return { content: [{ type: "text", text: `Rule added: ${name} (key ${key})` }] };
  }
);

// ── Entity Database ──

server.tool("search_database",
  "Search the GGPK entity database (6692 entities) by keyword",
  { query: z.string().describe("Search term, e.g. 'Waypoint', 'Zombie', 'Chest'") },
  async ({ query }) => {
    const db = await api("/api/database");
    const q = query.toLowerCase();
    const results = db.filter(p => p.toLowerCase().includes(q)).slice(0, 50);
    return { content: [{ type: "text", text: `${results.length} matches:\n${results.join("\n")}` }] };
  }
);

// ── Script Mode ──

server.tool("list_scripts", "List all saved JavaScript automation/campaign scripts and current runner status", {}, async () => {
  const res = await api("/api/scripts");
  return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
});

server.tool("get_script",
  "Read the source code of a saved script",
  { name: z.string().describe("Script filename, e.g. 01_campaign_auto.js") },
  async ({ name }) => {
    const res = await api(`/api/scripts/file?name=${encodeURIComponent(name)}`);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("save_script",
  "Create or update a JavaScript automation/campaign script",
  {
    name: z.string().describe("Script filename, e.g. act1_quest.js"),
    code: z.string().describe("JavaScript code using game/player/world/nav/combat/input/script APIs"),
  },
  async ({ name, code }) => {
    const res = await api("/api/scripts/file", "POST", { name, code });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("run_script",
  "Run a saved script or inline JavaScript code (supports dryRun=true for safe testing without sending real OS input)",
  {
    name: z.string().optional().describe("Saved script name to run"),
    code: z.string().optional().describe("Inline JS code to execute directly"),
    dryRun: z.boolean().optional().describe("If true, simulates input calls safely without clicking/typing"),
  },
  async ({ name, code, dryRun }) => {
    const res = await api("/api/scripts/run", "POST", { name, code, dryRun: !!dryRun });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("stop_script", "Stop the currently running script and release all held keys/buttons", {}, async () => {
  const res = await api("/api/scripts/stop", "POST");
  return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
});

server.tool("script_status", "Get live status, current step, elapsed time, errors, and logs of the script engine", {}, async () => {
  const res = await api("/api/scripts/status");
  return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
});

server.tool("validate_script",
  "Validate JavaScript script syntax before saving or running",
  {
    code: z.string().describe("JavaScript source code to syntax-check"),
  },
  async ({ code }) => {
    const res = await api("/api/scripts/validate", "POST", { code });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("eval_expression",
  "Evaluate a JavaScript expression in the live script runtime REPL",
  {
    expression: z.string().describe("JavaScript expression to evaluate"),
    allowInput: z.boolean().optional().describe("Allow real OS input during evaluation (default false)"),
  },
  async ({ expression, allowInput }) => {
    const res = await api("/api/scripts/eval", "POST", { expression, allowInput: !!allowInput });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("set_breakpoints",
  "Set 1-based line breakpoints for the script debugger (pass [] to clear)",
  {
    breakpoints: z.array(z.number().int().positive()).describe("1-based line numbers to pause execution on"),
  },
  async ({ breakpoints }) => {
    const res = await api("/api/scripts/debug/breakpoints", "POST", { breakpoints });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("debug_control",
  "Control the script debugger: pause, continue, step-over, step-into, or step-out",
  {
    action: z.enum(["pause", "continue", "step-over", "step-into", "step-out"]).describe("Debugger control command"),
  },
  async ({ action }) => {
    const res = await api(`/api/scripts/debug/${action}`, "POST");
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("script_sessions", "Get recent script execution session history and last dry-run actions", {}, async () => {
  const res = await api("/api/scripts/sessions");
  return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
});

// ── Strategy Runner ──

server.tool("strategy_status", "Get current strategy runner status, active state, and execution metrics", {}, async () => {
  const res = await api("/api/strategy/status");
  return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
});

server.tool("strategy_traces",
  "Get recent strategy runner decision traces",
  {
    limit: z.number().int().positive().optional().describe("Maximum number of trace entries to return"),
  },
  async ({ limit }) => {
    const q = limit !== undefined ? `?limit=${encodeURIComponent(limit)}` : "";
    const res = await api(`/api/strategy/traces${q}`);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

// ── Offline Simulation ──

server.tool("run_offline_simulation",
  "Run an offline simulation scenario against a saved script or inline JavaScript code",
  {
    scenario: z.string().describe("Simulation scenario name or identifier"),
    scriptName: z.string().optional().describe("Saved script name to run in the simulation"),
    code: z.string().optional().describe("Inline JavaScript code to run in the simulation"),
    maxTicks: z.number().int().positive().optional().describe("Maximum simulation ticks to execute"),
  },
  async ({ scenario, scriptName, code, maxTicks }) => {
    const body = { scenario };
    if (scriptName !== undefined) body.scriptName = scriptName;
    if (code !== undefined) body.code = code;
    if (maxTicks !== undefined) body.maxTicks = maxTicks;
    const res = await api("/api/sim/run", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

// ── Local Build Advisor ──

server.tool("build_list_profiles",
  "List all available local POE2 build profiles with stage, gem, and passive node counts",
  {},
  async () => {
    const res = await api("/api/build/profiles");
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("build_get_profile",
  "Get the full local BuildProfile definition (gems, stages, scaling rules, passive tree) by profile ID",
  {
    profileId: z.string().describe("Build profile ID, e.g. deadeye_leveling"),
  },
  async ({ profileId }) => {
    const res = await api(`/api/build/profile?id=${encodeURIComponent(profileId)}`);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("build_evaluate",
  "Evaluate a CharacterState against a local build profile and produce a BuildAdjustmentPlan with diff and recommendations",
  {
    profileId: z.string().describe("Build profile ID, e.g. deadeye_leveling"),
    character: z.record(z.any()).describe("CharacterState JSON object to evaluate"),
    previousPlan: z.record(z.any()).optional().describe("Optional previous BuildAdjustmentPlan JSON for computing change diffs"),
  },
  async ({ profileId, character, previousPlan }) => {
    const body = { profileId, character };
    if (previousPlan !== undefined) body.previousPlan = previousPlan;
    const res = await api("/api/build/evaluate", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("build_simulate_passive",
  "Simulate adding/removing passive or ascendancy nodes with connectivity, gold cost, and requirement checks",
  {
    profileId: z.string().describe("Build profile ID, e.g. deadeye_leveling"),
    character: z.record(z.any()).describe("CharacterState JSON object"),
    addNodeIds: z.array(z.string()).describe("Passive node IDs to allocate"),
    removeNodeIds: z.array(z.string()).describe("Passive node IDs to remove/respec"),
    attributeChoiceOverrides: z.record(z.string()).optional().describe("Optional map of attribute choice node ID to Strength, Dexterity, or Intelligence"),
    ignoreGoldCost: z.boolean().optional().describe("If true, ignore gold cost validation during respec simulation"),
  },
  async ({ profileId, character, addNodeIds, removeNodeIds, attributeChoiceOverrides, ignoreGoldCost }) => {
    const request = {
      addNodeIds: addNodeIds ?? [],
      removeNodeIds: removeNodeIds ?? [],
      attributeChoiceOverrides: attributeChoiceOverrides ?? {},
      ignoreGoldCost: !!ignoreGoldCost,
    };
    const res = await api("/api/build/passive/simulate", "POST", { profileId, character, request });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("build_compare_equipment",
  "Compare a candidate EquipmentItem against the currently equipped item in the same slot (DPS, EHP, resistances, requirements)",
  {
    profileId: z.string().describe("Build profile ID, e.g. deadeye_leveling"),
    character: z.record(z.any()).describe("CharacterState JSON object"),
    candidate: z.record(z.any()).describe("Candidate EquipmentItem JSON object to compare"),
  },
  async ({ profileId, character, candidate }) => {
    const res = await api("/api/build/equipment/compare", "POST", { profileId, character, candidate });
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("build_import_character",
  "Import a CharacterState or legacy deadeye-plan.json string and immediately evaluate a BuildAdjustmentPlan",
  {
    json: z.string().describe("Raw CharacterState JSON or legacy deadeye-plan.json string"),
    profileId: z.string().optional().describe("Optional build profile ID override (defaults to character profileId or deadeye_leveling)"),
  },
  async ({ json, profileId }) => {
    const body = { json };
    if (profileId !== undefined) body.profileId = profileId;
    const res = await api("/api/build/import", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

// ── Offline Passive Skill Tree Simulator ──

server.tool("tree_versions",
  "List all available offline PoE2 passive skill tree versions and the default version",
  {},
  async () => {
    const res = await api("/api/tree/versions");
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("tree_preset",
  "Load an offline passive skill tree build preset (default: deadeye_leveling) with its evaluated stat report",
  {
    id: z.string().optional().describe("Preset ID (default: deadeye_leveling)"),
    version: z.string().optional().describe("Optional passive tree version override"),
  },
  async ({ id, version }) => {
    const params = new URLSearchParams();
    if (id !== undefined) params.set("id", id);
    if (version !== undefined) params.set("version", version);
    const qs = params.toString() ? `?${params.toString()}` : "";
    const res = await api(`/api/tree/preset${qs}`);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("tree_evaluate",
  "Evaluate an offline TreeBuildSnapshot for connectivity, point usage, aggregated stats across Main/WeaponSet1/WeaponSet2, and unimplemented mechanics",
  {
    build: z.record(z.any()).describe("TreeBuildSnapshot JSON object to evaluate"),
    version: z.string().optional().describe("Optional passive tree version override"),
  },
  async ({ build, version }) => {
    const body = { build };
    if (version !== undefined) body.version = version;
    const res = await api("/api/tree/evaluate", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("tree_compare",
  "Compare two offline TreeBuildSnapshot builds (point usage, added/removed nodes per layer, attribute choice diffs, and stat deltas)",
  {
    buildA: z.record(z.any()).describe("Baseline TreeBuildSnapshot JSON object"),
    buildB: z.record(z.any()).describe("Candidate TreeBuildSnapshot JSON object"),
    version: z.string().optional().describe("Optional passive tree version override"),
  },
  async ({ buildA, buildB, version }) => {
    const body = { buildA, buildB };
    if (version !== undefined) body.version = version;
    const res = await api("/api/tree/compare", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("tree_plan_candidates",
  "Plan shortest paths and combined greedy allocation order for a list of candidate passive node IDs from a TreeBuildSnapshot",
  {
    build: z.record(z.any()).describe("Starting TreeBuildSnapshot JSON object"),
    candidateNodeIds: z.array(z.string()).describe("Candidate passive/ascendancy node IDs to plan paths to"),
    version: z.string().optional().describe("Optional passive tree version override"),
  },
  async ({ build, candidateNodeIds, version }) => {
    const body = { build, candidateNodeIds };
    if (version !== undefined) body.version = version;
    const res = await api("/api/tree/plan", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

server.tool("tree_simulate_path",
  "Preview the shortest connected path and point cost to allocate a target passive node on Main, WeaponSet1, or WeaponSet2",
  {
    build: z.record(z.any()).describe("Current TreeBuildSnapshot JSON object"),
    targetNodeId: z.string().describe("Target passive or ascendancy node ID"),
    layer: z.enum(["Main", "WeaponSet1", "WeaponSet2"]).optional().describe("Allocation layer (default: Main)"),
    version: z.string().optional().describe("Optional passive tree version override"),
  },
  async ({ build, targetNodeId, layer, version }) => {
    const body = { build, targetNodeId };
    if (layer !== undefined) body.layer = layer;
    if (version !== undefined) body.version = version;
    const res = await api("/api/tree/path", "POST", body);
    return { content: [{ type: "text", text: JSON.stringify(res, null, 2) }] };
  }
);

const transport = new StdioServerTransport();
await server.connect(transport);
