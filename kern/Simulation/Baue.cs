namespace Xianxia.Simulation;

// Baue (Nutzerentscheidung 08.12.2026): Nachwuchs gibt es nur am Bau der eigenen Gruppe. Hasen graben auf
// Gras, Wölfe auf Waldboden, Menschen bauen ein 2x1-Langhaus auf Gras - mit Mindestabstand BauAbstand zu
// jedem Bau derselben Art. Ersetzt die frühere Dichtebremse; begrenzt die Bestände über den Platz für Baue.
public static class Baue
{
    // Tschebyschew-Abstand von (x, y) zur nächsten Kachel des Baus ("am Bau" = höchstens BAU_RADIUS).
    public static int ChebZumBau(int x, int y, int bauX, int bauY, byte art)
    {
        int rechts = bauX + BauBreite(art) - 1;
        int dx = x < bauX ? bauX - x : x > rechts ? x - rechts : 0;
        return Math.Max(dx, Math.Abs(y - bauY));
    }

    // Tragen noch alle Kacheln des Baus seinen Boden? (Der Editor kann eine übermalt haben.)
    public static bool BauIntakt(byte[] boeden, int x, int y, byte art)
    {
        if (art >= NPC_ARTEN || y < 0 || y >= WELT_HOEHE) return false;
        byte bauBoden = (byte)NPC_VERHALTEN[art].BauBoden;
        for (int b = 0; b < BauBreite(art); b++)
            if (x + b < 0 || x + b >= WELT_BREITE || boeden[x + b + y * WELT_BREITE] != bauBoden) return false;
        return true;
    }

    // Darf hier (linke Kachel x, y) ein Bau dieser Art entstehen? Passender Boden unter allen Kacheln und
    // kein Bau derselben Art näher als BauAbstand - gelesen aus dem Boden-Array, so zählen auch frisch
    // gegrabene Baue dieses Ticks.
    public static bool BauplatzFrei(byte[] boeden, int x, int y, in NpcVerhalten p)
    {
        int breite = Math.Max(1, (int)p.BauBreite);
        if (x < 0 || x + breite > WELT_BREITE || y < 0 || y >= WELT_HOEHE) return false;
        for (int b = 0; b < breite; b++)
            if (boeden[x + b + y * WELT_BREITE] != (byte)p.GraebtAuf) return false;
        int r = p.BauAbstand - 1;
        byte bau = (byte)p.BauBoden;
        for (int yy = Math.Max(0, y - r); yy <= Math.Min(WELT_HOEHE - 1, y + r); yy++)
        for (int xx = Math.Max(0, x - r); xx <= Math.Min(WELT_BREITE - 1, x + breite - 1 + r); xx++)
            if (boeden[xx + yy * WELT_BREITE] == bau) return false;
        return true;
    }

    // Gruppe ohne Bau: Bauplatz wählen (eigene Kachel oder der nächste von BAUSUCHE_VERSUCHE Zufalls-
    // kandidaten im Umkreis 3·BauAbstand, mindestens 16), alle Mitglieder laufen hin, wer ankommt, gräbt.
    // Der Platz wird beim Graben erneut geprüft (inzwischen kann daneben ein anderer Bau entstanden sein).
    // Der gewählte Platz gilt pro Gruppe BAUZIEL_S lang (SimSpeicher.Bauziele); nichts gefunden -> BAUSUCHE_PAUSE_S Pause.
    public static bool BauSuchen(KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        var n = k.Npcs[i];
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || p.Wurfgroesse == 0 || p.BauAbstand <= 0 || k.Baue.ContainsKey(gid)) return false;

        // Familie einer Herrschaft: dichter bauen, gesucht wird um ein zufälliges Langhaus der Herrschaft (Herrschaft.cs).
        var pb = p;
        HerrschaftsAbstand(k, gid, ref pb);

        var bauziele = k.Sp.Bauziele;
        if (!bauziele.TryGetValue(gid, out var ziel) || ziel.BisUs <= jetzt)
        {
            int mx = n.PosX, my = n.PosY;
            HerrschaftsSuchmitte(k, gid, ref mx, ref my);
            int besteX = -1, besteY = -1, besteDistanz = int.MaxValue;
            if (BauplatzFrei(k.Boeden, n.PosX, n.PosY, pb)) { besteX = n.PosX; besteY = n.PosY; besteDistanz = Cheb(mx, my, n.PosX, n.PosY); }
            int radius = Math.Max(3 * pb.BauAbstand, 16);
            int versuche = Faehig(k, i, FAEHIG_KARTIERT) ? BAUSUCHE_VERSUCHE * KARTIERT_FAKTOR : BAUSUCHE_VERSUCHE; // Entdecker 3
            for (int v = 0; v < versuche && besteDistanz > 0; v++)
            {
                double winkel = k.Rng.NextDouble() * Math.PI * 2;
                int d = k.Rng.Next(1, radius + 1);
                int x = mx + (int)Math.Round(Math.Cos(winkel) * d), y = my + (int)Math.Round(Math.Sin(winkel) * d);
                int dist = Cheb(mx, my, x, y);
                if (dist >= besteDistanz || !BauplatzFrei(k.Boeden, x, y, pb)) continue;
                besteX = x; besteY = y; besteDistanz = dist;
            }
            if (besteX < 0)
            {
                bauziele[gid] = (-1, -1, jetzt + BAUSUCHE_PAUSE_S * US_PRO_S);
                return false;
            }
            ziel = ((short)besteX, (short)besteY, jetzt + BAUZIEL_S * US_PRO_S);
            bauziele[gid] = ziel;
        }
        if (ziel.X < 0) return false; // Suche ruht: normal weiterleben (Wandern bringt neue Kandidaten)

        if (ChebZumBau(n.PosX, n.PosY, ziel.X, ziel.Y, n.Art) <= 1)
        {
            if (BauplatzFrei(k.Boeden, ziel.X, ziel.Y, pb)) BauGraben(k, gid, n.Art, ziel.X, ziel.Y);
            bauziele.Remove(gid); // gegraben oder Platz inzwischen vergeben -> im nächsten Tick neu suchen
            k.AktZielGesetzt[i] = true; k.AktZielX[i] = ziel.X; k.AktZielY[i] = ziel.Y;
            return true;
        }
        Laufen(k, i, ziel.X, ziel.Y, weg: false, sprint: false);
        return true;
    }

    // Kacheln werden zum Bau: Boden Hasenbau/Wolfsbau/Langhaus, Kräuter und Holz weg (Bau trägt nichts).
    public static void BauGraben(KartenZustand k, ulong gid, byte art, short x, short y)
    {
        var p = NPC_VERHALTEN[art];
        for (int b = 0; b < BauBreite(art); b++)
        {
            short bx = (short)(x + b);
            ulong tileId = KachelId(k.MapId, bx, y);
            var tile = k.Welt.KachelLesen(tileId);
            if (tile == null) continue;
            var t = tile.Value;
            t.Boden = (byte)p.BauBoden;
            t.KraeuterMenge = 0;
            t.Holz = 0;
            k.Welt.KachelSchreiben(t);
            k.Welt.PflegeLoeschen(tileId);
            k.BodenAendern(bx, y, t.Boden);
            int idx = bx + y * WELT_BREITE;
            if (k.Kraeuter[idx] != 0) k.KraeuterAendern(idx, 0);
        }
        k.Welt.BauEinfuegen(new BauDaten { GruppeId = gid, MapId = k.MapId, Art = art, X = x, Y = y });
        k.Baue[gid] = (x, y, art);
        Verhalten(k).BaueGegraben[art]++;
    }

    // Paarungsbereit und die Gruppe hat einen Bau: hingehen; steht der NPC schon in BAU_RADIUS, dort
    // warten, bis die Fortpflanzungsprüfung (FORTPFLANZUNG_TAKT) greift.
    public static bool ZumBau(KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        var n = k.Npcs[i];
        if (n.Art >= NPC_ARTEN || !Fortpflanzungsbereit(p, k.Zustand[i], jetzt)) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.Baue.TryGetValue(gid, out var bau)) return false;
        if (ChebZumBau(n.PosX, n.PosY, bau.X, bau.Y, bau.Art) > BAU_RADIUS) Laufen(k, i, bau.X, bau.Y, weg: false, sprint: false);
        else { k.AktZielGesetzt[i] = true; k.AktZielX[i] = bau.X; k.AktZielY[i] = bau.Y; }
        return true;
    }

    // Bau-Kachel zurück zum Boden, auf dem gegraben wurde - nur, wenn sie noch Bau ist (der Editor kann
    // sie übermalt haben). Liefert die geänderte Kachel oder null; der Aufrufer pflegt den Cache.
    public static KachelDaten? BauKachelZurueck(ISimWelt welt, Random rng, uint mapId, short x, short y, byte art, long jetzt)
    {
        if (art >= NPC_ARTEN) return null;
        var p = NPC_VERHALTEN[art];
        ulong tileId = KachelId(mapId, x, y);
        var tile = welt.KachelLesen(tileId);
        if (tile == null || tile.Value.Boden != (byte)p.BauBoden) return null;
        var t = tile.Value;
        t.Boden = (byte)p.GraebtAuf;
        welt.KachelSchreiben(t);
        NachwachsenPlanen(welt, rng, tileId, jetzt); // Kräuter/Holz wachsen normal nach
        return t;
    }

    // Alle Kacheln eines Baus zurück (BauKachelZurueck je Kachel); geänderte Kacheln landen in aenderungen.
    public static void BauKachelnZurueck(ISimWelt welt, Random rng, uint mapId, short x, short y, byte art, long jetzt,
        List<(int Idx, byte Boden)> aenderungen)
    {
        for (int b = 0; b < BauBreite(art); b++)
        {
            var t = BauKachelZurueck(welt, rng, mapId, (short)(x + b), y, art, jetzt);
            if (t != null) aenderungen.Add((x + b + y * WELT_BREITE, t.Value.Boden));
        }
    }

    // Ende der Ökologie: Baue, deren Gruppe kein lebendes Mitglied mehr hat, zerfallen sofort; Baue,
    // deren Kachel der Editor übermalt hat, verfallen (die Gruppe sucht sich einen neuen) - beim Langhaus
    // wird die nicht übermalte Hälfte wieder zu Gras.
    public static void BaueVerfallen(KartenZustand k, long jetzt)
    {
        List<ulong>? weg = null;
        List<(int Idx, byte Boden)>? aenderungen = null;
        foreach (var (gid, bau) in k.Baue)
        {
            bool gruppeLebt = k.Gruppen.TryGetValue(gid, out var g) && g.Anzahl > 0;
            if (gruppeLebt && BauIntakt(k.Boeden, bau.X, bau.Y, bau.Art)) continue;
            (weg ??= new()).Add(gid);
            aenderungen ??= new();
            aenderungen.Clear();
            BauKachelnZurueck(k.Welt, k.Rng, k.MapId, bau.X, bau.Y, bau.Art, jetzt, aenderungen);
            foreach (var (idx, boden) in aenderungen) k.BodenAendern(idx % WELT_BREITE, idx / WELT_BREITE, boden);
            if (aenderungen.Count > 0 && bau.Art < NPC_ARTEN) Verhalten(k).BaueVerfallen[bau.Art]++;
        }
        if (weg == null) return;
        foreach (var gid in weg) { k.Baue.Remove(gid); k.Welt.BauLoeschen(gid); }
    }

    // Außerhalb des Ticks (Karte geleert, Karte ohne NPCs): alle Baue der Karte zerfallen. Rückgabe: die
    // geänderten Böden für den Terrain-Cache.
    public static List<(int Idx, byte Boden)> BaueAufloesen(ISimWelt welt, Random rng, uint mapId, IEnumerable<BauDaten> baue, long jetzt)
    {
        var aenderungen = new List<(int Idx, byte Boden)>();
        foreach (var b in baue)
        {
            welt.BauLoeschen(b.GruppeId);
            BauKachelnZurueck(welt, rng, mapId, b.X, b.Y, b.Art, jetzt, aenderungen);
        }
        return aenderungen;
    }

    internal static void BauzieleAufraeumen(SimSpeicher sp, long jetzt)
    {
        List<ulong>? alt = null;
        foreach (var e in sp.Bauziele) if (e.Value.BisUs <= jetzt) (alt ??= new()).Add(e.Key);
        if (alt != null) foreach (var gid in alt) sp.Bauziele.Remove(gid);
    }
}
