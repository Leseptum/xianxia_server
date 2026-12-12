namespace Xianxia.Welt;

// Räumliches Raster über Indizes (z. B. die NPCs einer Karte): Nachbarschaftssuchen fragen nur die
// Zellen im Suchradius ab statt alle Einträge (O(N·k) statt O(N²)).
public sealed class Raster
{
    public const int ZELLE = 8; // Kantenlänge einer Rasterzelle in Kacheln
    private const int ZX = Karte.WELT_BREITE / ZELLE, ZY = Karte.WELT_HOEHE / ZELLE;
    private readonly List<int>?[] zellen = new List<int>?[ZX * ZY];

    public static int Zx(int x) => Math.Clamp(x / ZELLE, 0, ZX - 1);
    public static int Zy(int y) => Math.Clamp(y / ZELLE, 0, ZY - 1);
    public List<int>? Zelle(int cx, int cy) => zellen[cx + cy * ZX];

    public void Hinzufuegen(int i, int x, int y) => (zellen[Zx(x) + Zy(y) * ZX] ??= new List<int>()).Add(i);
    public void Entfernen(int i, int x, int y) => zellen[Zx(x) + Zy(y) * ZX]?.Remove(i);

    public void Verschieben(int i, int ax, int ay, int nx, int ny)
    {
        int a = Zx(ax) + Zy(ay) * ZX, b = Zx(nx) + Zy(ny) * ZX;
        if (a == b) return;
        zellen[a]?.Remove(i);
        (zellen[b] ??= new List<int>()).Add(i);
    }

    // Alle Indizes in Zellen, die das Quadrat (x±r, y±r) berühren - Aufrufer filtert exakt.
    // Bequem, aber im WASM-Interpreter teuer - heiße Pfade iterieren Zelle() direkt.
    public IEnumerable<int> Umgebung(int x, int y, int r)
    {
        for (int cy = Zy(y - r); cy <= Zy(y + r); cy++)
        for (int cx = Zx(x - r); cx <= Zx(x + r); cx++)
        {
            var zelle = zellen[cx + cy * ZX];
            if (zelle == null) continue;
            foreach (var i in zelle) yield return i;
        }
    }
}
