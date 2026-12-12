using SpacetimeDB;

// Spieluhr und die beiden Timer (Scheduled-Table-Muster aus AGENTS.md). Kein Client abonniert die Timer-Tabellen.

public static partial class Module
{
    // Spieluhr (eine Zeile, Id 0): Tick-Zähler, Spielzeit und Zeitraffer. Public, damit der
    // Editor den Faktor anzeigen kann.
    [SpacetimeDB.Table(Accessor = "SimUhr", Public = true)]
    public partial struct SimUhr
    {
        [PrimaryKey] public byte Id;
        public ulong Tick;
        public long  ZeitUs;  // Spielzeit in µs; startet bei der echten Zeit der ersten Nutzung
        public byte  Faktor;  // NpcTicks pro echter Sekunde
        // Angehängt mit Default, damit bestehende Datenbanken ohne Datenverlust migrieren.
        [SpacetimeDB.Default(false)] public bool Pausiert; // NPC-Simulation angehalten (kein NpcTickTimer)
    }

    // Scheduled-Table-Muster aus AGENTS.md. Kein Client abonniert die Timer-Tabellen.
    [SpacetimeDB.Table(Accessor = "NpcTickTimer", Scheduled = nameof(NpcTick),
        ScheduledAt = nameof(ScheduledAt), Public = true)]
    public partial struct NpcTickTimer
    {
        [PrimaryKey] [AutoInc] public ulong ScheduledId;
        public ScheduleAt ScheduledAt;
    }

    [SpacetimeDB.Table(Accessor = "OekoTickTimer", Scheduled = nameof(OekoTick),
        ScheduledAt = nameof(ScheduledAt), Public = true)]
    public partial struct OekoTickTimer
    {
        [PrimaryKey] [AutoInc] public ulong ScheduledId;
        public ScheduleAt ScheduledAt;
    }
}
