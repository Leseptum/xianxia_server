using static Xianxia.Welt.Karte;

namespace Xianxia.Welt.Wege;

// Begehbarkeit auf einem Boden-Array (Terrain-Cache) und Ein-Kachel-Schritte.
// boeden: Boden je Kachel (x + y*WELT_BREITE), BODEN_UNBEKANNT = Kachel ohne Zeile (begehbar).
// belegt: NPCs je Kachel (gesättigt bei 255) für "ein NPC pro Kachel"; null = Belegung ignorieren.
public static class Schritte
{
    // Gleiche Regel wie IstBegehbar im Modul (Gelaende.BodenBegehbar), nur aus dem Array.
    public static bool Begehbar(byte[] boeden, int x, int y)
    {
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return false;
        byte b = boeden[x + y * WELT_BREITE];
        return b == Gelaende.BODEN_UNBEKANNT || Gelaende.BodenBegehbar(b);
    }

    // Ein NPC pro Kachel. Spieler zählen nicht. Steht ein NPC schon auf einer belegten Kachel
    // (Altbestand, Editor-Einzelplatzierung), darf er sie verlassen.
    public static bool Frei(byte[] boeden, byte[]? belegt, int x, int y) =>
        Begehbar(boeden, x, y) && (belegt == null || belegt[x + y * WELT_BREITE] == 0);

    public static void Belegen(byte[] belegt, int x, int y)
    {
        int idx = x + y * WELT_BREITE;
        if (belegt[idx] < byte.MaxValue) belegt[idx]++;
    }

    public static void Freigeben(byte[] belegt, int x, int y)
    {
        int idx = x + y * WELT_BREITE;
        if (belegt[idx] > 0) belegt[idx]--;
    }

    // Greedy ein-Kachel-Schritt Richtung (weg=false) oder von (weg=true) einem Ziel - bewusst
    // keine Pfadsuche. Annähern nur, wenn der Schritt die Distanz echt verringert; Fliehen
    // nimmt auch einen Schritt gleicher Distanz (seitlich ausweichen), aber nie einen näher ran.
    public static bool SchrittRichtung(byte[] boeden, byte[]? belegt, short x, short y, int zielX, int zielY,
        bool weg, out short nx, out short ny)
    {
        nx = x; ny = y;
        int aktuell = Cheb(x, y, zielX, zielY);
        bool gefunden = false;
        int besteBewertung = 0;

        for (int ndx = -1; ndx <= 1; ndx++)
        for (int ndy = -1; ndy <= 1; ndy++)
        {
            if (ndx == 0 && ndy == 0) continue;
            int cx = x + ndx, cy = y + ndy;
            if (cx < 0 || cx >= WELT_BREITE || cy < 0 || cy >= WELT_HOEHE) continue;

            int distZiel = Cheb(cx, cy, zielX, zielY);
            if (weg ? distZiel < aktuell : distZiel >= aktuell) continue;
            if (!Frei(boeden, belegt, cx, cy)) continue;

            int bewertung = weg ? distZiel : -distZiel; // größer ist immer besser
            if (!gefunden || bewertung > besteBewertung)
            {
                besteBewertung = bewertung; nx = (short)cx; ny = (short)cy; gefunden = true;
            }
        }
        return gefunden;
    }

    // Zufälliges freies Nachbarfeld (Reservoir-Auswahl, ohne Liste).
    public static bool ZufaelligerSchritt(Random rng, byte[] boeden, byte[]? belegt, short x, short y, out short nx, out short ny)
    {
        nx = x; ny = y;
        int gesehen = 0;
        for (int ndx = -1; ndx <= 1; ndx++)
        for (int ndy = -1; ndy <= 1; ndy++)
        {
            if (ndx == 0 && ndy == 0) continue;
            int cx = x + ndx, cy = y + ndy;
            if (!Frei(boeden, belegt, cx, cy)) continue;
            gesehen++;
            if (rng.Next(gesehen) == 0) { nx = (short)cx; ny = (short)cy; }
        }
        return gesehen > 0;
    }
}
