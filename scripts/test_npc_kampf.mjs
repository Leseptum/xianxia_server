#!/usr/bin/env node
// Black-box test for NPC -> player interaction (spacetimedb/Npcs.cs, Sippen.cs):
//   1-3. a Raeuber placed next to an *online* player attacks it every NPC tick until the
//        player dies and respawns;
//   4.   if the map already has a settlement: the player is moved next to it (editor),
//        collects Qi and donates it -> a positive Ruf row for that Sippe appears.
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

// Must match Player's field order in Lib.cs exactly (rows decode positionally).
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
});
const RufRow = t.row({
  rufId: t.u64().primaryKey().name("ruf_id"),
  playerId: t.u64().name("player_id"),
  sippeId: t.u64().name("sippe_id"),
  wert: t.i32(),
});
const tablesSchema = schema({ player: table({ name: "player" }, PlayerRow), ruf: table({ name: "ruf" }, RufRow) });
const reducersSchema = reducersHelper(
  reducerSchema("register", { name: t.string(), passwordHash: t.string() }),
  reducerSchema("qi_sammeln", {}),
  reducerSchema("qi_spenden", { siedlungId: t.u64(), menge: t.u64() }),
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
    .onError((ctx) => reject(new Error(JSON.stringify(ctx.event)))).subscribe(["SELECT * FROM player", "SELECT * FROM ruf"]);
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

  console.log("=== 2. Raeuber next to the player ===");
  call("editor_login", JSON.stringify(EDITOR_HASH));
  const px = Math.floor(row.posX), py = Math.floor(row.posY);
  let spot = null;
  for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1], [1, 1], [-1, -1], [1, -1], [-1, 1]]) {
    const b = sql(`SELECT biom_typ FROM world_tile WHERE map_id = ${row.mapId} AND x = ${px + dx} AND y = ${py + dy}`)[0]?.[0];
    if (b !== undefined && b !== 0 && b !== 4) { spot = [px + dx, py + dy]; break; }
  }
  if (!spot) throw new Error("no walkable tile next to the player");
  call("npc_erstellen", String(row.mapId), "1", "5", String(spot[0]), String(spot[1])); // Menschen / Raeuber
  npcId = sql(`SELECT npc_id FROM npc WHERE map_id = ${row.mapId} AND art = 5 AND pos_x = ${spot[0]} AND pos_y = ${spot[1]}`)[0]?.[0] ?? null;
  npcId !== null ? ok(`Raeuber #${npcId} at (${spot[0]}, ${spot[1]})`) : bad("npc_erstellen failed (wrong editor hash?)");

  console.log("=== 3. HP drop, then death + respawn ===");
  const hp0 = row.hp;
  await sleep(3000);
  row = me(name);
  row.hp < hp0 || row.tode > 0 ? ok(`HP ${hp0} -> ${row.hp}`) : bad(`HP unchanged (${hp0} -> ${row.hp})`);
  const deadline = Date.now() + 15000;
  while (me(name).tode === 0 && Date.now() < deadline) await sleep(500);
  row = me(name);
  row.tode > 0 ? ok(`died and respawned (tode=${row.tode}, hp=${row.hp}/${row.hpMaximum})`) : bad("player never died");
  call("npc_loeschen", String(npcId));
  npcId = null;

  console.log("=== 4. Qi donation at a settlement raises the Ruf ===");
  const siedlung = sql(`SELECT siedlung_id, sippe_id, zentrum_x, zentrum_y FROM siedlung WHERE map_id = ${row.mapId}`)[0];
  if (!siedlung) {
    console.log("  SKIP: no settlement on this map yet (founding takes a while after a fresh publish)");
  } else {
    const [siedlungId, sippeId, zx, zy] = siedlung;
    call("spieler_verschieben", String(playerId), `${zx}.0`, `${zy}.0`);
    for (let n = 0; n < 2; n++) await conn.reducers.qiSammeln({});
    await conn.reducers.qiSpenden({ siedlungId: BigInt(siedlungId), menge: 10n });
    const ruf = [...conn.db.ruf.iter()].find((r) => r.playerId === playerId && r.sippeId === BigInt(sippeId));
    ruf && ruf.wert > 0 ? ok(`Ruf with Sippe #${sippeId} is now ${ruf.wert}`) : bad(`no positive Ruf after donating (${ruf?.wert})`);
  }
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
