using SpacetimeDB;
using System;
using System.Collections.Generic;

public static partial class Module
{
    private const int WELT_BREITE   = 256;
    private const int WELT_HOEHE    = 256;
    private const ulong QI_PRO_SAMMELN = 10; // pro Klick bei QiFaktor 1 (Begabung 50, Stufe 0), siehe Kultivierung.cs
    private const ushort SPIELER_HP_START       = 100;
    private const ushort SPIELER_HP_PRO_STUFE   = 20;  // HpMaximum-Zuwachs pro gelungenem Durchbruch

    public enum Biom : byte
    {
        Wasser  = 0,
        Strand  = 1,
        Ebene   = 2,
        Wald    = 3,
        Berg    = 4,
        Schnee  = 5,
        Wueste  = 6,
        Sumpf   = 7
    }
    private const byte BIOM_MAX = (byte)Biom.Sumpf; // höchster gültiger Biom-Wert

    // Jede Kachel hat ein Biom (Generatorwert: aus welcher Landschaft sie stammt, ändert sich im
    // Spiel nicht) und einen Boden. Der Boden bestimmt Begehbarkeit (BodenBegehbar) und Ressourcen
    // (KRAEUTER_MAX/HOLZ_MAX in Npcs.cs); Überweidung und Editor ändern nur ihn.
    public enum Boden : byte
    {
        Wasser    = 0,
        Sand      = 1, // Strand und Wüste
        Gras      = 2,
        Waldboden = 3,
        Fels      = 4,
        Schnee    = 5,
        Schlamm   = 6,
        Erde      = 7, // kahlgefressenes Gras, wird wieder Gras (BodenErholen)
        Hasenbau  = 8, // von einer Hasenherde auf Gras gegraben (Npcs.cs, Tabelle Bau)
        Wolfsbau  = 9, // von einem Wolfsrudel auf Waldboden gegraben
        Langhaus  = 10 // von einer Menschenfamilie auf Gras gebaut, 2x1 Kacheln (NpcVerhalten.BauBreite)
    }
    private const byte BODEN_MAX = (byte)Boden.Langhaus; // höchster gültiger Boden-Wert

    // Boden, mit dem eine Kachel eines Bioms angelegt wird (Init/KarteSpeichern), indiziert nach Biom.
    private static readonly byte[] BODEN_FUER_BIOM =
    {
        (byte)Boden.Wasser,    // Wasser
        (byte)Boden.Sand,      // Strand
        (byte)Boden.Gras,      // Ebene
        (byte)Boden.Waldboden, // Wald
        (byte)Boden.Fels,      // Berg
        (byte)Boden.Schnee,    // Schnee
        (byte)Boden.Sand,      // Wüste
        (byte)Boden.Schlamm,   // Sumpf
    };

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
        public byte   BiomTyp;     // Biom (Generatorwert)
        public byte   Boden;       // Boden: Begehbarkeit und Ressourcen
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
        // Generator-Parameter (KartenParameter, Kartengenerator.cs). Mit [Default], damit das
        // Hinzufügen der Spalten bestehende Datenbanken migriert statt sie zu löschen; die
        // Defaults beschreiben die Karten des alten Generators (GeneratorVersion 1).
        [SpacetimeDB.Default((byte)6)]   public byte   Oktaven;
        [SpacetimeDB.Default(0.5)]       public double Persistenz;
        [SpacetimeDB.Default(0.0)]       public double InselFalloff;
        [SpacetimeDB.Default(0.5)]       public double Feuchtigkeit;
        [SpacetimeDB.Default((byte)0)]   public byte   Fluesse;
        [SpacetimeDB.Default((byte)1)]   public byte   GeneratorVersion; // 1 = alte Höhenbänder, 2 = Kartengenerator.cs
        // Nur diese Karte angehalten (Editor-Reducer KartePausieren, Npcs.cs): der NpcTick überspringt sie,
        // ihre Zeiten werden beim Fortsetzen um die Pausendauer verschoben. PausiertSeitUs = Spielzeit des
        // Pausenbeginns (die "stehende Uhr" der Karte, KartenJetzt).
        [SpacetimeDB.Default(false)]     public bool   Pausiert;
        [SpacetimeDB.Default(0L)]        public long   PausiertSeitUs;
    }

    private const byte GENERATOR_VERSION = 2;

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
        // Sammelbegabung 1-100 wie bei NPC-Menschen (QiFaktor). 0 = noch nicht gewürfelt (Spieler von vor dem
        // 11.12.2026) - Login und QiSammeln würfeln nach. Angehängt mit Default, damit die DB migriert.
        [SpacetimeDB.Default((byte)0)] public byte Begabung;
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

        var p = StandardParameter();
        Log.Info($"Starte Weltgenerierung {WELT_BREITE}x{WELT_HOEHE} mit Seed {p.Seed}...");
        var (kacheln, hoehen) = KarteGenerieren(p, WELT_BREITE, WELT_HOEHE);
        Log.Info($"Standardkarte generiert, Prüfsumme {KachelPruefsumme(kacheln):x8}");
        var meta = KarteAnlegen(ctx, "Standardwelt", p, kacheln, hoehen);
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

    // Einzige Quelle der Wahrheit für "kann hier etwas stehen": Boden weder Wasser noch Fels
    // (BodenBegehbar). Genutzt von UpdatePosition und SpawnPunkt; die NPC-Ticks prüfen dieselbe Regel
    // über den Terrain-Cache (Begehbar, Npcs.cs). Eine nicht existente Kachel gilt als begehbar.
    private static bool IstBegehbar(ReducerContext ctx, uint mapId, int x, int y)
    {
        var tile = ctx.Db.WorldTile.TileId.Find(WorldTileId(mapId, x, y));
        return tile == null || BodenBegehbar(tile.Value.Boden);
    }

    // Die eigentliche Regel - auch vom Terrain-Cache der NPC-Ticks (Npcs.cs, Begehbar) genutzt.
    private static bool BodenBegehbar(byte boden) => boden != (byte)Boden.Wasser && boden != (byte)Boden.Fels;

    private static byte BodenFuerBiom(byte biom) => biom < BODEN_FUER_BIOM.Length ? BODEN_FUER_BIOM[biom] : (byte)Boden.Gras;

    // Spawnpunkt für neue Spieler: das nächste begehbare Feld zur Kartenmitte, gesucht in
    // wachsenden Chebyshev-Ringen (Radius 0, 1, 2, ...) - deterministisch, damit alle Spieler
    // einer Karte am selben Punkt starten. Die Kartenmitte kann Wasser/Berg sein (beim alten
    // Generator mit Seed 42 war sie es), ein fester Spawn dort ließ neue Spieler festsitzen.
    // Findet sich gar nichts Begehbares (nur Wasser/Fels), bleibt es bei der Mitte.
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

    // Ob ctx.Sender aktuell für Editor-Reducer (EditTile, KarteSpeichern/KarteLoeschen, Npc-/Spieler-CRUD)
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
            Online    = true,
            Begabung  = BegabungWuerfeln(ctx),
        });
        ctx.Db.Credential.Insert(new Credential { PlayerId = playerId, PasswordHash = passwordHash });
        // Eine Bindung kann schon existieren und auf ein gelöschtes Konto zeigen (Altbestand vor dem
        // SpielerLoeschen-Fix) - dann überschreiben statt einfügen.
        if (ctx.Db.PlayerSession.Identity.Find(ctx.Sender) != null)
            ctx.Db.PlayerSession.Identity.Update(new PlayerSession { Identity = ctx.Sender, PlayerId = playerId });
        else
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
                if (p.Begabung == 0) p.Begabung = BegabungWuerfeln(ctx);
                SpielerQiAngleichen(ref p);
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

    // Editor: Boden und Ressourcen einer Kachel setzen. Das Biom bleibt (Generatorwert).
    [SpacetimeDB.Reducer]
    public static void EditTile(ReducerContext ctx, uint mapId, short x, short y, byte boden,
        byte kraeuterMenge, byte spiritStones, byte holz, byte erz)
    {
        if (!EditorAuthorized(ctx)) return;

        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (boden > BODEN_MAX) return;

        var tile = ctx.Db.WorldTile.TileId.Find(WorldTileId(mapId, x, y));
        if (tile == null) return;
        var t = tile.Value;
        bool bodenGeaendert = t.Boden != boden;
        bool kraeuterGeaendert = t.KraeuterMenge != kraeuterMenge;
        bool steineGeaendert = t.SpiritStones != spiritStones;
        t.Boden         = boden;
        t.KraeuterMenge = kraeuterMenge;
        t.SpiritStones  = spiritStones;
        t.Holz          = holz;
        t.Erz           = erz;
        ctx.Db.WorldTile.TileId.Update(t);
        ctx.Db.Erholung.TileId.Delete(t.TileId); // Editor-Gelände ist gewollt, keine Rückverwandlung
        ctx.Db.Schonung.TileId.Delete(t.TileId);
        if (bodenGeaendert) LandstueckeVergessen(mapId); // Begehbarkeit kann sich geändert haben
        int idx = x + y * WELT_BREITE; // Terrain-Cache der NPC-Ticks nachziehen
        TerrainCachePatchen(ctx, mapId,
            bodenGeaendert ? new List<(int, byte)> { (idx, boden) } : null,
            kraeuterGeaendert ? new List<(int, byte)> { (idx, kraeuterMenge) } : null);
        if (steineGeaendert) TerrainVersionErhoehen(ctx, mapId); // Spirit-Stone-Cache neu laden (Meditation, Entdecker)
    }

    // Editor: Rechteck (x0..x1, y0..y1, inklusive, beliebige Ecken) auf einen Boden mit festen
    // Ressourcen setzen (das Biom bleibt) - wie EditTile, aber für große Flächen in einer Transaktion (eine ganze
    // Karte dauert wenige Sekunden). Offene Nachwuchs-Einträge der Kacheln werden gelöscht, damit
    // die gesetzten Mengen nicht gleich wieder anwachsen.
    [SpacetimeDB.Reducer]
    public static void KachelRechteckSetzen(ReducerContext ctx, uint mapId, short x0, short y0, short x1, short y1,
        byte boden, byte kraeuterMenge, byte spiritStones, byte holz, byte erz)
    {
        if (!EditorAuthorized(ctx)) return;
        if (boden > BODEN_MAX) return;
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
            if (t.Boden == boden && t.KraeuterMenge == kraeuterMenge && t.SpiritStones == spiritStones
                && t.Holz == holz && t.Erz == erz) continue;
            t.Boden         = boden;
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
        if (gesetzt > 0) { TerrainVersionErhoehen(ctx, mapId); LandstueckeVergessen(mapId); } // Terrain-Cache (Boden + Kräuter) neu laden
        Log.Info($"Karte {mapId}: Editor setzt {gesetzt} Kacheln ({xa},{ya})-({xb},{yb}) auf {(Boden)boden}.");
    }

    // Editor: entfernt alle NPCs einer Karte samt Beobachtungszeilen. Spieler und Gelände bleiben.
    [SpacetimeDB.Reducer]
    public static void KarteLeeren(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        int npcs = KarteLeerenIntern(ctx, mapId);
        Log.Info($"Karte {mapId}: Editor leert die Karte ({npcs} NPCs entfernt).");
    }

    private static int KarteLeerenIntern(ReducerContext ctx, uint mapId)
    {
        var npcs = new List<ulong>();
        foreach (var n in ctx.Db.Npc.MapId.Filter(mapId)) npcs.Add(n.NpcId);
        foreach (var id in npcs) NpcEntfernen(ctx, id);
        BaueAufloesen(ctx, mapId); // ohne Tiere zerfallen alle Baue sofort
        LehenAufloesen(ctx, mapId);

        var einblicke = new List<Identity>();
        foreach (var e in ctx.Db.NpcEinblick.Iter()) if (e.MapId == mapId) einblicke.Add(e.Beobachter);
        foreach (var id in einblicke) ctx.Db.NpcEinblick.Beobachter.Delete(id);
        return npcs.Count;
    }

    // Qi-Maximum eines Spielers auf den Wert seiner Stufe bringen (Bestand von vor der Balance-Änderung am
    // 12.12.2026: ×1,5 statt ×1,1 pro Stufe). true = geändert, der Aufrufer schreibt die Zeile.
    private static bool SpielerQiAngleichen(ref Player p)
    {
        ulong soll = QiMaximumFuerStufe(p.Stufe);
        if (p.QiMaximum == soll) return false;
        p.QiMaximum = soll;
        p.Qi = Math.Min(p.Qi, soll);
        return true;
    }

    [SpacetimeDB.Reducer]
    public static void QiSammeln(ReducerContext ctx)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;
        var p = player.Value;
        if (p.Begabung == 0) p.Begabung = BegabungWuerfeln(ctx);
        SpielerQiAngleichen(ref p);
        // Begabung und Stufe bestimmen die Menge (QiFaktor, gleiche Formel wie bei NPC-Menschen), mindestens 1.
        ulong menge = Math.Max(1UL, (ulong)Math.Round(QI_PRO_SAMMELN * QiFaktor(p.Begabung, p.Stufe)));
        p.Qi  = Math.Min(p.Qi + menge, p.QiMaximum);
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void Durchbruch(ReducerContext ctx)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;
        var p = player.Value;
        if (SpielerQiAngleichen(ref p)) ctx.Db.Player.PlayerId.Update(p);
        if (p.Qi < p.QiMaximum) return;

        // Gleiche Chancen wie bei NPC-Menschen (Kultivierung.cs); ctx.Rng hält den Reducer deterministisch.
        bool erfolg = ctx.Rng.NextDouble() < DurchbruchChance(p.Stufe);

        if (erfolg)
        {
            p.Stufe++;
            p.QiMaximum = QiMaximumFuerStufe(p.Stufe);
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

    // Editor: legt eine Karte aus der Editor-Vorschau an. Der Editor generiert mit
    // web_client/src/kartengenerator.ts und schickt die fertigen Kacheln (BYTES_PRO_KACHEL pro
    // Kachel, Index x + y*Breite: Biom, Kräuter, Spirit Stones, Holz, Erz) - gespeichert wird
    // also genau, was die Vorschau gezeigt hat. Die Parameter landen nur zur Dokumentation (und
    // zum erneuten Laden in die Vorschau) in WorldMeta. Dauert Sekunden (65.536 Inserts + NPCs).
    [SpacetimeDB.Reducer]
    public static void KarteSpeichern(ReducerContext ctx, string name, KartenParameter parameter, byte[] kacheln)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        name = name.Trim();
        if (name.Length == 0 || name.Length > 64) throw new Exception("Kartenname muss 1-64 Zeichen haben.");
        if (kacheln.Length != WELT_BREITE * WELT_HOEHE * BYTES_PRO_KACHEL)
            throw new Exception($"Kacheldaten müssen {WELT_BREITE * WELT_HOEHE * BYTES_PRO_KACHEL} Bytes haben, nicht {kacheln.Length}.");
        for (int o = 0; o < kacheln.Length; o += BYTES_PRO_KACHEL)
            if (kacheln[o] > BIOM_MAX) throw new Exception($"Ungültiges Biom {kacheln[o]} an Kachel {o / BYTES_PRO_KACHEL}.");

        var meta = KarteAnlegen(ctx, name, parameter, kacheln, null);
        Log.Info($"Neue Karte gespeichert: {name} (#{meta.MapId}), Prüfsumme {KachelPruefsumme(kacheln):x8}");
    }

    // WorldMeta + alle WorldTiles, ohne NPCs. hoehen (normierte Höhe) nur, wenn der Server
    // selbst generiert hat - sonst bleibt NoiseWert 0 (wird nirgends gelesen).
    private static WorldMeta KarteAnlegen(ReducerContext ctx, string name, KartenParameter p, byte[] kacheln, double[]? hoehen)
    {
        var meta = ctx.Db.WorldMeta.Insert(new WorldMeta
        {
            MapId            = 0, // AutoInc
            Name             = name,
            Generiert        = false,
            Seed             = p.Seed,
            Breite           = WELT_BREITE,
            Hoehe            = WELT_HOEHE,
            WasserAnteil     = (float)p.WasserAnteil,
            Skala            = (float)p.Skala,
            Oktaven          = p.Oktaven,
            Persistenz       = p.Persistenz,
            InselFalloff     = p.InselFalloff,
            Feuchtigkeit     = p.Feuchtigkeit,
            Fluesse          = p.Fluesse,
            GeneratorVersion = GENERATOR_VERSION,
        });
        uint mapId = meta.MapId;
        for (int y = 0; y < WELT_HOEHE; y++)
        for (int x = 0; x < WELT_BREITE; x++)
        {
            int i = x + y * WELT_BREITE;
            int o = i * BYTES_PRO_KACHEL;
            ctx.Db.WorldTile.Insert(new WorldTile
            {
                TileId        = WorldTileId(mapId, x, y),
                MapId         = mapId,
                X             = (short)x,
                Y             = (short)y,
                BiomTyp       = kacheln[o],
                Boden         = BodenFuerBiom(kacheln[o]),
                NoiseWert     = hoehen == null ? 0f : (float)hoehen[i],
                KraeuterMenge = kacheln[o + 1],
                SpiritStones  = kacheln[o + 2],
                Holz          = kacheln[o + 3],
                Erz           = kacheln[o + 4],
            });
        }
        // Keine NPCs: eine neue Karte startet leer, Tiere setzt der Editor (Benutzerentscheidung 10.12.2026).
        meta.Generiert = true;
        ctx.Db.WorldMeta.MapId.Update(meta);
        return meta;
    }

    // Editor: löscht eine Karte vollständig - Gelände, NPCs (wie KarteLeeren), Nachwachs-/Erholungs-/Schonungs-Einträge, Ökoverlauf und WorldMeta.
    // Die Standardkarte ist geschützt. Spieler auf der Karte ziehen an den Spawnpunkt der
    // Standardkarte um (Zeilen bleiben, wie beim Logout).
    [SpacetimeDB.Reducer]
    public static void KarteLoeschen(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        var meta = ctx.Db.WorldMeta.MapId.Find(mapId);
        if (meta == null) throw new Exception($"Karte #{mapId} gibt es nicht.");
        uint standard = ctx.Db.StandardMap.Id.Find(0)?.MapId ?? 0;
        if (mapId == standard) throw new Exception("Die Standardkarte kann nicht gelöscht werden.");

        int npcs = KarteLeerenIntern(ctx, mapId);

        var (sx, sy) = SpawnPunkt(ctx, standard);
        var spieler = new List<Player>();
        foreach (var pl in ctx.Db.Player.MapId.Filter(mapId)) spieler.Add(pl);
        foreach (var pl in spieler)
        {
            var neu = pl;
            neu.MapId = standard;
            neu.PosX = sx;
            neu.PosY = sy;
            ctx.Db.Player.PlayerId.Update(neu);
        }

        var kacheln = new List<ulong>();
        foreach (var t in ctx.Db.WorldTile.MapId.Filter(mapId)) kacheln.Add(t.TileId);
        foreach (var id in kacheln) ctx.Db.WorldTile.TileId.Delete(id);

        // Diese Tabellen hängen nur über den gefalteten TileId-Schlüssel (MapId << 32) an der Karte.
        var weg = new List<ulong>();
        foreach (var r in ctx.Db.Nachwuchs.Iter()) if ((uint)(r.TileId >> 32) == mapId) weg.Add(r.TileId);
        foreach (var id in weg) ctx.Db.Nachwuchs.TileId.Delete(id);
        weg.Clear();
        foreach (var r in ctx.Db.Erholung.Iter()) if ((uint)(r.TileId >> 32) == mapId) weg.Add(r.TileId);
        foreach (var id in weg) ctx.Db.Erholung.TileId.Delete(id);
        weg.Clear();
        foreach (var r in ctx.Db.Schonung.Iter()) if ((uint)(r.TileId >> 32) == mapId) weg.Add(r.TileId);
        foreach (var id in weg) ctx.Db.Schonung.TileId.Delete(id);

        var verlauf = new List<ulong>();
        foreach (var v in ctx.Db.OekoVerlauf.MapId.Filter(mapId)) verlauf.Add(v.Id);
        foreach (var id in verlauf) ctx.Db.OekoVerlauf.Id.Delete(id);

        ctx.Db.TerrainStand.MapId.Delete(mapId);
        ctx.Db.WorldMeta.MapId.Delete(mapId);
        KartenSpeicherVergessen(mapId);
        Log.Info($"Karte {mapId} ({meta.Value.Name}) gelöscht: {kacheln.Count} Kacheln, {npcs} NPCs, " +
                 $"{spieler.Count} Spieler zur Standardkarte.");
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
        ctx.Db.LoginAttempt.PlayerId.Delete(playerId);
        // Alle Bindungen lösen: nach Relogins aus mehreren Tabs hängen mehrere Identities an demselben Konto.
        // Eine übrig gebliebene ließ Register aus diesem Tab später scheitern (PlayerSession-Insert mit
        // schon vorhandener Identity).
        var sessions = new List<Identity>();
        foreach (var session in ctx.Db.PlayerSession.Iter())
            if (session.PlayerId == playerId) sessions.Add(session.Identity);
        foreach (var identity in sessions) ctx.Db.PlayerSession.Identity.Delete(identity);
    }
}
