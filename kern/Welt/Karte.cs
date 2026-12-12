namespace Xianxia.Welt;

// Kartenmaße und Koordinaten-Hilfen. Alle Karten sind gleich groß; Kacheln werden zeilenweise
// als x + y * WELT_BREITE indiziert (Terrain-Arrays, Belegung, A*-Puffer).
public static class Karte
{
    public const int WELT_BREITE = 256;
    public const int WELT_HOEHE  = 256;
    public const int KACHELN     = WELT_BREITE * WELT_HOEHE;

    public static bool ImFeld(int x, int y) => x >= 0 && x < WELT_BREITE && y >= 0 && y < WELT_HOEHE;

    public static int Index(int x, int y) => x + y * WELT_BREITE;

    // Tschebyschew-Abstand: ein Schritt (auch diagonal) = 1.
    public static int Cheb(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

    // Globaler Kachelschlüssel über alle Karten: MapId in den oberen 32 Bit, Kachelindex darunter
    // (WorldTile.TileId und die Pflegetabellen Nachwuchs/Erholung/Schonung).
    public static ulong KachelId(uint mapId, int x, int y) => ((ulong)mapId << 32) | (uint)(x + y * WELT_BREITE);

    public static uint KarteVonKachel(ulong kachelId) => (uint)(kachelId >> 32);
}
