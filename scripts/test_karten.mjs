#!/usr/bin/env node
// Black-box test for map creation/deletion (spacetimedb/Reducer/Karten.cs KarteSpeichern/KarteLoeschen):
//   1. a map generated with web_client/src/kartengenerator.ts (as the editor preview does) is
//      sent as bytes over an SDK connection (~320 KB reducer argument);
//   2. world_meta carries the parameters, every world_tile matches the sent bytes, no NPCs (maps start empty);
//   3. invalid data (wrong length, unknown biome) and deleting the standard map are rejected;
//   4. KarteLoeschen removes the map with its tiles and NPCs (an editor-placed hare group) and moves its players to the
//      standard map (player registered via the CLI while the new map was standard).
//
// KarteSpeichern needs the editor session on the *same* connection that sends the bytes (the CLI
// can't send them: one argument may be at most 128 KB), so editor_login goes over the SDK too.
// SQL checks go through the CLI with a throwaway identity.
//
// Usage: node scripts/test_karten.mjs [ws://host:port] [editor-hash] [db]
//   default server: ws://localhost:3000 (the local dev instance), never maincloud
//   editor-hash:    sha256-hex of the editor password, default: contents of ./editorpasswort
//   db:             default xianxia
// Needs Node >= 22.18 (loads the .ts generator directly).

import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

const __dirname = dirname(fileURLToPath(import.meta.url));
const sdkPath = join(__dirname, "..", "web_client", "node_modules", "spacetimedb", "dist", "index.mjs");
const {
  DbConnectionImpl, DbConnectionBuilder, SubscriptionBuilderImpl, t, schema, reducerSchema,
  reducers: reducersHelper, procedures: proceduresHelper,
} = await import(sdkPath);
const { karteGenerieren, STANDARD_PARAMETER, BYTES_PRO_KACHEL, KARTE_BREITE, KARTE_HOEHE } =
  await import(join(__dirname, "..", "web_client", "src", "kartengenerator.ts"));

const WS_URI = process.argv[2] ?? "ws://localhost:3000";
const HTTP_URI = WS_URI.replace(/^ws/, "http");
const EDITOR_HASH = (process.argv[3] ?? readFileSync(join(__dirname, "..", "editorpasswort"), "utf8")).trim();
const DB = process.argv[4] ?? "xianxia";

// Field order must match KartenParameter in spacetimedb/Tabellen/Welt.cs (decoded positionally).
const KartenParameter = t.object("KartenParameter", {
  seed: t.i32(),
  wasserAnteil: t.f64(),
  skala: t.f64(),
  oktaven: t.u8(),
  persistenz: t.f64(),
  inselFalloff: t.f64(),
  feuchtigkeit: t.f64(),
  fluesse: t.u8(),
});
const reducersSchema = reducersHelper(
  reducerSchema("editor_login", { passwordHash: t.string() }),
  reducerSchema("karte_speichern", { name: t.string(), parameter: KartenParameter, kacheln: t.byteArray() }),
  reducerSchema("karte_loeschen", { mapId: t.u32() }),
);
const REMOTE_MODULE = {
  versionInfo: { cliVersion: "2.7.0" },
  tables: schema({}).schemaType.tables,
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

const cliHome = mkdtempSync(join(tmpdir(), "karten-test-"));
const cli = (...args) =>
  execFileSync("spacetime", [...args], {
    env: { ...process.env, XDG_CONFIG_HOME: cliHome }, encoding: "utf8", stdio: ["ignore", "pipe", "ignore"],
    maxBuffer: 256 * 1024 * 1024,
  });
// The first CLI use with a fresh identity prints a login notice before the JSON - skip to it.
const sql = (query) => {
  const aus = cli("sql", "-s", HTTP_URI, "-y", DB, "--format", "json", query);
  return JSON.parse(aus.slice(aus.search(/^\[/m)))[0].rows;
};
const anzahl = (query) => Number(sql(query)[0][0]);
const call = (...args) => cli("call", "-s", HTTP_URI, "-y", DB, ...args);
async function abgelehnt(promise) {
  try { await promise; return null; } catch (e) { return String(e?.message ?? e); }
}

const conn = await new Promise((resolve, reject) => {
  const c = DbConnection.builder().withUri(WS_URI).withDatabaseName(DB)
    .onConnect(() => resolve(c)).onConnectError((_ctx, err) => reject(err)).build();
});

let mapId = null, standard = null, spielerName = null;
try {
  await conn.reducers.editorLogin({ passwordHash: EDITOR_HASH });

  const parameter = { ...STANDARD_PARAMETER, seed: 4711, fluesse: 8, inselFalloff: 0.7, feuchtigkeit: 0.6 };
  const { kacheln } = karteGenerieren(parameter, KARTE_BREITE, KARTE_HOEHE);
  const name = `kartentest_${Date.now()}`;

  console.log(`=== 1. KarteSpeichern '${name}' (${kacheln.length} Bytes) ===`);
  const t0 = Date.now();
  await conn.reducers.karteSpeichern({ name, parameter, kacheln });
  const meta = sql(`SELECT map_id, seed, oktaven, fluesse, generator_version, generiert FROM world_meta WHERE name = '${name}'`)[0];
  if (!meta) throw new Error("no world_meta row - wrong editor hash?");
  mapId = Number(meta[0]);
  ok(`map #${mapId} created in ${((Date.now() - t0) / 1000).toFixed(1)} s`);
  meta[1] === 4711 && meta[2] === 6 && meta[3] === 8 && meta[4] === 2 && meta[5] === true
    ? ok("world_meta carries the parameters (generator_version 2, generiert)")
    : bad(`unexpected world_meta row ${JSON.stringify(meta)}`);

  console.log("=== 2. Tiles and NPCs ===");
  const rows = sql(`SELECT x, y, biom_typ, kraeuter_menge, spirit_stones, holz, erz, boden FROM world_tile WHERE map_id = ${mapId}`);
  rows.length === KARTE_BREITE * KARTE_HOEHE ? ok(`${rows.length} tiles`) : bad(`${rows.length} tiles`);
  // The NPC tick runs meanwhile: herbivores eat herbs, overgrazed Gras turns into Erde, herds and packs
  // dig dens (Hasenbau on Gras, Wolfsbau on Waldboden; herbs and wood go to 0) - only the Boden changes,
  // the biome never. So compare tile by tile and allow a few changed tiles; biome and Spirit Stones are
  // never touched. Boden must be the biome's Boden (BODEN_FUER_BIOM), or Erde/Hasenbau on Ebene, Wolfsbau on Wald.
  const BODEN_FUER_BIOM = [0, 1, 2, 3, 4, 5, 1, 6]; // Wasser Sand Gras Waldboden Fels Schnee Sand Schlamm
  let abweichend = 0, festAnders = 0, bodenFalsch = 0, baue = 0;
  for (const [x, y, ...werte] of rows) {
    const o = (x + y * KARTE_BREITE) * BYTES_PRO_KACHEL;
    const boden = werte.pop();
    const bau = (boden === 8 && werte[0] === 2) || (boden === 9 && werte[0] === 3);
    if (bau) baue++;
    else if (werte.some((w, k) => w !== kacheln[o + k])) abweichend++;
    if (werte[0] !== kacheln[o] || werte[2] !== kacheln[o + 2]) festAnders++;
    if (boden !== BODEN_FUER_BIOM[werte[0]] && !(boden === 7 && werte[0] === 2) && !bau) bodenFalsch++;
  }
  abweichend <= 300 && festAnders === 0
    ? ok(`stored tiles == preview bytes (${abweichend} tiles already changed by the NPC tick, ${baue} dens dug)`)
    : bad(`${abweichend} tiles differ from the preview, ${festAnders} in biome/Spirit Stones`);
  bodenFalsch === 0 ? ok("every tile has the Boden of its biome") : bad(`${bodenFalsch} tiles with a wrong Boden`);
  const npcs = sql(`SELECT npc_id FROM npc WHERE map_id = ${mapId}`);
  npcs.length === 0 ? ok("no NPCs spawned (maps start empty)") : bad(`${npcs.length} NPCs spawned on a new map`);

  console.log("=== 3. Rejections ===");
  let fehler = await abgelehnt(conn.reducers.karteSpeichern({ name: `${name}_kurz`, parameter, kacheln: kacheln.slice(0, 1000) }));
  fehler ? ok(`wrong length rejected (${fehler})`) : bad("wrong length accepted");
  const kaputt = kacheln.slice();
  kaputt[0] = 9;
  fehler = await abgelehnt(conn.reducers.karteSpeichern({ name: `${name}_biom`, parameter, kacheln: kaputt }));
  fehler ? ok(`unknown biome rejected (${fehler})`) : bad("unknown biome accepted");
  anzahl(`SELECT COUNT(*) AS n FROM world_meta WHERE name = '${name}_kurz' OR name = '${name}_biom'`) === 0
    ? ok("rejected calls left no world_meta row") : bad("rejected call left a world_meta row");
  standard = Number(sql("SELECT map_id FROM standard_map")[0][0]);
  fehler = await abgelehnt(conn.reducers.karteLoeschen({ mapId: standard }));
  fehler && anzahl(`SELECT COUNT(*) AS n FROM world_meta WHERE map_id = ${standard}`) === 1
    ? ok(`standard map #${standard} protected (${fehler})`) : bad("standard map could be deleted");

  console.log("=== 4. KarteLoeschen ===");
  // A player that registered while the new map was standard lives on it.
  call("editor_login", JSON.stringify(EDITOR_HASH));
  call("karte_als_standard_setzen", String(mapId));
  spielerName = `kartenspieler_${Date.now()}`;
  call("register", JSON.stringify(spielerName), JSON.stringify("0".repeat(64)));
  call("karte_als_standard_setzen", String(standard));
  // A walkable land tile (from the sent bytes) for an editor-placed hare group.
  let landX = -1, landY = -1;
  for (let i = 0; i < KARTE_BREITE * KARTE_HOEHE && landX < 0; i++)
    if ([1, 2, 3, 6, 7].includes(kacheln[i * BYTES_PRO_KACHEL])) { landX = i % KARTE_BREITE; landY = Math.floor(i / KARTE_BREITE); }
  call("npc_gruppe_erstellen", String(mapId), "0", String(landX), String(landY), "4");
  const gesetzt = anzahl(`SELECT COUNT(*) AS n FROM npc WHERE map_id = ${mapId}`);
  gesetzt > 0 ? ok(`${gesetzt} hares placed at (${landX}, ${landY}) via the editor`) : bad("npc_gruppe_erstellen placed nothing");
  const vorher = sql(`SELECT map_id FROM player WHERE name = '${spielerName}'`)[0];
  vorher && Number(vorher[0]) === mapId ? ok(`player '${spielerName}' lives on map #${mapId}`) : bad(`player setup failed (${vorher})`);
  await conn.reducers.karteLoeschen({ mapId });
  const rest = [
    anzahl(`SELECT COUNT(*) AS n FROM world_meta WHERE map_id = ${mapId}`),
    anzahl(`SELECT COUNT(*) AS n FROM world_tile WHERE map_id = ${mapId}`),
    anzahl(`SELECT COUNT(*) AS n FROM npc WHERE map_id = ${mapId}`),
  ];
  rest.every((n) => n === 0) ? ok(`map #${mapId} gone (meta, tiles, NPCs)`) : bad(`leftovers meta/tiles/npc = ${rest}`);
  const [neueKarte, px, py] = sql(`SELECT map_id, pos_x, pos_y FROM player WHERE name = '${spielerName}'`)[0] ?? [];
  const biom = neueKarte === undefined ? undefined
    : sql(`SELECT boden FROM world_tile WHERE map_id = ${standard} AND x = ${Math.floor(px)} AND y = ${Math.floor(py)}`)[0]?.[0];
  Number(neueKarte) === standard && biom !== undefined && biom !== 0 && biom !== 4
    ? ok(`player moved to the standard map #${standard} at (${px}, ${py}), walkable`)
    : bad(`player not moved properly: map ${neueKarte} at (${px}, ${py}), Boden ${biom}`);
  mapId = null;
} catch (e) {
  bad(String(e?.message ?? e));
} finally {
  if (standard !== null && mapId !== null) try { call("karte_als_standard_setzen", String(standard)); } catch {}
  if (mapId !== null) try { await conn.reducers.karteLoeschen({ mapId }); } catch {}
  if (spielerName !== null) try {
    const id = sql(`SELECT player_id FROM player WHERE name = '${spielerName}'`)[0]?.[0];
    if (id !== undefined) call("spieler_loeschen", String(id));
  } catch {}
  conn.disconnect();
  rmSync(cliHome, { recursive: true, force: true });
}
console.log(`\n=== Summary: ${pass} passed, ${fail} failed ===`);
process.exit(fail === 0 ? 0 : 1);
