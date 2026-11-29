using SpacetimeDB;
using System;
using System.Collections.Generic;

public static partial class Module
{
    private const int WELT_BREITE   = 256;
    private const int WELT_HOEHE    = 256;
    private const int SEED          = 42;
    private const float SCALE       = 0.035f;
    private const int OKTAVEN       = 6;
    private const float PERSISTENZ  = 0.5f;
    private const float LACUNARITY  = 2.0f;
    private const float WASSER_ANTEIL = 0.30f;
    private const ulong QI_PRO_SAMMELN = 10;
    private const ushort SPIELER_HP_START       = 100;
    private const ushort SPIELER_HP_PRO_STUFE   = 20;  // HpMaximum-Zuwachs pro gelungenem Durchbruch
    private static readonly float[] LAND_SHARES = { 0.08f, 0.25f, 0.30f, 0.25f, 0.12f };

    public enum Biom : byte
    {
        Wasser  = 0,
        Strand  = 1,
        Ebene   = 2,
        Wald    = 3,
        Berg    = 4,
        Schnee  = 5
    }

    // TileId ist ein globaler Schlüssel = (MapId << 32) | (x + y*Breite), siehe WorldTileId() -
    // damit bleibt die Kachel-Suche ein einfacher Einzelspalten-.Find() (O(1)) über mehrere
    // Karten hinweg, ohne auf einen mehrspaltigen Index angewiesen zu sein (dessen
    // Abfrage-Syntax in diesem SpacetimeDB-SDK nirgends dokumentiert ist).
    [SpacetimeDB.Table(Accessor = "WorldTile", Public = true)]
    public partial struct WorldTile
    {
        [PrimaryKey] public ulong TileId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public short  X;
        public short  Y;
        public byte   BiomTyp;
        public float  NoiseWert;
        public byte   KraeuterMenge;
        public byte   SpiritStones;
        public byte   Holz;
        public byte   Erz;
    }

    // Eine Zeile pro Karte (nicht mehr Singleton) - MapId ist zugleich die Karten-ID.
    [SpacetimeDB.Table(Accessor = "WorldMeta", Public = true)]
    public partial struct WorldMeta
    {
        [PrimaryKey] [AutoInc] public uint MapId;
        public string Name;
        public bool   Generiert;
        public int    Seed;
        public short  Breite;
        public short  Hoehe;
        public float  WasserAnteil;
        public float  Skala;
    }

    // Zeiger-Singleton (Id immer 0), analog zu EditorSecret: welche Karte neue
    // Registrierungen bekommen. "Genau eine Zeile true" ist über [Unique] auf einem bool
    // nicht ausdrückbar, daher ein separater Zeiger statt einer IstStandard-Spalte auf WorldMeta.
    [SpacetimeDB.Table(Accessor = "StandardMap", Public = true)]
    public partial struct StandardMap
    {
        [PrimaryKey] public uint Id; // immer 0
        public uint MapId;
    }

    [SpacetimeDB.Table(Accessor = "Player", Public = true)]
    public partial struct Player
    {
        [PrimaryKey] public ulong PlayerId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public string Name;
        public ulong  Qi;
        public ulong  QiMaximum;
        public byte   Stufe;
        public float  PosX;
        public float  PosY;
        public ushort Hp;
        public ushort HpMaximum;
        public uint   Tode;      // zählt Tode hoch - Clients erkennen daran Tod+Respawn (Hp allein wäre mehrdeutig)
        public bool   Online;    // Register/Login -> true, ClientDisconnected -> false; NPCs nehmen nur Online-Spieler wahr
    }

    // Not Public: password hashes must never be readable via the public SQL/subscription
    // interface (they're the sole login credential - no server-side salting, see Register).
    [SpacetimeDB.Table(Accessor = "Credential")]
    public partial struct Credential
    {
        [PrimaryKey] public ulong PlayerId;
        public string PasswordHash;
    }

    // Public, but deliberately carries no secret: only a pass/fail bit per PlayerId so the
    // client can observe whether its own Login call matched, without ever reading a hash back.
    [SpacetimeDB.Table(Accessor = "LoginAttempt", Public = true)]
    public partial struct LoginAttempt
    {
        [PrimaryKey] public ulong PlayerId;
        public bool Success;
    }

    // Not Public, singleton (Id always 0): the map-editor password hash. Set once via
    // SetEditorPassword (meant to be called from the CLI right after publish, never from
    // web_client JS/git) - deliberately kept out of source control, unlike every other
    // "secret" in this POC.
    [SpacetimeDB.Table(Accessor = "EditorSecret")]
    public partial struct EditorSecret
    {
        [PrimaryKey] public uint Id;
        public string PasswordHash;
    }

    // Public, but carries no secret: just whether this caller's Identity is currently
    // authorized to call EditTile. Keyed by the raw Identity (not the hashed PlayerId used
    // for Player/Credential) since editor.html has no registered player to key off of.
    [SpacetimeDB.Table(Accessor = "EditorSession", Public = true)]
    public partial struct EditorSession
    {
        [PrimaryKey] public Identity Owner;
        public bool Authorized;
    }

    // Not Public: purely an internal identity->playerId link so a relogin from a new
    // connection (new browser tab/device, different Identity) can act as the target
    // account. Written only by Register (to your own new row) or by Login after a
    // successful password check - a client can never bind itself to an arbitrary
    // PlayerId without knowing the password. See SenderPlayerId.
    [SpacetimeDB.Table(Accessor = "PlayerSession")]
    public partial struct PlayerSession
    {
        [PrimaryKey] public Identity Identity;
        public ulong PlayerId;
    }

    [SpacetimeDB.Reducer(ReducerKind.Init)]
    public static void Init(ReducerContext ctx)
    {
        if (ctx.Db.WorldMeta.Iter().Any())
        {
            Log.Info("Welt(en) bereits vorhanden – überspringe.");
            return;
        }

        Log.Info($"Starte Weltgenerierung {WELT_BREITE}x{WELT_HOEHE} mit Seed {SEED}...");
        var meta = ctx.Db.WorldMeta.Insert(new WorldMeta
        {
            MapId        = 0, // AutoInc
            Name         = "Standardwelt",
            Generiert    = false,
            Seed         = SEED,
            Breite       = WELT_BREITE,
            Hoehe        = WELT_HOEHE,
            WasserAnteil = WASSER_ANTEIL,
            Skala        = SCALE
        });
        WeltGenerieren(ctx, meta.MapId, SEED, WASSER_ANTEIL, SCALE);
        NpcsPlatzieren(ctx, meta.MapId);
        meta.Generiert = true;
        ctx.Db.WorldMeta.MapId.Update(meta);
        ctx.Db.StandardMap.Insert(new StandardMap { Id = 0, MapId = meta.MapId });
        NpcTimerAnlegen(ctx);
        Log.Info("Weltgenerierung abgeschlossen!");
    }

    // Verbindung weg -> der daran gebundene Spieler gilt als offline (NPCs ignorieren ihn).
    // Bekannte Grenze: ist derselbe Account in zwei Tabs eingeloggt, setzt schon das Schließen
    // des ersten ihn offline - bis zum nächsten Login. Gibt es kein PlayerSession-Binding (z. B.
    // ein Editor-Tab), passiert nichts.
    [SpacetimeDB.Reducer(ReducerKind.ClientDisconnected)]
    public static void ClientGetrennt(ReducerContext ctx)
    {
        ctx.Db.NpcEinblick.Beobachter.Delete(ctx.Sender); // Editor-Beobachtung endet mit der Verbindung
        var session = ctx.Db.PlayerSession.Identity.Find(ctx.Sender);
        if (session == null) return;
        var player = ctx.Db.Player.PlayerId.Find(session.Value.PlayerId);
        if (player == null || !player.Value.Online) return;
        var p = player.Value;
        p.Online = false;
        ctx.Db.Player.PlayerId.Update(p);
    }

    // Resolves the PlayerId this connection is currently allowed to act as. A successful
    // Register or Login writes a PlayerSession row binding ctx.Sender to that PlayerId
    // (see those reducers) - checked first so a relogin from a fresh Identity (new tab,
    // cleared session, different device) actually works, not just a hash match on the
    // connecting Identity itself. Falls back to the raw hash for rows created before this
    // fix / Identities that only ever registered and never needed a PlayerSession lookup;
    // still safe, since that hash is still only ever *their own* PlayerId.
    private static ulong SenderPlayerId(ReducerContext ctx)
    {
        var session = ctx.Db.PlayerSession.Identity.Find(ctx.Sender);
        if (session != null) return session.Value.PlayerId;
        return (ulong)Math.Abs(ctx.Sender.GetHashCode());
    }

    // Globaler WorldTile-Schlüssel über mehrere Karten hinweg, siehe WorldTile-Kommentar oben.
    private static ulong WorldTileId(uint mapId, int x, int y) =>
        ((ulong)mapId << 32) | (uint)(x + y * WELT_BREITE);

    // Einzige Quelle der Wahrheit für "kann hier etwas stehen": kein Wasser/Berg (BiomBegehbar)
    // und kein fertiges Hütten-/Lagergebäude (GebaeudeBlockiert, Sippen.cs). Genutzt von
    // UpdatePosition und SpawnPunkt; die NPC-Ticks prüfen dieselbe Regel über den Biom-Cache
    // (Begehbar, Npcs.cs). Eine nicht existente Kachel gilt als begehbar.
    private static bool IstBegehbar(ReducerContext ctx, uint mapId, int x, int y)
    {
        ulong key = WorldTileId(mapId, x, y);
        var gebaeude = ctx.Db.Gebaeude.TileKey.Find(key);
        if (gebaeude != null && GebaeudeBlockiert(gebaeude.Value)) return false;
        var tile = ctx.Db.WorldTile.TileId.Find(key);
        return tile == null || BiomBegehbar(tile.Value.BiomTyp);
    }

    // Die eigentliche Regel - auch vom Biom-Cache der NPC-Ticks (Npcs.cs, Begehbar) genutzt.
    private static bool BiomBegehbar(byte biom) => biom != (byte)Biom.Wasser && biom != (byte)Biom.Berg;

    // Spawnpunkt für neue Spieler: das nächste begehbare Feld zur Kartenmitte, gesucht in
    // wachsenden Chebyshev-Ringen (Radius 0, 1, 2, ...) - deterministisch, damit alle Spieler
    // einer Karte am selben Punkt starten. Die Kartenmitte (128,128) ist bei SEED=42 Wasser,
    // ein fester Spawn dort ließ neue Spieler in einem unbegehbaren Feld festsitzen.
    // Findet sich gar nichts Begehbares (nur Wasser/Berg), bleibt es bei der Mitte.
    private static (int X, int Y) SpawnPunkt(ReducerContext ctx, uint mapId)
    {
        int mx = WELT_BREITE / 2, my = WELT_HOEHE / 2;
        int maxRadius = Math.Max(WELT_BREITE, WELT_HOEHE);
        for (int r = 0; r < maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue; // nur der Ringrand
                int x = mx + dx, y = my + dy;
                if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) continue;
                if (IstBegehbar(ctx, mapId, x, y)) return (x, y);
            }
        }
        return (mx, my);
    }

    // Ob ctx.Sender aktuell für Editor-Reducer (EditTile, KarteErstellen, Npc-/Spieler-CRUD)
    // freigeschaltet ist - separater Autorisierungskanal von SenderPlayerId, siehe EditorLogin.
    private static bool EditorAuthorized(ReducerContext ctx)
    {
        var session = ctx.Db.EditorSession.Owner.Find(ctx.Sender);
        return session != null && session.Value.Authorized;
    }

    [SpacetimeDB.Reducer]
    public static void Register(ReducerContext ctx, string name, string passwordHash)
    {
        var playerId = SenderPlayerId(ctx);
        if (ctx.Db.Player.PlayerId.Find(playerId) != null)
        {
            Log.Info("Spieler bereits registriert.");
            return;
        }

        foreach (var existing in ctx.Db.Player.Iter())
        {
            if (existing.Name != name) continue;
            Log.Info($"Name bereits vergeben: {name}");
            return;
        }

        var standard = ctx.Db.StandardMap.Id.Find(0);
        if (standard == null)
        {
            Log.Warn("Kein Standard-Kartenzeiger gesetzt - Registrierung abgelehnt.");
            return;
        }

        var (spawnX, spawnY) = SpawnPunkt(ctx, standard.Value.MapId);
        ctx.Db.Player.Insert(new Player
        {
            PlayerId  = playerId,
            MapId     = standard.Value.MapId,
            Name      = name,
            Qi        = 0,
            QiMaximum = 100,
            Stufe     = 0,
            PosX      = spawnX,
            PosY      = spawnY,
            Hp        = SPIELER_HP_START,
            HpMaximum = SPIELER_HP_START,
            Tode      = 0,
            Online    = true
        });
        ctx.Db.Credential.Insert(new Credential { PlayerId = playerId, PasswordHash = passwordHash });
        ctx.Db.PlayerSession.Insert(new PlayerSession { Identity = ctx.Sender, PlayerId = playerId });
        Log.Info($"Neuer Kultivator: {name}");
    }

    [SpacetimeDB.Reducer]
    public static void Login(ReducerContext ctx, string name, string passwordHash)
    {
        foreach (var player in ctx.Db.Player.Iter())
        {
            if (player.Name != name) continue;

            var cred = ctx.Db.Credential.PlayerId.Find(player.PlayerId);
            bool success = cred != null && cred.Value.PasswordHash == passwordHash;

            if (ctx.Db.LoginAttempt.PlayerId.Find(player.PlayerId) != null)
                ctx.Db.LoginAttempt.PlayerId.Update(new LoginAttempt { PlayerId = player.PlayerId, Success = success });
            else
                ctx.Db.LoginAttempt.Insert(new LoginAttempt { PlayerId = player.PlayerId, Success = success });

            if (success)
            {
                // Binds *this* connection's Identity to the target account, so subsequent
                // action reducers (UpdatePosition/QiSammeln/Durchbruch) resolve to the
                // right PlayerId even from a brand-new Identity - this is what actually
                // makes a relogin from a new tab/device/session work.
                if (ctx.Db.PlayerSession.Identity.Find(ctx.Sender) != null)
                    ctx.Db.PlayerSession.Identity.Update(new PlayerSession { Identity = ctx.Sender, PlayerId = player.PlayerId });
                else
                    ctx.Db.PlayerSession.Insert(new PlayerSession { Identity = ctx.Sender, PlayerId = player.PlayerId });

                var p = player;
                p.Online = true;
                ctx.Db.Player.PlayerId.Update(p);
            }

            Log.Info(success ? $"Login erfolgreich: {name}" : $"Falsches Passwort für: {name}");
            return;
        }
        Log.Warn($"Spieler nicht gefunden: {name}");
    }

    [SpacetimeDB.Reducer]
    public static void UpdatePosition(ReducerContext ctx, float x, float y)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;

        var p = player.Value;
        float ix = Math.Clamp(x, 0, WELT_BREITE - 1);
        float iy = Math.Clamp(y, 0, WELT_HOEHE - 1);
        // Nur ein Feld pro Aufruf (auch diagonal): verhindert Teleport-Cheats und verwirft
        // Schritte, die noch vor einem Tod/Respawn abgeschickt wurden - die sind von der
        // neuen Position aus nicht mehr benachbart. Beide Clients senden ohnehin Einzelschritte.
        if (Math.Abs((int)ix - (int)p.PosX) > 1 || Math.Abs((int)iy - (int)p.PosY) > 1) return;
        if (!IstBegehbar(ctx, p.MapId, (int)ix, (int)iy)) return;

        p.PosX = ix;
        p.PosY = iy;
        ctx.Db.Player.PlayerId.Update(p);
    }

    // Meant to be called exactly once from the CLI right after `spacetime publish`
    // (`spacetime call <db> set_editor_password <sha256-hex-of-your-chosen-password>`),
    // never from the web client - that's what keeps the actual secret out of git and off
    // the wire except for that one deployer-initiated call. No-ops if already set, so a
    // stray/malicious call can't overwrite an existing password.
    [SpacetimeDB.Reducer]
    public static void SetEditorPassword(ReducerContext ctx, string passwordHash)
    {
        if (ctx.Db.EditorSecret.Id.Find(0) != null)
        {
            Log.Warn("Editor-Passwort ist bereits gesetzt, Aufruf ignoriert.");
            return;
        }
        ctx.Db.EditorSecret.Insert(new EditorSecret { Id = 0, PasswordHash = passwordHash });
        Log.Info("Editor-Passwort gesetzt.");
    }

    [SpacetimeDB.Reducer]
    public static void EditorLogin(ReducerContext ctx, string passwordHash)
    {
        var secret = ctx.Db.EditorSecret.Id.Find(0);
        bool authorized = secret != null && secret.Value.PasswordHash == passwordHash;

        if (ctx.Db.EditorSession.Owner.Find(ctx.Sender) != null)
            ctx.Db.EditorSession.Owner.Update(new EditorSession { Owner = ctx.Sender, Authorized = authorized });
        else
            ctx.Db.EditorSession.Insert(new EditorSession { Owner = ctx.Sender, Authorized = authorized });
    }

    [SpacetimeDB.Reducer]
    public static void EditTile(ReducerContext ctx, uint mapId, short x, short y, byte biomTyp,
        byte kraeuterMenge, byte spiritStones, byte holz, byte erz)
    {
        if (!EditorAuthorized(ctx)) return;

        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (biomTyp > (byte)Biom.Schnee) return;

        var tile = ctx.Db.WorldTile.TileId.Find(WorldTileId(mapId, x, y));
        if (tile == null) return;
        var t = tile.Value;
        bool biomGeaendert = t.BiomTyp != biomTyp;
        bool kraeuterGeaendert = t.KraeuterMenge != kraeuterMenge;
        t.BiomTyp       = biomTyp;
        t.KraeuterMenge = kraeuterMenge;
        t.SpiritStones  = spiritStones;
        t.Holz          = holz;
        t.Erz           = erz;
        ctx.Db.WorldTile.TileId.Update(t);
        ctx.Db.Erholung.TileId.Delete(t.TileId); // Editor-Gelände ist gewollt, keine Rückverwandlung
        ctx.Db.Schonung.TileId.Delete(t.TileId);
        int idx = x + y * WELT_BREITE; // Terrain-Cache der NPC-Ticks nachziehen
        TerrainCachePatchen(ctx, mapId,
            biomGeaendert ? new List<(int, byte)> { (idx, biomTyp) } : null,
            kraeuterGeaendert ? new List<(int, byte)> { (idx, kraeuterMenge) } : null);
    }

    // Editor: Rechteck (x0..x1, y0..y1, inklusive, beliebige Ecken) auf ein Biom mit festen
    // Ressourcen setzen - wie EditTile, aber für große Flächen in einer Transaktion (eine ganze
    // Karte dauert wenige Sekunden). Offene Nachwuchs-Einträge der Kacheln werden gelöscht, damit
    // die gesetzten Mengen nicht gleich wieder anwachsen.
    [SpacetimeDB.Reducer]
    public static void KachelRechteckSetzen(ReducerContext ctx, uint mapId, short x0, short y0, short x1, short y1,
        byte biomTyp, byte kraeuterMenge, byte spiritStones, byte holz, byte erz)
    {
        if (!EditorAuthorized(ctx)) return;
        if (biomTyp > (byte)Biom.Schnee) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;

        int xa = Math.Clamp((int)Math.Min(x0, x1), 0, WELT_BREITE - 1), xb = Math.Clamp((int)Math.Max(x0, x1), 0, WELT_BREITE - 1);
        int ya = Math.Clamp((int)Math.Min(y0, y1), 0, WELT_HOEHE - 1), yb = Math.Clamp((int)Math.Max(y0, y1), 0, WELT_HOEHE - 1);
        int gesetzt = 0;
        for (int y = ya; y <= yb; y++)
        for (int x = xa; x <= xb; x++)
        {
            ulong id = WorldTileId(mapId, x, y);
            var tile = ctx.Db.WorldTile.TileId.Find(id);
            if (tile == null) continue;
            var t = tile.Value;
            if (t.BiomTyp == biomTyp && t.KraeuterMenge == kraeuterMenge && t.SpiritStones == spiritStones
                && t.Holz == holz && t.Erz == erz) continue;
            t.BiomTyp       = biomTyp;
            t.KraeuterMenge = kraeuterMenge;
            t.SpiritStones  = spiritStones;
            t.Holz          = holz;
            t.Erz           = erz;
            ctx.Db.WorldTile.TileId.Update(t);
            ctx.Db.Nachwuchs.TileId.Delete(id);
            ctx.Db.Erholung.TileId.Delete(id);
            ctx.Db.Schonung.TileId.Delete(id);
            gesetzt++;
        }
        if (gesetzt > 0) TerrainVersionErhoehen(ctx, mapId); // Terrain-Cache (Biom + Kräuter) neu laden
        Log.Info($"Karte {mapId}: Editor setzt {gesetzt} Kacheln ({xa},{ya})-({xb},{yb}) auf {(Biom)biomTyp}.");
    }

    // Editor: jeder Strand ohne Wasser im Umkreis STRAND_WASSER_RADIUS wird sofort Ebene (ohne
    // Kräuter, die wachsen normal nach) - für Strand, der vor der Erholungsregel verödet ist, und
    // breite Strände aus der Weltgenerierung. Küstenstrand bleibt. Die neue Ebene ist geschont
    // (Schonung) wie erholter Strand.
    [SpacetimeDB.Reducer]
    public static void StrandZuEbene(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        long jetzt = SimJetzt(ctx);
        var biome = BiomKarte(ctx, mapId);
        var ziele = new List<WorldTile>();
        foreach (var t in ctx.Db.WorldTile.MapId.Filter(mapId))
            if (t.BiomTyp == (byte)Biom.Strand && !WasserInNaehe(biome, t.X, t.Y)) ziele.Add(t);
        var aenderungen = new List<(int Idx, byte Biom)>();
        var kraeuter = new List<(int Idx, byte Menge)>();
        foreach (var alt in ziele)
        {
            var t = alt;
            t.BiomTyp = (byte)Biom.Ebene;
            t.KraeuterMenge = 0;
            ctx.Db.WorldTile.TileId.Update(t);
            ctx.Db.Erholung.TileId.Delete(t.TileId);
            if (ctx.Db.Schonung.TileId.Find(t.TileId) == null) ctx.Db.Schonung.Insert(new Schonung { TileId = t.TileId });
            NachwachsenPlanen(ctx, t.TileId, jetzt);
            aenderungen.Add((t.X + t.Y * WELT_BREITE, t.BiomTyp));
            if (alt.KraeuterMenge != 0) kraeuter.Add((t.X + t.Y * WELT_BREITE, 0));
        }
        TerrainCachePatchen(ctx, mapId, aenderungen, kraeuter);
        Log.Info($"Karte {mapId}: Editor macht {ziele.Count} Strandkacheln abseits des Wassers zu Ebene.");
    }

    // Editor: entfernt alle NPCs einer Karte samt Sippen, Siedlungen, Gebäuden, Ruf-Einträgen
    // dieser Sippen und Beobachtungszeilen. Spieler und Gelände bleiben.
    [SpacetimeDB.Reducer]
    public static void KarteLeeren(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;

        var npcs = new List<ulong>();
        foreach (var n in ctx.Db.Npc.MapId.Filter(mapId)) npcs.Add(n.NpcId);
        foreach (var id in npcs) NpcEntfernen(ctx, id);

        var sippen = new HashSet<ulong>();
        foreach (var s in ctx.Db.Sippe.MapId.Filter(mapId)) sippen.Add(s.SippeId);
        foreach (var id in sippen) ctx.Db.Sippe.SippeId.Delete(id);

        var siedlungen = new List<ulong>();
        foreach (var s in ctx.Db.Siedlung.MapId.Filter(mapId)) siedlungen.Add(s.SiedlungId);
        foreach (var id in siedlungen) ctx.Db.Siedlung.SiedlungId.Delete(id);

        var gebaeude = new List<ulong>();
        foreach (var g in ctx.Db.Gebaeude.MapId.Filter(mapId)) gebaeude.Add(g.GebaeudeId);
        foreach (var id in gebaeude) ctx.Db.Gebaeude.GebaeudeId.Delete(id);

        var rufe = new List<ulong>();
        foreach (var r in ctx.Db.Ruf.Iter()) if (sippen.Contains(r.SippeId)) rufe.Add(r.RufId);
        foreach (var id in rufe) ctx.Db.Ruf.RufId.Delete(id);

        var einblicke = new List<Identity>();
        foreach (var e in ctx.Db.NpcEinblick.Iter()) if (e.MapId == mapId) einblicke.Add(e.Beobachter);
        foreach (var id in einblicke) ctx.Db.NpcEinblick.Beobachter.Delete(id);

        Log.Info($"Karte {mapId}: Editor leert die Karte ({npcs.Count} NPCs, {sippen.Count} Sippen, " +
                 $"{siedlungen.Count} Siedlungen, {gebaeude.Count} Gebäude entfernt).");
    }

    [SpacetimeDB.Reducer]
    public static void QiSammeln(ReducerContext ctx)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;
        var p = player.Value;
        p.Qi  = Math.Min(p.Qi + QI_PRO_SAMMELN, p.QiMaximum);
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void Durchbruch(ReducerContext ctx)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;
        var p = player.Value;
        if (p.Qi < p.QiMaximum) return;

        float[] chancen = { 0.85f, 0.60f, 0.35f, 0.15f };
        float chance    = p.Stufe < chancen.Length ? chancen[p.Stufe] : 0.10f;
        bool erfolg     = new Random().NextDouble() < chance;

        if (erfolg)
        {
            p.Stufe++;
            p.QiMaximum = (ulong)(p.QiMaximum * 1.5);
            p.Qi        = 0;
            p.HpMaximum = (ushort)Math.Min(p.HpMaximum + SPIELER_HP_PRO_STUFE, ushort.MaxValue);
            p.Hp        = p.HpMaximum;
            Log.Info($"{p.Name} Durchbruch! Stufe {p.Stufe}");
        }
        else
        {
            p.Qi = p.QiMaximum / 2;
            Log.Info($"{p.Name} Durchbruch fehlgeschlagen.");
        }
        ctx.Db.Player.PlayerId.Update(p);
    }

    // Erstellt eine neue Karte (Terrain + NPC-Population) mit editierbaren Kernparametern.
    // Generiert inline über alle 65536 Kacheln - spürbar langsamer als ein normaler
    // Reducer-Call (Sekunden, nicht Millisekunden); Editor-UI sollte dafür einen
    // Busy-State zeigen statt ein sofortiges Ergebnis anzunehmen.
    [SpacetimeDB.Reducer]
    public static void KarteErstellen(ReducerContext ctx, string name, int seed, float wasserAnteil, float skala)
    {
        if (!EditorAuthorized(ctx)) return;
        if (wasserAnteil < 0f || wasserAnteil > 1f || skala <= 0f) return;

        var meta = ctx.Db.WorldMeta.Insert(new WorldMeta
        {
            MapId        = 0, // AutoInc
            Name         = name,
            Generiert    = false,
            Seed         = seed,
            Breite       = WELT_BREITE,
            Hoehe        = WELT_HOEHE,
            WasserAnteil = wasserAnteil,
            Skala        = skala
        });
        WeltGenerieren(ctx, meta.MapId, seed, wasserAnteil, skala);
        NpcsPlatzieren(ctx, meta.MapId);
        meta.Generiert = true;
        ctx.Db.WorldMeta.MapId.Update(meta);
        Log.Info($"Neue Karte erstellt: {name} (#{meta.MapId})");
    }

    [SpacetimeDB.Reducer]
    public static void KarteAlsStandardSetzen(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        ctx.Db.StandardMap.Id.Update(new StandardMap { Id = 0, MapId = mapId });
    }

    // Bewusste, dokumentierte Ausnahme von "nie client-gelieferte playerId annehmen": die
    // Autorisierung läuft hier über den separaten EditorSession-Kanal (nicht über die
    // Spieler-Identität selbst) - analog dazu, wie EditTile bereits beliebige WorldTile-Zeilen
    // ändern darf. Keine Wiederholung der ursprünglichen, längst gefixten
    // Impersonations-Lücke (die betraf normale Gameplay-Reducer ganz ohne separate Autorisierung).
    [SpacetimeDB.Reducer]
    public static void SpielerVerschieben(ReducerContext ctx, ulong playerId, float x, float y)
    {
        if (!EditorAuthorized(ctx)) return;
        var player = ctx.Db.Player.PlayerId.Find(playerId);
        if (player == null) return;

        var p = player.Value;
        p.PosX = Math.Clamp(x, 0, WELT_BREITE - 1);
        p.PosY = Math.Clamp(y, 0, WELT_HOEHE - 1);
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void SpielerLoeschen(ReducerContext ctx, ulong playerId)
    {
        if (!EditorAuthorized(ctx)) return;
        ctx.Db.Player.PlayerId.Delete(playerId);
        ctx.Db.Credential.PlayerId.Delete(playerId);
        foreach (var session in ctx.Db.PlayerSession.Iter())
        {
            if (session.PlayerId != playerId) continue;
            ctx.Db.PlayerSession.Identity.Delete(session.Identity);
            break;
        }
    }

    private static void WeltGenerieren(ReducerContext ctx, uint mapId, int seed, float wasserAnteil, float skala)
    {
        int[] perm = BuildPerm(seed);

        float[] rohdaten = new float[WELT_BREITE * WELT_HOEHE];
        float min = float.MaxValue, max = float.MinValue;

        for (int y = 0; y < WELT_HOEHE; y++)
        for (int x = 0; x < WELT_BREITE; x++)
        {
            float v = OctaveNoise(perm, x * skala, y * skala, OKTAVEN, PERSISTENZ, LACUNARITY);
            rohdaten[x + y * WELT_BREITE] = v;
            if (v < min) min = v;
            if (v > max) max = v;
        }

        float range = max - min;
        for (int i = 0; i < rohdaten.Length; i++)
            rohdaten[i] = (rohdaten[i] - min) / range;

        float[] sortiert = (float[])rohdaten.Clone();
        Array.Sort(sortiert);
        float wasserSchwelle = sortiert[(int)(wasserAnteil * sortiert.Length)];

        float[] landSchwellen = new float[LAND_SHARES.Length];
        float kumulativ = 0f;
        for (int i = 0; i < LAND_SHARES.Length; i++)
        {
            kumulativ += LAND_SHARES[i];
            float quantil = wasserAnteil + (1f - wasserAnteil) * kumulativ;
            int idx = (int)(quantil * (sortiert.Length - 1));
            idx = Math.Clamp(idx, 0, sortiert.Length - 1);
            landSchwellen[i] = sortiert[idx];
        }

        var rng = new Random(seed + 1);

        for (int y = 0; y < WELT_HOEHE; y++)
        for (int x = 0; x < WELT_BREITE; x++)
        {
            float v    = rohdaten[x + y * WELT_BREITE];
            Biom  biom = BiomBestimmen(v, wasserSchwelle, landSchwellen);

            ctx.Db.WorldTile.Insert(new WorldTile
            {
                TileId         = WorldTileId(mapId, x, y),
                MapId          = mapId,
                X              = (short)x,
                Y              = (short)y,
                BiomTyp        = (byte)biom,
                NoiseWert      = v,
                KraeuterMenge  = RessourceMenge(rng, biom, Biom.Wald, 0, 8),
                SpiritStones   = RessourceMenge(rng, biom, Biom.Berg, 0, 5),
                Holz           = RessourceMenge(rng, biom, Biom.Wald, 0, 6),
                Erz            = RessourceMenge(rng, biom, Biom.Berg, 0, 4)
            });
        }
    }

    private static Biom BiomBestimmen(float v, float wasser, float[] land)
    {
        if (v <= wasser)  return Biom.Wasser;
        if (v <= land[0]) return Biom.Strand;
        if (v <= land[1]) return Biom.Ebene;
        if (v <= land[2]) return Biom.Wald;
        if (v <= land[3]) return Biom.Berg;
        return Biom.Schnee;
    }

    private static byte RessourceMenge(Random rng, Biom biom, Biom zielBiom, int min, int max)
    {
        if (biom == zielBiom)
            return (byte)rng.Next(min + max / 2, max + 1);
        if (biom == Biom.Wasser || biom == Biom.Schnee)
            return 0;
        return (byte)rng.Next(min, max / 3 + 1);
    }

    private static int[] BuildPerm(int seed)
    {
        int[] p = new int[256];
        for (int i = 0; i < 256; i++) p[i] = i;

        var rng = new Random(seed);
        for (int i = 255; i > 0; i--)
        {
            int j   = rng.Next(i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }

        int[] perm = new int[512];
        for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
        return perm;
    }

    private static float Fade(float t) =>
        t * t * t * (t * (t * 6 - 15) + 10);

    private static float Lerp(float a, float b, float t) =>
        a + t * (b - a);

    private static float Grad(int hash, float x, float y)
    {
        int h = hash & 7;
        float u = h < 4 ? x : y;
        float v = h < 4 ? y : x;
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    private static float Noise2D(int[] perm, float x, float y)
    {
        int xi = (int)Math.Floor(x) & 255;
        int yi = (int)Math.Floor(y) & 255;
        float xf = x - (float)Math.Floor(x);
        float yf = y - (float)Math.Floor(y);
        float u  = Fade(xf);
        float v  = Fade(yf);

        int aa = perm[perm[xi]     + yi];
        int ab = perm[perm[xi]     + yi + 1];
        int ba = perm[perm[xi + 1] + yi];
        int bb = perm[perm[xi + 1] + yi + 1];

        return Lerp(
            Lerp(Grad(aa, xf,     yf    ), Grad(ba, xf - 1, yf    ), u),
            Lerp(Grad(ab, xf,     yf - 1), Grad(bb, xf - 1, yf - 1), u),
            v
        );
    }

    private static float OctaveNoise(int[] perm, float x, float y,
        int oktaven, float persistenz, float lacunarity)
    {
        float wert      = 0f;
        float amplitude = 1f;
        float frequenz  = 1f;
        float maxWert   = 0f;

        for (int i = 0; i < oktaven; i++)
        {
            wert    += Noise2D(perm, x * frequenz, y * frequenz) * amplitude;
            maxWert += amplitude;
            amplitude *= persistenz;
            frequenz  *= lacunarity;
        }
        return wert / maxWert;
    }
}
