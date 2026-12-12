#!/usr/bin/env node
// Black-box test for NPC <-> player combat (kern/Simulation/Kampf.cs, reducer Angreifen in spacetimedb/Reducer/Spieler.cs):
//   1-3. a Wolf is placed next to an *online* player; the player attacks it once (Angreifen),
//        the wolf marks the player as its enemy (alarm) and fights back every NPC tick until
//        the player dies and respawns. Neither Hase nor Wolf attacks players on its own
//        (GreiftSpielerAn = false), so the alarm is the only way an NPC hurts a player.
//
// NPCs only perceive online players (Player.Online, cleared by ClientDisconnected). Every
// `spacetime call` is its own short-lived connection, so a CLI-registered player is offline
// again immediately - the player therefore needs a real, open SDK connection (this script, same
// pattern as test_relogin.mjs). The editor steps (editor_login, npc_erstellen, cleanup) go
// through the CLI with a throwaway identity.
//
// Usage: node scripts/test_npc_kampf.mjs [ws://host:port] [editor-hash]
//   default server: ws://localhost:3000 (the local dev instance), never maincloud
//   editor-hash:    sha256-hex of the editor password, default: contents of ./editorpasswort

import { createHash } from "node:crypto";
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

const __dirname = dirname(fileURLToPath(import.meta.url));
const sdkPath = join(__dirname, "..", "web_client", "node_modules", "spacetimedb", "dist", "index.mjs");
const {
  DbConnectionImpl, DbConnectionBuilder, SubscriptionBuilderImpl, t, table, schema, reducerSchema,
  reducers: reducersHelper, procedures: proceduresHelper,
} = await import(sdkPath);

const WS_URI = process.argv[2] ?? "ws://localhost:3000";
const HTTP_URI = WS_URI.replace(/^ws/, "http");
const EDITOR_HASH = (process.argv[3] ?? readFileSync(join(__dirname, "..", "editorpasswort"), "utf8")).trim();
const DB = "xianxia";

// Must match Player's field order in spacetimedb/Tabellen/Spieler.cs exactly (rows decode positionally).
const PlayerRow = t.row({
  playerId: t.u64().primaryKey().name("player_id"),
  mapId: t.u32().name("map_id"),
  name: t.string(),
  qi: t.u64(),
  qiMaximum: t.u64().name("qi_maximum"),
  stufe: t.u8(),
  posX: t.f32().name("pos_x"),
  posY: t.f32().name("pos_y"),
  hp: t.u16(),
  hpMaximum: t.u16().name("hp_maximum"),
  tode: t.u32(),
  online: t.bool(),
  begabung: t.u8(),
});
const tablesSchema = schema({ player: table({ name: "player" }, PlayerRow) });
const reducersSchema = reducersHelper(
  reducerSchema("register", { name: t.string(), passwordHash: t.string() }),
  reducerSchema("angreifen", { npcId: t.u64() }),
);
const REMOTE_MODULE = {
  versionInfo: { cliVersion: "2.7.0" },
  tables: tablesSchema.schemaType.tables,
  reducers: reducersSchema.reducersType.reducers,
  ...proceduresHelper(),
};
class DbConnection extends DbConnectionImpl {
  static builder() {
    return new DbConnectionBuilder(REMOTE_MODULE, (config) => new DbConnection(config));
  }
  subscriptionBuilder() {
    return new SubscriptionBuilderImpl(this);
  }
}

let pass = 0, fail = 0;
const ok = (m) => { pass++; console.log(`  OK: ${m}`); };
const bad = (m) => { fail++; console.error(`  FAIL: ${m}`); };
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// CLI with a throwaway identity, so the editor session never touches the user's default one.
const cliHome = mkdtempSync(join(tmpdir(), "npc-kampf-"));
const cli = (...args) =>
  execFileSync("spacetime", [...args], { env: { ...process.env, XDG_CONFIG_HOME: cliHome }, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] });
const call = (...args) => cli("call", "-s", HTTP_URI, "-y", DB, ...args);
const sql = (query) => JSON.parse(cli("sql", "-s", HTTP_URI, DB, "--format", "json", query))[0].rows;

const conn = await new Promise((resolve, reject) => {
  const c = DbConnection.builder().withUri(WS_URI).withDatabaseName(DB)
    .onConnect(() => resolve(c)).onConnectError((_ctx, err) => reject(err)).build();
});
await new Promise((resolve, reject) => {
  conn.subscriptionBuilder().onApplied(() => resolve())
    .onError((ctx) => reject(new Error(JSON.stringify(ctx.event)))).subscribe(["SELECT * FROM player"]);
});
const me = (name) => [...conn.db.player.iter()].find((r) => r.name === name);

let npcId = null, playerId = null;
try {
  const name = `kampftest_${Date.now()}`;
  console.log(`=== 1. '${name}' registers over an open connection ===`);
  await conn.reducers.register({ name, passwordHash: createHash("sha256").update("x").digest("hex") });
  let row = me(name);
  if (!row) throw new Error("register did not create a player row");
  playerId = row.playerId;
  row.online ? ok(`online with ${row.hp}/${row.hpMaximum} HP`) : bad("player is not online after register");

  console.log("=== 2. Wolf next to the player, the player attacks it ===");
  call("editor_login", JSON.stringify(EDITOR_HASH));
  const px = Math.floor(row.posX), py = Math.floor(row.posY);
  let spot = null;
  for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1], [1, 1], [-1, -1], [1, -1], [-1, 1]]) {
    const b = sql(`SELECT boden FROM world_tile WHERE map_id = ${row.mapId} AND x = ${px + dx} AND y = ${py + dy}`)[0]?.[0];
    if (b !== undefined && b !== 0 && b !== 4) { spot = [px + dx, py + dy]; break; }
  }
  if (!spot) throw new Error("no walkable tile next to the player");
  call("npc_erstellen", String(row.mapId), "1", String(spot[0]), String(spot[1])); // NpcArt.Wolf
  npcId = sql(`SELECT npc_id FROM npc WHERE map_id = ${row.mapId} AND art = 1 AND pos_x = ${spot[0]} AND pos_y = ${spot[1]}`)[0]?.[0] ?? null;
  if (npcId === null) throw new Error("npc_erstellen failed (wrong editor hash?)");
  ok(`Wolf #${npcId} at (${spot[0]}, ${spot[1]})`);
  const wolfHp = () => sql(`SELECT hp FROM npc WHERE npc_id = ${npcId}`)[0]?.[0];
  const hpVorher = wolfHp();
  await conn.reducers.angreifen({ npcId: BigInt(npcId) });
  const hpNachher = wolfHp();
  hpNachher < hpVorher ? ok(`wolf HP ${hpVorher} -> ${hpNachher}`) : bad(`attack did no damage (${hpVorher} -> ${hpNachher})`);

  console.log("=== 3. the wolf fights back: HP drop, then death + respawn ===");
  const hp0 = row.hp;
  await sleep(3000);
  row = me(name);
  row.hp < hp0 || row.tode > 0 ? ok(`HP ${hp0} -> ${row.hp}`) : bad(`HP unchanged (${hp0} -> ${row.hp})`);
  const deadline = Date.now() + 15000;
  while (me(name).tode === 0 && Date.now() < deadline) await sleep(500);
  row = me(name);
  row.tode > 0 ? ok(`died and respawned (tode=${row.tode}, hp=${row.hp}/${row.hpMaximum})`) : bad("player never died");
} catch (e) {
  bad(String(e.message ?? e));
} finally {
  if (npcId !== null) try { call("npc_loeschen", String(npcId)); } catch {}
  if (playerId !== null) try { call("spieler_loeschen", String(playerId)); } catch {}
  conn.disconnect();
  rmSync(cliHome, { recursive: true, force: true });
}
console.log(`\n=== Summary: ${pass} passed, ${fail} failed ===`);
process.exit(fail === 0 ? 0 : 1);
