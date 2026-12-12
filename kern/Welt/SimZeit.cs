namespace Xianxia.Welt;

// Spieluhr: jeder NpcTick ist SIM_TICK_US Spielzeit; alle NPC-Zeiten (Hunger, Alter, Cooldowns,
// Nachwachsen, Erholung) rechnen mit ihr statt mit der echten Zeit. Der Zeitraffer bestimmt nur,
// wie oft der Tick in echter Zeit läuft.
public static class SimZeit
{
    public const long US_PRO_S         = 1_000_000;
    public const long SIM_TICK_US      = US_PRO_S; // Spielzeit pro NpcTick
    public const byte ZEITRAFFER_START = 5;        // Ticks pro echter Sekunde für eine neue Spieluhr
    public const byte ZEITRAFFER_MAX   = 20;

    // Geparkte Fälligkeit: PARK_US + Rest bis zur Fälligkeit (ab Pausenbeginn) - liegt so weit in der
    // Zukunft, dass der Index-Filter im NpcTick sie nie als fällig liefert (sonst läsen Nachwachsen und
    // Erholung die ganze Pause lang Tick für Tick alle Zeilen einer pausierten Karte).
    public const long PARK_US = 1L << 60; // ~36.000 Jahre in µs

    // Echtes Intervall zwischen zwei NpcTicks beim Zeitraffer faktor (1 = Echtzeit).
    public static TimeSpan TickIntervall(byte faktor) =>
        TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Math.Clamp((int)faktor, 1, ZEITRAFFER_MAX));

    public static byte ZeitrafferBegrenzen(byte faktor) => (byte)Math.Clamp((int)faktor, 1, ZEITRAFFER_MAX);

    public static long Parken(long faelligAbUs, long pauseSeitUs) => PARK_US + (faelligAbUs - pauseSeitUs);

    // Beim Fortsetzen einer Karte: geparkte Fälligkeiten zurückholen, alle anderen um die Pausendauer verschieben.
    public static long Fortsetzen(long faelligAbUs, long jetzt, long dauer) =>
        faelligAbUs >= PARK_US / 2 ? jetzt + (faelligAbUs - PARK_US) : faelligAbUs + dauer;

    // Gestaffelter Takt: ein NPC kommt in jedem takt-ten Tick dran, verschiedene NPCs in verschiedenen.
    public static bool ImTakt(ulong npcId, ulong tick, int takt) => (npcId + tick) % (ulong)takt == 0;
}
