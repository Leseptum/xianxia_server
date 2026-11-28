# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Xianxia is a 2D cultivation-themed multiplayer RPG. Backend: a SpacetimeDB module (C#). The **actual game client is `client/`** — Phaser 3 + TypeScript, top-down, **not rotated** (map north = screen up), square tiles. New gameplay UI/features go there. There is no Godot client and none is planned.

`web_client/` is the older top-down TypeScript test client and hosts the **map editor** (`web_client/editor.html`) — keep it working, but the game doesn't evolve there. Both clients talk to the same module and must keep working against it.

## Repo layout

- `spacetimedb/` — the server module, one `static partial class Module` split over four files: `Lib.cs` (world, players, auth, editor), `Npcs.cs` (NPC tables, behavior profiles, both NPC ticks), `Sippen.cs` (Sippen, settlements, buildings, reputation), `Einblick.cs` (editor observation: `NpcEinblick`, `NpcProfil`, `OekoVerlauf`). Builds to `wasi-wasm`.
- `client/` — Phaser game client; own `package.json`, independent of `web_client/`.
- `web_client/` — test client + map editor (Vite + `spacetimedb` SDK).
- `spacetime.json` / `spacetime.local.json` — CLI config (maincloud server + module path; db name `xianxia`).
- `scripts/publish.sh [local|maincloud]` — publish, then set the editor password (see below). Prefer it over raw `spacetime publish`.
- `scripts/players.sh [local|maincloud]` — read-only `spacetime sql` listing of all players; defaults to `maincloud`.
- `editorpasswort` (gitignored) — sha256-hex of the editor password, read by `publish.sh`.

## Commands

Prerequisites: .NET SDK 8.0, SpacetimeDB CLI (runtime `SpacetimeDB.Runtime` 2.3.x, tested with CLI 2.7.0), Node.js 22+.

### Server

```bash
spacetime start                              # local SpacetimeDB instance
scripts/publish.sh local                     # build + publish locally, then set editor password
scripts/publish.sh                           # same against maincloud (default)
spacetime logs xianxia -f
spacetime sql xianxia "SELECT * FROM player" # snake_case table/column names
```

`publish.sh` calls `set_editor_password` with the hash from `editorpasswort` (just warns if the file is missing). `SetEditorPassword` no-ops once a password is set, so rerunning is harmless.

No unit-test framework for the server. Black-box scripts drive a real **local** instance (all default to `local`, never maincloud):

```bash
scripts/smoketest.sh local      # register/qi/movement/collision/teleport/durchbruch/duplicate-name/npc-tick/timers
node scripts/test_relogin.mjs [ws://host:port]                  # relogin regression test, needs two real Identities
node scripts/test_npc_kampf.mjs [ws://host:port] [editor-hash]  # NPC attacks online player, death/respawn, donation -> Ruf
scripts/tick_dauer.sh [local|http://host:port]                  # measured NpcTick durations from the server log
scripts/oeko_log.py [--karte N] [--stunden H] [--verhalten] [--art Wolf,Tiger]  # ecology timeline from module logs
```

`smoketest.sh` also accepts a server URL instead of `local` (e.g. `http://127.0.0.1:3010`). `test_npc_kampf.mjs` needs the editor (hash as arg or from `editorpasswort`); its donation section is skipped until the map has a settlement (a minute or two after a fresh publish).

- `smoketest.sh` uses a throwaway `XDG_CONFIG_HOME` for a fresh CLI identity per run (otherwise `register` silently no-ops on rerun) and asserts on `spacetime sql --format json` via `jq`. It waits one `NPC_TICK_INTERVALL` and checks NPC positions changed — the only verification that the scheduled `NpcTick` fires. Every `spacetime call` is its own connection, so CLI-driven players are `Online = false` right after each call (asserted there) — NPCs ignore them; anything that needs an online player must hold an SDK connection (`test_npc_kampf.mjs`).
- `oeko_log.py` (read-only) parses the `Oeko Karte`/`Verhalten Karte` lines and events. Default source is the newest replica's `~/.local/share/spacetime/data/replicas/*/module_logs/*.log` (daily JSON files, going back to the db's creation — `spacetime logs` only returns the current module's lines); also takes paths or `-` (text from `spacetime logs ... | scripts/oeko_log.py -`). Output per map: population timeline, extinction episodes (start/peak/zero), with `--verhalten` a per-species table (hungry %, hungry-but-idle %, hunt ticks, sprint share, distance before>after the step, prey in reach, kills). Oeko lines before 2026-11-28 counted births/deaths only over the last 5 s (marked "alt").
- `test_relogin.mjs` opens two WebSocket connections via the SDK from `web_client/node_modules`; two distinct `Identity`s can't be driven through `spacetime call`.
- `smoketest.sh`/`test_relogin.mjs` don't touch the editor reducers (need the `editorpasswort` secret); `test_npc_kampf.mjs` does, with a throwaway CLI identity.

**Isolated throwaway server** (instead of the long-lived local dev db):
`spacetime start --data-dir <tmp-dir> --listen-addr 127.0.0.1:3010 --non-interactive` in the background, then `spacetime publish -s http://127.0.0.1:3010 xianxia --yes` (explicit `-s` so the `maincloud` default can't apply), and open a client with `?server=ws://127.0.0.1:3010`. `Init` generates map 1 on first publish (a few seconds). `SetEditorPassword` accepts the first caller, so you can set a test password there (`spacetime call -s http://127.0.0.1:3010 -y xianxia set_editor_password <sha256-hex>` + `editor_login <same>`, same CLI identity) and then use `spieler_verschieben`/`edit_tile` from the CLI, e.g. to move a test player off the water spawn. Afterwards kill exactly the PIDs you started, never by name (the user's own `spacetime`/`vite` run in `screen`).

### Clients

```bash
cd client                                   # or web_client
npm install
npm run dev                                 # Vite, binds all interfaces (LAN-IP access)
npm run build                               # client/: tsc --noEmit + vite build; web_client/: vite build only
npm run preview
npm test                                    # vitest, pure logic only
npm run typecheck                           # client/ only
npx vitest run src/logic/movement.test.ts   # single test file
npx vitest run -t "<test name substring>"   # single test by name
```

`dist/` is plain static files. Server URI is derived from the page URL: `ws://<host>:3000` on `http:` pages, `wss://db<host>` on `https:` pages (tunnel convention, e.g. `antalia.leseptum.de` → `wss://dbantalia.leseptum.de`). Override with `?server=...&db=...` (`http(s)://` is normalized to `ws(s)://`).

**Bindings**: whenever tables/reducers in `spacetimedb/*.cs` change, regenerate both (checked into git, never hand-edit), from the repo root:

```bash
spacetime generate --lang typescript --out-dir client/src/module_bindings
spacetime generate --lang typescript --out-dir web_client/src/module_bindings
diff -r web_client/src/module_bindings client/src/module_bindings   # must be empty
```

## Server architecture (`spacetimedb/`)

One `static partial class Module` over `Lib.cs`/`Npcs.cs`/`Sippen.cs`/`Einblick.cs`. Tables — public: `WorldTile`, `WorldMeta` (one row per map), `StandardMap`, `Player` (incl. `Hp`/`HpMaximum`, `Tode` death counter, `Online`), `Npc` (incl. `SippeId`), `NpcTickTimer`, `OekoTickTimer`, `Sippe`, `Siedlung`, `Gebaeude`, `Ruf` (player × Sippe reputation), `NpcEinblick`/`NpcProfil`/`OekoVerlauf` (editor observation, see below), `LoginAttempt` (`PlayerId` + `Success`, no secret), `EditorSession` (`Identity` → `Authorized`). **Private**: `Credential` (`PlayerId` → `PasswordHash`), `EditorSecret`, `PlayerSession` (`Identity` → `PlayerId`), `NpcZustand` (per-NPC simulation state), `Nachwuchs` (resource regrowth queue), `TerrainStand` (terrain version per map, see biome cache). Private tables are only readable inside reducers, not via subscriptions or the HTTP SQL endpoint.

**Naming**: C# fields are PascalCase, but wire format and SQL are **snake_case** (`player_id`); the TS bindings camelCase them again (`row.playerId`, `connection.reducers.updatePosition`). Integer columns >32 bit (`u64`, e.g. `playerId`, `qi`, `qiMaximum`, `npcId`) are JS `bigint`.

- **Multi-map**: `WorldTile`/`Npc`/`Player` carry `MapId` (`uint`, starts at 1; 0 is the `AutoInc` placeholder). Players on different maps never see each other. `WorldTile.TileId` is a global folded key `WorldTileId(mapId, x, y) = ((ulong)mapId << 32) | (uint)(x + y*WELT_BREITE)` — used instead of a multi-column index because the SDK's query syntax for those isn't documented here. `Npc.NpcId` is a global `AutoInc`.
- **`StandardMap`**: singleton (`Id=0` → `MapId`) telling `Register` which map new players land on. A separate table because "only one map is standard" can't be a column constraint (`[Unique]` on a bool allows one true *and* one false row).
- **World generation**: `WeltGenerieren(ctx, mapId, seed, wasserAnteil, skala)` + `NpcsPlatzieren(ctx, mapId)`. `Init` (runs only if `WorldMeta` is empty) creates map 1 "Standardwelt" from the `SEED`/`WASSER_ANTEIL`/`SCALE` constants and sets `StandardMap`. Editor reducer `KarteErstellen` creates further maps the same way — all 65536 tiles inline, takes seconds. `OKTAVEN`/`PERSISTENZ`/`LACUNARITY`/`LAND_SHARES` are global, not per map.
- **NPC spawn** (`NpcsPlatzieren`/`GruppeSpawnen`, uses `ctx.Rng`): per-tile chance by biome (`NPC_SPAWN_CHANCE`; Wasser/Berg 0 = unwalkable, Schnee 0 = tuning choice), category by per-biome weights (`NPC_KATEGORIE_GEWICHTE`), then one of 3 `NpcArt` per category; herd species spawn as a group (`GruppeMin`/`GruppeMax`), Wanderer groups as a nomadic `Sippe`. ~800 NPCs per fresh map; `MaxProKarte` also caps the initial spawn. `NpcArt` order matters for `ArtWuerfeln`/`HpFuerArt`. Create/delete NPCs only via `NpcEinfuegen`/`NpcEntfernen` (keep `Npc` and `NpcZustand` in sync).
- **Two NPC ticks** (`Npcs.cs`): `NpcTick` (1 s) = perception and movement, `OekoTick` (5 s) = hunger/age death, reproduction, resource regrowth, settlement economy, player regen/healing. A tick is one transaction and blocks player reducers meanwhile, so heavy/rare work belongs in `OekoTick`. Both timers are created in `Init` (`NpcTimerAnlegen`); `NpcTick` also reconciles its own timer row with `NPC_TICK_INTERVALL` (`TimerAbgleichen`), so changing that constant takes effect without a destructive republish.
- **Behavior is data** in `NPC_VERHALTEN[]` (per `NpcArt`): perception radius, `BeuteMaske`/`BedrohungMaske`, diet (`Ernaehrung`), sprint (`SprintSchritte`/`SprintDauerS`/`ErholungS`), damage, hunger/starvation/lifespan, reproduction, group size, `GreiftSpielerAn`. `NpcHandeln` priority: alarm (group/self was attacked → fighters attack, others flee) → flee threat → hostile-reputation players (Sippe fighters) → Sippe work → robber raids → hunt (hungry) → herbs (hungry) → foraging trip (`Streifzug`, hungry with nothing in sight; only solitaries/group founders, the rest follows via cohesion) → group cohesion → approach players → wander. Hunger/age/cooldowns are **timestamps** in `NpcZustand`, so state is written only on events; `Npc` rows only when position/HP change. `Laufen` stops one tile short of the target (prey, buildings, players) unless `betreten: true` — herb search must step onto the tile, `KraeuterFressen` only eats from the own tile (without it herbivores starved next to full forests). Stamina is a fixed window (sprint for `SprintDauerS` from the first sprint, then `ErholungS` exhausted, pauses don't reset it) — resetting on pauses made prey at the perception edge never tire and starved every predator. Packs share a kill (`BeuteTeilen`). **Hunger times are derived, not hand-set** (`MitStoffwechsel`): from a fictional body mass `Masse`, `HungrigNachS = 40·M^0.25` (Kleiber: metabolism ∝ M^0.75) and `VerhungertNachS = 240·M^0.44` (fasting endurance, Lindstedt & Boyce 1985) — tune `Masse` or the two base constants. Predator–prey balance (Lotka–Volterra with carrying capacity): carnivores only reproduce while there are ≥ `BEUTE_PRO_JAEGER` (4) prey per carnivore sharing that prey (`NahrungsgrundlageReicht`); species within a category spawn weighted by `SpawnGewicht`.
- **Performance**: tick logic runs in the WASM interpreter — every host lookup and loop iteration is expensive (~0.07 ms/NPC/tick after optimization). Hot paths therefore use a per-tick `KartenZustand` snapshot, a spatial grid (`NpcRaster`, direct cell loops — no `yield` iterators there) and a **biome cache** (`BiomKarte`: `byte[]` per map in module memory, reloaded whenever `TerrainStand.Version` differs; `EditTile` bumps the version on biome changes; never mutated in place, so rollbacks/multiple instances stay consistent). Measured: ~30–60 ms at ~600 NPCs, ~100 ms at ~1,700, ~310 ms at ~4,500. Hard caps: `MaxProKarte` per species, `NPC_MAX_PRO_KARTE` = 1500. Load-test with editor reducer `NpcsMassenSpawnen(mapId, anzahl)` + `scripts/tick_dauer.sh`.
- **Combat**: player `Angreifen(npcId)` (adjacent, same map, `NPC_ANGRIFF_SCHADEN`; marks the player as the victim's enemy → its group defends; lowers reputation with the victim's Sippe). NPCs damage NPCs and **online** players (`NpcGreiftSpielerAn`); at 0 HP a player respawns at `SpawnPunkt` with full HP and half Qi, `Tode++`. Players regenerate slowly in `OekoTick`.
- **Sippen & settlements** (`Sippen.cs`): nomadic Sippen found a `Siedlung` on Ebene with forest nearby, ≥ `GRUENDUNG_ABSTAND` from others. Members run a small job state machine in `NpcZustand.Aufgabe`/`ZielX`/`ZielY` (gather wood/ore/herbs → carry to the center → build); the settlement plans one construction site at a time (Lager → Hütte when near capacity → Feld); fields produce food; births inside a settlement need housing and food; an overfull settlement splits off a group that migrates (`Aufgabe.Auszug`) and founds anew; extinct Sippen are removed with their settlement and buildings. Robbers raid stockpiles and trigger the Sippe's alarm.
- **Editor observation** (`Einblick.cs`): `NpcZustand` stays private (it changes every tick). The editor calls `NpcBeobachten(npcId)` (0 = stop) → one `NpcEinblick` row per observer `Identity`; `NpcTick` rewrites it each tick from `KartenZustand.Aktionen`/`AktZiel*` (what `NpcHandeln` decided, set per branch — add new branches there too), `ClientGetrennt` deletes it. So `spacetime call` can't test it (each call disconnects). `NpcProfileAbgleichen` mirrors `NPC_VERHALTEN` into `NpcProfil` (editor calls it on start). `OekoKarte` writes one `OekoVerlauf` row per map per minute (population + per-species births/starved/age/killed-by-NPC/killed-by-player since the last row; counters live in module memory and reset on publish; rows older than 12 h are deleted) — it also produces the `Oeko Karte` log line, plus `Verhalten Karte N (T Ticks)`: per species average count, hungry %, `leer` (hungry while idle/wandering), action shares, and for hunters hunt ticks/sprint share/distance before>after/in reach/kills (`VerhaltenZaehler`, counted at the end of `NpcsBewegen` and in the hunt branch). One row per started minute per map (`NeueVerlaufsMinute`), the first partial minute after a publish is skipped. Label arrays in `web_client/src/editorInfo.ts` mirror `Aktion`/`Ausdauer`/`Aufgabe`/`Ernaehrung` by hand.
- **Reputation** (`Ruf`, −100…100): attacking a member −20; ≤ −30 the Sippe's fighters attack the player; `QiSpenden(siedlungId, menge)` (near the settlement) turns Qi into food and raises reputation; ≥ 20 the settlement heals nearby players. Trade/recruiting are out of scope (players have no inventory yet).
- **`SenderPlayerId(ctx)`**: every player-scoped reducer (`UpdatePosition`, `QiSammeln`, `Durchbruch`, `Angreifen`) resolves the acting player itself — **never accept a client-supplied `playerId`** in gameplay reducers (that was an impersonation bug once). Lookup: `PlayerSession.Identity.Find(ctx.Sender)` (written by `Register` and by a successful `Login`), fallback `(ulong)Math.Abs(ctx.Sender.GetHashCode())`. The `PlayerSession` binding is what makes relogin from another Identity work — covered by `test_relogin.mjs`.
- **Editor reducers** (`EditTile`, `KarteErstellen`, `KarteAlsStandardSetzen`, `NpcErstellen`/`NpcVerschieben`/`NpcLoeschen`, `SpielerVerschieben`/`SpielerLoeschen`) are gated by `EditorAuthorized(ctx)` and take explicit `mapId`/`playerId` — the deliberate exception to the rule above, since authorization comes from `EditorSession`. `EditorLogin(hash)` checks against `EditorSecret` and writes `EditorSession`. `SetEditorPassword` only works once and is **never** called from client code. `SpielerVerschieben` skips collision; `SpielerLoeschen` also removes `Credential`/`PlayerSession`.
- **Passwords**: clients SHA-256 the password before sending (`sha256.ts`), no server-side salt. `Login` compares against `Credential` and writes the result to `LoginAttempt`.
- **Collision**: `IstBegehbar(ctx, mapId, x, y)` is the walkability rule — not Wasser/Berg (`BiomBegehbar`), no finished Hütte/Lager (`GebaeudeBlockiert`), missing tile = walkable — used by `UpdatePosition` and `SpawnPunkt`; NPC ticks apply the same rule via the biome cache (`Begehbar`, buildings marked per tick). Don't add another copy of the rule. Clients mirror it for prediction (`client/src/logic/movement.ts` + `logic/buildings.ts`), the server is the authority. `UpdatePosition` accepts **only one tile per call** (Chebyshev ≤ 1): no teleporting, and steps sent before a death/respawn are rejected.
- **`Online`**: set by `Register`/`Login`, cleared by the `ClientDisconnected` lifecycle reducer (`ClientGetrennt`). Known limit: with one account in two tabs, closing one marks it offline until the next login.
- **Known issues**: `Durchbruch` uses `new Random()` instead of `ctx.Rng` (violates reducer determinism). Player rows persist after logout (they're just `Online = false`) and are still drawn by the clients.
- **Spawn**: `Register` places new players on `SpawnPunkt` = the walkable tile nearest the map center (the center itself is water for `SEED = 42`).
- **Schema changes**: adding a required column to a published table causes a "Schema conflict"; the only known fix is a **data-destructive** republish (`spacetime publish <db> --delete-data=always --yes`). A new table publishes without that, but `Init`-only setup won't run on an existing db. Destructive republish is fine on `local`. **Never on `maincloud` without explicit user confirmation at that moment** — `publish.sh maincloud` intentionally doesn't pass `--delete-data`.

Generic SpacetimeDB reference (reducers transactional/deterministic, read via subscriptions, `ctx.Sender`/`ctx.Rng`/`ctx.Timestamp`, scheduled tables) lives in `AGENTS.md` = `.windsurfrules` = `.github/copilot-instructions.md`, split across `.cursor/rules/*.mdc` — not project-specific.

## Game client architecture (`client/`)

Phaser `^3.90` (`import * as Phaser from "phaser"`; npm `latest` is Phaser 4, keep `^3`) + `spacetimedb` 2.8.2. Hard rule: **scenes never touch the SDK; `src/net/` never imports Phaser.**

- **Shared copies**: `sha256.ts`, `world.ts`, `npc.ts`, `connection.ts` and the `sha256`/`world`/`config` tests are **byte-identical** with `web_client/src/` — change both or neither (`diff` must stay empty). `config.ts` is an adapted copy (same URI/db/step-interval logic, own render constants).
- **Scenes** (`src/scenes/`): `Boot` (textures, creates `GameClient`) → `Login` (HTML form as `DOMElement`, needs `dom.createContainer`) → `World`, which launches `Hud` in parallel (own unzoomed camera). Network objects are passed as scene data, no globals. **Don't name scene members after `Phaser.Scene` properties** (`input`, `data`, `cameras`, `time`, `events`, `add`, ...) — it silently overrides them.
- **`net/GameClient.ts`**: owns `DbConnection`; login/register is a port of `web_client/src/app.ts`. Two-stage subscription: `player` + `login_attempt` unfiltered on connect; `npc`/`sippe`/`siedlung`/`gebaeude` + `world_meta`/`world_tile` filtered to the player's `mapId` and `ruf` filtered to the own `playerId` in `enterWorld`. Forwards `world_tile` updates so editor terrain edits (and NPC harvesting) show live.
- **`net/WorldSession.ts`**: map-scoped state + actions (`step`, `collectQi`, `breakthrough`, `attack`), changes via a typed `Emitter`. Reducer promises resolve *after* the resulting row diffs are in the cache, so outcomes are read from table state right after `await`.
- **Settlements in the client**: `WorldSession` keeps `gebaeude`/`siedlungen`/`sippen`/`ruf`; `isWalkable` also blocks finished Hütte/Lager (`logic/buildings.ts` mirrors `GebaeudeBlockiert`). `view/BuildingView.ts` draws buildings (huts/storehouses Y-sorted like figures, fields flat on the ground, construction sites translucent with progress); `WorldScene` labels settlements with name + stockpile and tints Sippe members in their Sippe color. HUD: HP bar, death notice (detected via `tode` increasing → `PredictedPosition.reset`), "Qi spenden" near a settlement.
- **Own movement** (`logic/movement.ts`, `PredictedPosition`): steps apply locally at once; own-row updates are ignored while steps are in flight (no sequence numbers; a rejected move produces no update), then reconciled against the cached row. W = y−1 = screen up.
- **Projection** (`logic/projection.ts`): **not isometric**, square 64×64 tiles — both explicit user choices (iso and 64×40 were tried and rejected). Tile center at `(x·W, y·H)`; the Phaser tilemap layer is offset `(−W/2, −H/2)`. Tests use a non-square ratio on purpose.
- **Interpolation** (`logic/interpolation.ts`): linear from the currently shown position, snaps beyond `SNAP_DISTANCE`; on teleport/resize `WorldScene` re-centers the camera explicitly.
- **Depth**: entities = feet world Y (own player +0.5), ground `-1e6`, labels/HP bars `1e6 + Y`.
- **Textures** (`view/textures.ts`) are generated at boot; tileset colors are extruded into the margin/spacing to avoid seams at fractional zoom.
- **Background tabs pause Phaser** — for multiplayer testing use two windows (or one headless browser per player).
- **Tests**: only Phaser-free modules; never import Phaser in tests. Scenes/net code are verified manually against an isolated server.

## Web client architecture (`web_client/`)

Test client + map editor on the official SDK (no polling; live row callbacks).

- `connection.ts`: identity/token in **`sessionStorage`** (per tab → a second tab is a second player). Logout clears it and reloads.
- `sha256.ts`: pure-JS SHA-256 because Web Crypto needs a secure context and the client runs over plain `http://<LAN-IP>`.
- `npc.ts`: NPC names/colors, kept in sync **by hand** with `NpcArt`/`NpcKategorie` in `Lib.cs`.
- `world.ts`: `loadWorld(connection, mapId)` subscribes `world_meta`/`world_tile` filtered server-side via `.where(row => row.mapId.eq(mapId))`, packs tiles into a `Uint8Array` (5 bytes/tile: biome + 4 resources) plus a minimap canvas. Look up `world_meta` by key (`MapId.find`), it's multi-row.
- `app.ts`: state machine `login → loading → game`. `player` is subscribed unfiltered (name uniqueness needs all maps), so `game.players` is filtered by `mapId` locally; `npc` is filtered server-side. Grid movement, 4 directions, throttled by `STEP_INTERVAL_MS`. Trailing `boot()` is guarded by `import.meta.env.MODE !== "test"` so tests can import its pure exports.
- `editor.ts` + `editor.html`: unlock via `editorLogin`, then `world_meta`/`npc_profil`/`npc_einblick` unfiltered; per-map `npc`/`player`/`sippe`/`siedlung`/`gebaeude`/`oeko_verlauf` subscription (old one unsubscribed on map switch), filtered again by `mapId` on read. Mouse: hover shows NPC/player tooltip, left click selects/acts per tool, right-drag pans (scrolls `#editor-canvas-wrap`), wheel zooms around the cursor; row callbacks only `scheduleRender()` (one redraw per frame). Tabs: Info (default; selection details incl. live `NpcEinblick`, camera follow, population/`OekoVerlauf` table with sparklines, settlements, species profiles; refreshed once per second), Terrain (`editTile`), NPC (create/move/delete), Spieler (move/delete only). Pure helpers + tests in `editorInfo.ts`.
