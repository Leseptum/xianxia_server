using static Xianxia.Welt.Karte;

namespace Xianxia.Welt.Wege;

// A* auf 8 Nachbarn, jeder Schritt kostet 1 (wie die Bewegung: diagonal = 1 Tick), Heuristik
// Tschebyschew (zulässig). Ziel erreicht, sobald ein Feld höchstens stopp vom Ziel entfernt ist.
// Belegung wird ignoriert (andere NPCs ziehen weiter). Die Puffer (eine Karte = 65.536 Felder) werden
// wiederverwendet: Stempel statt Leeren - ein Feld gilt als besucht, wenn sein Stempel zur laufenden
// Suche gehört. Eine Instanz ist nicht threadsicher (SpacetimeDB-Reducer laufen nacheinander).
public sealed class AStern
{
    private readonly int[] stempel = new int[WELT_BREITE * WELT_HOEHE];
    private readonly int[] g = new int[WELT_BREITE * WELT_HOEHE];
    private readonly int[] von = new int[WELT_BREITE * WELT_HOEHE];
    private readonly int[] zu = new int[WELT_BREITE * WELT_HOEHE]; // Stempel: schon expandiert
    private int lauf;
    private readonly PriorityQueue<int, int> offen = new();

    // Wegpunkte vom ersten Schritt bis zum Feld am Ziel (x0, y0, x1, y1, ..., ohne Startfeld);
    // null = kein Weg innerhalb von knotenMax untersuchten Knoten.
    public short[]? Suchen(byte[] boeden, int sx, int sy, int zx, int zy, int stopp, int knotenMax, out int knoten)
    {
        knoten = 0;
        if (++lauf == int.MaxValue) { Array.Clear(stempel); Array.Clear(zu); lauf = 1; }
        int l = lauf;
        offen.Clear();
        int start = sx + sy * WELT_BREITE;
        stempel[start] = l; g[start] = 0; von[start] = -1;
        int h0 = Cheb(sx, sy, zx, zy);
        offen.Enqueue(start, h0 * 1024 + h0); // f, bei Gleichstand das Feld näher am Ziel zuerst
        while (offen.Count > 0 && knoten < knotenMax)
        {
            int feld = offen.Dequeue();
            if (zu[feld] == l) continue; // veralteter Eintrag (Feld wurde billiger erreicht)
            zu[feld] = l;
            int x = feld % WELT_BREITE, y = feld / WELT_BREITE;
            int gf = g[feld];
            knoten++;
            if (Cheb(x, y, zx, zy) <= stopp && feld != start)
            {
                int laenge = gf;
                var pfad = new short[2 * laenge];
                for (int f = feld, w = laenge - 1; w >= 0; f = von[f], w--)
                {
                    pfad[2 * w] = (short)(f % WELT_BREITE);
                    pfad[2 * w + 1] = (short)(f / WELT_BREITE);
                }
                return pfad;
            }
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int cx = x + dx, cy = y + dy;
                if (!Schritte.Begehbar(boeden, cx, cy)) continue;
                int nf = cx + cy * WELT_BREITE;
                if (stempel[nf] == l && g[nf] <= gf + 1) continue;
                stempel[nf] = l; g[nf] = gf + 1; von[nf] = feld;
                int h = Cheb(cx, cy, zx, zy);
                offen.Enqueue(nf, (gf + 1 + h) * 1024 + h);
            }
        }
        return null;
    }
}
