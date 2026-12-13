namespace Xianxia.Welt;

// Biom: Generatorwert einer Kachel, ändert sich im Spiel nie (der Editor malt es nicht).
// Clients spiegeln die Werte von Hand (BIOM in world.ts).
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

// Boden: entscheidet über Begehbarkeit und Ressourcen. Überweidung, Baue und der Editor ändern nur
// den Boden. Clients spiegeln die Werte von Hand (BODEN in world.ts, textures.ts, editor/konstanten.ts).
public enum Boden : byte
{
    Wasser    = 0,
    Sand      = 1, // Strand und Wüste
    Gras      = 2,
    Waldboden = 3,
    Fels      = 4,
    Schnee    = 5,
    Schlamm   = 6,
    Erde      = 7, // kahlgefressenes Gras, wird wieder Gras (Erholung)
    Hasenbau  = 8, // von einer Hasenherde auf Gras gegraben (Simulation, Tabelle Bau)
    Wolfsbau  = 9, // von einem Wolfsrudel auf Waldboden gegraben
    Langhaus  = 10 // von einer Menschenfamilie auf Gras gebaut, 2x1 Kacheln (NpcVerhalten.BauBreite)
}

public static class Gelaende
{
    public const byte BIOM_MAX  = (byte)Biom.Sumpf;     // höchster gültiger Biom-Wert
    public const byte BODEN_MAX = (byte)Boden.Langhaus; // höchster gültiger Boden-Wert

    // Kachel ohne Zeile im Terrain-Cache: gilt wie eine fehlende WorldTile-Zeile als begehbar.
    public const byte BODEN_UNBEKANNT = 255;

    // Startboden neuer Kacheln, indiziert nach Biom.
    public static readonly byte[] BODEN_FUER_BIOM =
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

    // Obergrenzen fürs Nachwachsen, nach Boden-Byte (Wasser, Sand, Gras, Waldboden, Fels, Schnee,
    // Schlamm, Erde, Hasenbau, Wolfsbau, Langhaus). Erde: keine Kräuter - kahlgefressenes Gras, wird nach
    // ERDE_ERHOLUNG_S wieder Gras. Sand: Werte der früheren Wüste (1 Kraut, kein Holz), gilt jetzt
    // auch am Strand. Baue und Langhäuser: nichts. Die Startmengen würfelt der Kartengenerator je Biom.
    public static readonly byte[] KRAEUTER_MAX = { 0, 1, 2, 8, 2, 0, 6, 0, 0, 0, 0 };
    public static readonly byte[] HOLZ_MAX     = { 0, 0, 2, 6, 2, 0, 1, 2, 0, 0, 0 };

    public static byte BodenFuerBiom(byte biom) => biom < BODEN_FUER_BIOM.Length ? BODEN_FUER_BIOM[biom] : (byte)Boden.Gras;

    // Die eine Begehbarkeitsregel: alles außer Wasser und Fels.
    public static bool BodenBegehbar(byte boden) => boden != (byte)Boden.Wasser && boden != (byte)Boden.Fels;

    public static byte KraeuterMax(byte boden) => boden < KRAEUTER_MAX.Length ? KRAEUTER_MAX[boden] : (byte)0;
    public static byte HolzMax(byte boden) => boden < HOLZ_MAX.Length ? HOLZ_MAX[boden] : (byte)0;
}
