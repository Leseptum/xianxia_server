namespace Xianxia.Simulation;

// Kräuter fressen (mit Überweidung), Futter in der Nähe suchen, Streifzüge und das Planen des Nachwachsens.
public static class Futter
{
    // Frisst eine Kräutereinheit von der eigenen Kachel, falls vorhanden; ist Gras danach kahl, wird
    // der Boden Erde (Waldboden wird durch Fressen nicht kahl). Erde wird nach ERDE_ERHOLUNG_S wieder
    // Gras (Erholung) - das verödet erst wieder, wenn es einmal voll nachgewachsen ist
    // (Schonung). Das Biom der Kachel bleibt dabei unverändert.
    public static bool KraeuterFressen(KartenZustand k, int i, long jetzt)
    {
        var n = k.Npcs[i];
        if (n.PosX < 0 || n.PosX >= WELT_BREITE || n.PosY < 0 || n.PosY >= WELT_HOEHE) return false;
        int idx = n.PosX + n.PosY * WELT_BREITE;
        if (k.Kraeuter[idx] == 0) return false; // Cache: kahle Kachel ohne DB-Zugriff
        ulong tileId = KachelId(k.MapId, n.PosX, n.PosY);
        var tile = k.Welt.KachelLesen(tileId);
        if (tile == null || tile.Value.KraeuterMenge == 0)
        {
            k.KraeuterAendern(idx, 0); // Cache war veraltet
            return false;
        }

        var t = tile.Value;
        t.KraeuterMenge--;
        k.KraeuterAendern(idx, t.KraeuterMenge);
        // Überweidung: kahlgefressenes Gras wird Erde (dort wächst nichts, bis es sich erholt hat).
        // Waldboden nicht - die Bäume bleiben stehen.
        if (t.KraeuterMenge == 0 && t.Boden == (byte)Boden.Gras && !k.Welt.IstGeschont(tileId))
        {
            t.Boden = (byte)Boden.Erde;
            t.Holz = Math.Min(t.Holz, HOLZ_MAX[t.Boden]);
            k.BodenAendern(n.PosX, n.PosY, t.Boden);
            k.Welt.ErholungPlanen(tileId, jetzt + ERDE_ERHOLUNG_S * US_PRO_S);
        }
        k.Welt.KachelSchreiben(t);
        NachwachsenPlanen(k.Welt, k.Rng, tileId, jetzt);

        k.Zustand[i].LetzteMahlzeitUs = jetzt;
        k.ZustandGeaendert[i] = true;
        return true;
    }

    // Kachel zum Nachwachsen vormerken, falls sie es noch nicht ist.
    public static void NachwachsenPlanen(ISimWelt welt, Random rng, ulong tileId, long jetzt)
    {
        if (welt.NachwachsenGeplant(tileId)) return;
        welt.NachwachsenEinfuegen(tileId, NachwachsFaellig(rng, jetzt));
    }

    // Nächste freie Kachel mit Kräutern in wachsenden Ringen bis FUTTER_SUCHRADIUS (aus dem
    // Kräuter-Cache - früher bis zu 48 WorldTile-Abfragen pro hungrigem Pflanzenfresser und Tick).
    public static bool FutterSuchen(KartenZustand k, int i, out int fx, out int fy)
    {
        var n = k.Npcs[i];
        for (int r = 1; r <= FUTTER_SUCHRADIUS; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x = n.PosX + dx, y = n.PosY + dy;
            if (!Frei(k.Boeden, k.Belegt, x, y)) continue; // dort frisst schon ein anderer
            if (k.Kraeuter[x + y * WELT_BREITE] == 0) continue;
            fx = x; fy = y;
            return true;
        }
        fx = 0; fy = 0;
        return false;
    }

    // Läuft zum Streifzugziel in ZielX/ZielY, wählt bei Ankunft oder Blockade ein neues. Nur für
    // Einzelgänger und Gruppengründer.
    public static bool Streifzug(KartenZustand k, int i)
    {
        ref var z = ref k.Zustand[i];
        var n = k.Npcs[i];
        if (FolgtGruender(k, i)) return false; // Gründer führt: folgen

        bool zielGueltig = (z.ZielX != 0 || z.ZielY != 0) && Cheb(n.PosX, n.PosY, z.ZielX, z.ZielY) > 1;
        if (!zielGueltig)
        {
            // Pflanzenfresser wiegen alle Kandidaten nach den Kräutern rund ums Ziel ab und ziehen
            // zum vollsten - mit Zufallsrichtung liefen Hasen so oft zurück in die abgefressene
            // Menge wie aufs Futter zu und hockten in einer Ecke des Geheges (Lauf 11).
            var e = n.Art < NPC_ARTEN ? NPC_VERHALTEN[n.Art].Ernaehrung : Ernaehrung.Fleisch;
            bool abwaegen = e == Ernaehrung.Pflanzen || e == Ernaehrung.Alles;
            bool gefunden = false;
            int besteWertung = -1;
            int versuche = Faehig(k, i, FAEHIG_KARTIERT) ? 8 * KARTIERT_FAKTOR : 8; // Entdecker 3 in Familie/Herrschaft
            for (int versuch = 0; versuch < versuche && (abwaegen || !gefunden); versuch++)
            {
                double winkel = k.Rng.NextDouble() * Math.PI * 2;
                int d = (int)(k.Rng.Next(STREIFZUG_MIN, STREIFZUG_MAX + 1) * StreifzugFaktor(k, i)); // Entdecker: weiter
                int x = n.PosX + (int)(Math.Cos(winkel) * d), y = n.PosY + (int)(Math.Sin(winkel) * d);
                if (!Begehbar(k.Boeden, x, y)) continue;
                int wertung = abwaegen ? KraeuterUmZiel(k, x, y) : 0;
                if (wertung <= besteWertung) continue;
                besteWertung = wertung;
                z.ZielX = (short)x; z.ZielY = (short)y;
                k.ZustandGeaendert[i] = true;
                gefunden = true;
            }
            if (!gefunden) return false;
        }

        Laufen(k, i, z.ZielX, z.ZielY, weg: false, sprint: false);
        if (k.Npcs[i].PosX == n.PosX && k.Npcs[i].PosY == n.PosY)
        {
            z.ZielX = 0; z.ZielY = 0; // festgefahren (Wasser/Fels im Weg) -> nächstes Mal neues Ziel
            k.ZustandGeaendert[i] = true;
        }
        return true;
    }

    // Kräuter im Umkreis STREIFZUG_SICHT um (x, y), aus dem Terrain-Cache.
    public static int KraeuterUmZiel(KartenZustand k, int x, int y)
    {
        int summe = 0;
        for (int yy = Math.Max(0, y - STREIFZUG_SICHT); yy <= Math.Min(WELT_HOEHE - 1, y + STREIFZUG_SICHT); yy++)
        for (int xx = Math.Max(0, x - STREIFZUG_SICHT); xx <= Math.Min(WELT_BREITE - 1, x + STREIFZUG_SICHT); xx++)
            summe += k.Kraeuter[xx + yy * WELT_BREITE];
        return summe;
    }
}
