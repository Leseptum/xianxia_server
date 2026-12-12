#!/usr/bin/env node
// Regression test for the relogin bug found & fixed in the server (now spacetimedb/Reducer/Spieler.cs)
// (see CLAUDE.md / the PlayerSession table): before that fix, logging in as
// an existing player from a *different* connection/Identity (a new browser
// tab, a cleared session, a different device - exactly what this script
// simulates with two separate DbConnections) would report success, but every
// subsequent action reducer (update_position/qi_sammeln/durchbruch) silently
// no-op'd, because they resolved the acting player from the raw connecting
// Identity's hash rather than from whichever account Login actually
// authenticated. That's not expressible via `spacetime call` (the CLI has no
// way to reuse a specific non-default identity across calls - see
// scripts/smoketest.sh's header comment) so it needs a real second WebSocket
// connection/Identity, i.e. this script.
//
// Usage: node scripts/test_relogin.mjs [ws://host:port]
// Defaults to the local dev instance (ws://localhost:3000) - this is a
// dev-iteration regression check, not something to run against maincloud.

import { createHash } from "node:crypto";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

const __dirname = dirname(fileURLToPath(import.meta.url));
const sdkPath = join(__dirname, "..", "web_client", "node_modules", "spacetimedb", "dist", "index.mjs");

const {
  DbConnectionImpl,
  DbConnectionBuilder,
  SubscriptionBuilderImpl,
  t,
  table,
  schema,
  reducerSchema,
  reducers: reducersHelper,
  procedures: proceduresHelper,
} = await import(sdkPath);

function sha256Hex(text) {
  return createHash("sha256").update(text, "utf8").digest("hex");
}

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
const LoginAttemptRow = t.row({
  playerId: t.u64().primaryKey().name("player_id"),
  success: t.bool(),
});

// Must match WorldTile's field order in spacetimedb/Tabellen/Welt.cs exactly (rows decode positionally).
const WorldTileRow = t.row({
  tileId: t.u64().primaryKey().name("tile_id"),
  mapId: t.u32().name("map_id"),
  x: t.i16(),
  y: t.i16(),
  biomTyp: t.u8().name("biom_typ"),
  boden: t.u8(),
  noiseWert: t.f32().name("noise_wert"),
  kraeuterMenge: t.u8().name("kraeuter_menge"),
  spiritStones: t.u8().name("spirit_stones"),
  holz: t.u8(),
  erz: t.u8(),
});

const tablesSchema = schema({
  player: table({ name: "player" }, PlayerRow),
  loginAttempt: table({ name: "login_attempt" }, LoginAttemptRow),
  worldTile: table({ name: "world_tile" }, WorldTileRow),
});
const reducersSchema = reducersHelper(
  reducerSchema("register", { name: t.string(), passwordHash: t.string() }),
  reducerSchema("login", { name: t.string(), passwordHash: t.string() }),
  reducerSchema("qi_sammeln", {}),
  reducerSchema("durchbruch", {}),
  reducerSchema("update_position", { x: t.f32(), y: t.f32() }),
);
const proceduresSchema = proceduresHelper();
const REMOTE_MODULE = {
  versionInfo: { cliVersion: "2.7.0" },
  tables: tablesSchema.schemaType.tables,
  reducers: reducersSchema.reducersType.reducers,
  ...proceduresSchema,
};

class DbConnection extends DbConnectionImpl {
  static builder() {
    return new DbConnectionBuilder(REMOTE_MODULE, (config) => new DbConnection(config));
  }
  subscriptionBuilder() {
    return new SubscriptionBuilderImpl(this);
  }
}

let pass = 0;
let fail = 0;
function ok(msg) {
  pass++;
  console.log(`  OK: ${msg}`);
}
function bad(msg) {
  fail++;
  console.error(`  FAIL: ${msg}`);
}
function assertEqual(actual, expected, msg) {
  if (actual === expected) ok(`${msg} (${actual})`);
  else bad(`${msg}: expected ${expected}, got ${actual}`);
}

async function openConnection() {
  let conn;
  await new Promise((resolve, reject) => {
    conn = DbConnection.builder()
      .withUri(process.argv[2] ?? "ws://localhost:3000")
      .withDatabaseName("xianxia")
      // No withToken(): every call gets a brand-new Identity, simulating a
      // fresh browser tab / cleared sessionStorage / a different device.
      .onConnect(() => resolve())
      .onConnectError((_ctx, err) => reject(err))
      .build();
  });
  await new Promise((resolve, reject) => {
    conn
      .subscriptionBuilder()
      .onApplied(() => resolve())
      .onError((ctx) => reject(new Error(`subscription error: ${JSON.stringify(ctx.event)}`)))
      .subscribe(["SELECT * FROM player", "SELECT * FROM login_attempt"]);
  });
  return conn;
}

// Mirrors IstBegehbar in spacetimedb/Modul.cs: missing tile = walkable, Boden Wasser(0)/Fels(4) = blocked.
const WASSER = 0;
const FELS = 4;
function isWalkable(conn, x, y) {
  for (const tile of conn.db.worldTile.iter()) {
    if (tile.x === x && tile.y === y) return tile.boden !== WASSER && tile.boden !== FELS;
  }
  return true;
}

// Subscribes just the 3x3 block of world_tile around (x, y) on mapId - enough to
// check spawn + neighbors without pulling all 65536 tiles of the map.
async function subscribeTilesAround(conn, mapId, x, y) {
  await new Promise((resolve, reject) => {
    conn
      .subscriptionBuilder()
      .onApplied(() => resolve())
      .onError((ctx) => reject(new Error(`subscription error: ${JSON.stringify(ctx.event)}`)))
      .subscribe([
        `SELECT * FROM world_tile WHERE map_id = ${mapId} AND x >= ${x - 1} AND x <= ${x + 1} AND y >= ${y - 1} AND y <= ${y + 1}`,
      ]);
  });
}

function findPlayer(conn, name) {
  for (const row of conn.db.player.iter()) if (row.name === name) return row;
  return undefined;
}

function findLoginAttempt(conn, playerId) {
  for (const row of conn.db.loginAttempt.iter()) if (row.playerId === playerId) return row;
  return undefined;
}

const name = `relogin_test_${Date.now()}`;
const password = "testpass123";
const passwordHash = sha256Hex(password);

console.log(`=== 1. Connection A registers '${name}' and collects Qi ===`);
const connA = await openConnection();
await connA.reducers.register({ name, passwordHash });
let rowA = findPlayer(connA, name);
if (!rowA) {
  bad("register did not create a player row - aborting");
  process.exit(1);
}
ok(`registered, playerId=${rowA.playerId}, qi=${rowA.qi}`);

// Menge pro qi_sammeln wie QiSammeln in spacetimedb/Reducer/Spieler.cs: max(1, round(QI_PRO_SAMMELN 10 · Begabung/50)) auf Stufe 0.
// Begabung/5 hat nie einen Rest von genau 0,5, also rundet JS wie C# (Math.Round, ToEven).
const menge = BigInt(Math.max(1, Math.round((10 * rowA.begabung) / 50)));
await connA.reducers.qiSammeln({});
rowA = findPlayer(connA, name);
assertEqual(rowA.qi, menge, `qi_sammeln on the registering connection increments qi by ${menge} (begabung ${rowA.begabung})`);

console.log(`\n=== 2. Connection B (fresh identity) logs in as '${name}' - the relogin ===`);
const connB = await openConnection();
await connB.reducers.login({ name, passwordHash });
const rowB = findPlayer(connB, name);
if (!rowB) {
  bad("connection B cannot see the player row after login - aborting");
  process.exit(1);
}
const attempt = findLoginAttempt(connB, rowB.playerId);
if (attempt?.success) ok("login_attempt.success is true for connection B");
else bad(`login_attempt.success expected true, got ${attempt?.success}`);
assertEqual(rowB.playerId, rowA.playerId, "connection B sees the same playerId as A");
assertEqual(rowB.qi, menge, `connection B sees A's qi=${menge} (state is shared, only the acting identity differs)`);

console.log("\n=== 3. Connection B acts on the account it just logged into (the actual bug) ===");
await connB.reducers.qiSammeln({});
await new Promise((r) => setTimeout(r, 200));
let rowB2 = findPlayer(connB, name);
assertEqual(rowB2.qi, 2n * menge, "qi_sammeln on connection B (post-relogin) actually increments qi");

const spawnX = Math.floor(rowB2.posX);
const spawnY = Math.floor(rowB2.posY);
await subscribeTilesAround(connB, rowB2.mapId, spawnX, spawnY);
if (isWalkable(connB, spawnX, spawnY)) ok(`spawn tile (${spawnX}, ${spawnY}) is walkable`);
else bad(`spawn tile (${spawnX}, ${spawnY}) is water/mountain`);

const target = [[1, 0], [-1, 0], [0, 1], [0, -1]]
  .map(([dx, dy]) => [spawnX + dx, spawnY + dy])
  .find(([x, y]) => isWalkable(connB, x, y));
if (!target) {
  bad(`no walkable neighbor of spawn (${spawnX}, ${spawnY}) to test movement against`);
} else {
  const [tx, ty] = target;
  await connB.reducers.updatePosition({ x: tx, y: ty });
  await new Promise((r) => setTimeout(r, 200));
  rowB2 = findPlayer(connB, name);
  if (rowB2.posX === tx && rowB2.posY === ty) ok(`update_position on connection B moved the player to (${tx}, ${ty})`);
  else bad(`update_position on connection B: expected (${tx}, ${ty}), got (${rowB2.posX}, ${rowB2.posY})`);
}

console.log("\n=== 4. durchbruch on connection B (drain qi to max, retry until success) ===");
const stufeBefore = rowB2.stufe;
let success = false;
for (let i = 0; i < 40 && !success; i++) {
  while (rowB2.qi < rowB2.qiMaximum) {
    await connB.reducers.qiSammeln({});
    rowB2 = findPlayer(connB, name);
  }
  await connB.reducers.durchbruch({});
  await new Promise((r) => setTimeout(r, 50));
  rowB2 = findPlayer(connB, name);
  if (rowB2.stufe > stufeBefore) success = true;
}
if (success) ok(`durchbruch on connection B succeeded: stufe ${stufeBefore} -> ${rowB2.stufe}`);
else bad(`durchbruch on connection B never succeeded after 40 retries (extraordinarily unlikely, or a real bug)`);

console.log(`\n=== Summary: ${pass} passed, ${fail} failed ===`);
process.exit(fail === 0 ? 0 : 1);
