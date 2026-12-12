using static Xianxia.Welt.Karte;

namespace Xianxia.Welt.Wege;

// Zusammenhängende begehbare Landstücke (8er-Nachbarschaft). Vor jeder Umwegsuche wird geprüft, ob
// das Ziel überhaupt im Landstück des Starts liegt - sonst liefe A* sein ganzes Knotenbudget leer
// (Messung 08.12.2026: Gruppenmitten in Seen und Baue hinter dem Meer fraßen ~90 % der Knoten).
public static class Landstuecke
{
    // Nummer des Landstücks je Kachel, 0 = unbegehbar.
    public static int[] Berechnen(byte[] boeden)
    {
        var stuecke = new int[WELT_BREITE * WELT_HOEHE];
        var stapel = new int[WELT_BREITE * WELT_HOEHE];
        int nummer = 0;
        for (int start = 0; start < stuecke.Length; start++)
        {
            if (stuecke[start] != 0 || !Schritte.Begehbar(boeden, start % WELT_BREITE, start / WELT_BREITE)) continue;
            nummer++;
            int oben = 0;
            stapel[oben++] = start;
            stuecke[start] = nummer;
            while (oben > 0)
            {
                int feld = stapel[--oben];
                int x = feld % WELT_BREITE, y = feld / WELT_BREITE;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = x + dx, cy = y + dy;
                    if ((dx == 0 && dy == 0) || !Schritte.Begehbar(boeden, cx, cy)) continue;
                    int nf = cx + cy * WELT_BREITE;
                    if (stuecke[nf] != 0) continue;
                    stuecke[nf] = nummer;
                    stapel[oben++] = nf;
                }
            }
        }
        return stuecke;
    }

    // Liegt ein Feld höchstens stopp vom Ziel entfernt im selben Landstück wie der Start?
    public static bool ZielImLandstueck(int[] stuecke, int sx, int sy, int zx, int zy, int stopp)
    {
        int eigenes = stuecke[sx + sy * WELT_BREITE];
        if (eigenes == 0) return true; // steht auf Unbegehbarem (Editor): A* entscheiden lassen
        for (int y = Math.Max(0, zy - stopp); y <= Math.Min(WELT_HOEHE - 1, zy + stopp); y++)
        for (int x = Math.Max(0, zx - stopp); x <= Math.Min(WELT_BREITE - 1, zx + stopp); x++)
            if (stuecke[x + y * WELT_BREITE] == eigenes) return true;
        return false;
    }
}
