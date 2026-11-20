# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Xianxia is a 2D cultivation-themed multiplayer RPG. Backend: a SpacetimeDB module (C#). The **actual game client is `client/`** — Phaser 3 + TypeScript, top-down, **not rotated** (map north = screen up), square tiles. New gameplay UI/features go there. There is no Godot client and none is planned.

`web_client/` is the older top-down TypeScript test client and hosts the **map editor** (`web_client/editor.html`) — keep it working, but the game doesn't evolve there. Both clients talk to the same module and must keep working against it.

## Repo layout

- `spacetimedb/Lib.cs` — the whole server module (one file), builds to `wasi-wasm`.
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

No unit-test framework for the server. Two black-box scripts drive a real **local** instance (both default to `local`):

```bash
scripts/smoketest.sh local      # register/qi/movement/collision/durchbruch/duplicate-name/npc-tick
node scripts/test_relogin.mjs   # relogin regression test, needs two real Identities
```

- `smoketest.sh` uses a throwaway `XDG_CONFIG_HOME` for a fresh CLI identity per run (otherwise `register` silently no-ops on rerun) and asserts on `spacetime sql --format json` via `jq`. Its last section waits one `NPC_TICK_INTERVALL` and checks NPC positions changed — the only verification that the scheduled `NpcTick` fires.
- `test_relogin.mjs` opens two WebSocket connections via the SDK from `web_client/node_modules`; two distinct `Identity`s can't be driven through `spacetime call`.
- Neither touches the editor reducers (need the `editorpasswort` secret).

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

**Bindings**: whenever `Lib.cs` tables/reducers change, regenerate both (checked into git, never hand-edit), from the repo root:

```bash
spacetime generate --lang typescript --out-dir client/src/module_bindings
spacetime generate --lang typescript --out-dir web_client/src/module_bindings
diff -r web_client/src/module_bindings client/src/module_bindings   # must be empty
```

## Server architecture (`spacetimedb/Lib.cs`)

One `static partial class Module`. Tables — public: `WorldTile`, `WorldMeta` (one row per map), `StandardMap`, `Player`, `Npc`, `NpcTickTimer`, `LoginAttempt` (`PlayerId` + `Success`, no secret), `EditorSession` (`Identity` → `Authorized`). **Private**: `Credential` (`PlayerId` → `PasswordHash`), `EditorSecret` (editor password hash), `PlayerSession` (`Identity` → `PlayerId`). Private tables are only readable inside reducers, not via subscriptions or the HTTP SQL endpoint.

**Naming**: C# fields are PascalCase, but wire format and SQL are **snake_case** (`player_id`); the TS bindings camelCase them again (`row.playerId`, `connection.reducers.updatePosition`). Integer columns >32 bit (`u64`, e.g. `playerId`, `qi`, `qiMaximum`, `npcId`) are JS `bigint`.

- **Multi-map**: `WorldTile`/`Npc`/`Player` carry `MapId` (`uint`, starts at 1; 0 is the `AutoInc` placeholder). Players on different maps never see each other. `WorldTile.TileId` is a global folded key `WorldTileId(mapId, x, y) = ((ulong)mapId << 32) | (uint)(x + y*WELT_BREITE)` — used instead of a multi-column index because the SDK's query syntax for those isn't documented here. `Npc.NpcId` is a global `AutoInc`.
- **`StandardMap`**: singleton (`Id=0` → `MapId`) telling `Register` which map new players land on. A separate table because "only one map is standard" can't be a column constraint (`[Unique]` on a bool allows one true *and* one false row).
- **World generation**: `WeltGenerieren(ctx, mapId, seed, wasserAnteil, skala)` + `NpcsPlatzieren(ctx, mapId)`. `Init` (runs only if `WorldMeta` is empty) creates map 1 "Standardwelt" from the `SEED`/`WASSER_ANTEIL`/`SCALE` constants and sets `StandardMap`. Editor reducer `KarteErstellen` creates further maps the same way — all 65536 tiles inline, takes seconds. `OKTAVEN`/`PERSISTENZ`/`LACUNARITY`/`LAND_SHARES` are global, not per map.
- **NPC spawn** (`NpcsPlatzieren`, uses `ctx.Rng`): per-tile chance by biome (`NPC_SPAWN_CHANCE`; Wasser/Berg 0 = unwalkable, Schnee 0 = tuning choice), category by per-biome weights (`NPC_KATEGORIE_GEWICHTE`), then one of 3 `NpcArt` per category with fixed HP (`TIERE_HP`/`MENSCHEN_HP`/`FABELWESEN_HP`). Roughly 200–250 NPCs per map. `NpcArt` order matters for `ArtWuerfeln`/`HpFuerArt`.
- **NPC tick**: `NpcTickTimer` (one row inserted in `Init`, `ScheduleAt.Interval`, 3 s) drives `NpcTick` → `NpcsBewegen(ctx, mapId)` for every map. Behavior is pure data in `NPC_VERHALTEN[]` (indexed by `NpcArt`): perception radius, `BeuteMaske`/`BedrohungMaske` bitmasks over `NpcArt` (`Maske(...)`), `FliehtVorSpielern`/`NaehertSichSpielern`, `WanderChance`. One generic loop: flee nearest threat → else approach nearest prey → else maybe wander; one greedy tile step (`SchrittRichtung`, no pathfinding). NPCs that don't move don't call `.Update` (write/diff throttle). No NPC-vs-NPC combat, by design; chases never close since speeds are equal.
- **`Angreifen(npcId)`**: adjacent (8 neighbors) and same-map only; fixed `NPC_ANGRIFF_SCHADEN`; deletes the NPC at 0 HP. No respawn, no loot.
- **`SenderPlayerId(ctx)`**: every player-scoped reducer (`UpdatePosition`, `QiSammeln`, `Durchbruch`, `Angreifen`) resolves the acting player itself — **never accept a client-supplied `playerId`** in gameplay reducers (that was an impersonation bug once). Lookup: `PlayerSession.Identity.Find(ctx.Sender)` (written by `Register` and by a successful `Login`), fallback `(ulong)Math.Abs(ctx.Sender.GetHashCode())`. The `PlayerSession` binding is what makes relogin from another Identity work — covered by `test_relogin.mjs`.
- **Editor reducers** (`EditTile`, `KarteErstellen`, `KarteAlsStandardSetzen`, `NpcErstellen`/`NpcVerschieben`/`NpcLoeschen`, `SpielerVerschieben`/`SpielerLoeschen`) are gated by `EditorAuthorized(ctx)` and take explicit `mapId`/`playerId` — the deliberate exception to the rule above, since authorization comes from `EditorSession`. `EditorLogin(hash)` checks against `EditorSecret` and writes `EditorSession`. `SetEditorPassword` only works once and is **never** called from client code. `SpielerVerschieben` skips collision; `SpielerLoeschen` also removes `Credential`/`PlayerSession`.
- **Passwords**: clients SHA-256 the password before sending (`sha256.ts`), no server-side salt. `Login` compares against `Credential` and writes the result to `LoginAttempt`.
- **Collision**: `IstBegehbar(ctx, mapId, x, y)` is the single walkability check (not Wasser/Berg; missing tile = walkable), shared by `UpdatePosition` and NPC movement — don't duplicate it inline. Clients also block water/mountain for instant feedback, but the server is the authority. `UpdatePosition` does **not** check step distance (a modified client can teleport).
- **Known issues**: `Durchbruch` uses `new Random()` instead of `ctx.Rng` (violates reducer determinism). `Register` spawns everyone at hardcoded `(128,128)`, which is water (with water all around) for `SEED = 42`, so new players can't move until moved via the editor — fix it server-side, not in a client.
- **Schema changes**: adding a required column to a published table causes a "Schema conflict"; the only known fix is a **data-destructive** republish (`spacetime publish <db> --delete-data=always --yes`). A new table publishes without that, but `Init`-only setup won't run on an existing db. Destructive republish is fine on `local`. **Never on `maincloud` without explicit user confirmation at that moment** — `publish.sh maincloud` intentionally doesn't pass `--delete-data`.

Generic SpacetimeDB reference (reducers transactional/deterministic, read via subscriptions, `ctx.Sender`/`ctx.Rng`/`ctx.Timestamp`, scheduled tables) lives in `AGENTS.md` = `.windsurfrules` = `.github/copilot-instructions.md`, split across `.cursor/rules/*.mdc` — not project-specific.

## Game client architecture (`client/`)

Phaser `^3.90` (`import * as Phaser from "phaser"`; npm `latest` is Phaser 4, keep `^3`) + `spacetimedb` 2.8.2. Hard rule: **scenes never touch the SDK; `src/net/` never imports Phaser.**

- **Shared copies**: `sha256.ts`, `world.ts`, `npc.ts`, `connection.ts` and the `sha256`/`world`/`config` tests are **byte-identical** with `web_client/src/` — change both or neither (`diff` must stay empty). `config.ts` is an adapted copy (same URI/db/step-interval logic, own render constants).
- **Scenes** (`src/scenes/`): `Boot` (textures, creates `GameClient`) → `Login` (HTML form as `DOMElement`, needs `dom.createContainer`) → `World`, which launches `Hud` in parallel (own unzoomed camera). Network objects are passed as scene data, no globals. **Don't name scene members after `Phaser.Scene` properties** (`input`, `data`, `cameras`, `time`, `events`, `add`, ...) — it silently overrides them.
- **`net/GameClient.ts`**: owns `DbConnection`; login/register is a port of `web_client/src/app.ts`. Two-stage subscription: `player` + `login_attempt` unfiltered on connect; `npc`/`world_meta`/`world_tile` filtered to the player's `mapId` in `enterWorld`. Forwards `world_tile` updates so editor terrain edits show live.
- **`net/WorldSession.ts`**: map-scoped state + actions (`step`, `collectQi`, `breakthrough`, `attack`), changes via a typed `Emitter`. Reducer promises resolve *after* the resulting row diffs are in the cache, so outcomes are read from table state right after `await`.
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
- `editor.ts` + `editor.html`: unlock via `editorLogin`, then `world_meta` unfiltered for the map dropdown; per-map `npc`/`player` subscriptions, filtered again by `mapId` on read. Tools: Terrain (`editTile`), NPC (create/move/delete), Spieler (move/delete only).
