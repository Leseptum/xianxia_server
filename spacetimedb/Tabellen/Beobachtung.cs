using SpacetimeDB;

// Beobachtung für den Editor: was ein einzelner NPC gerade tut (NpcEinblick), die statischen
// Verhaltensprofile der Arten (NpcProfil) und ein Bestandsverlauf pro Minute (OekoVerlauf).
//
// NpcZustand ist privat und ändert sich fast jeden Tick - ihn öffentlich zu machen, hieße
// hunderte Zeilen-Updates pro Sekunde an jeden Client. Stattdessen schreibt der NpcTick nur
// für die NPCs, die gerade jemand im Editor ausgewählt hat, eine Einblick-Zeile.

public static partial class Module
{
    // Eine Zeile pro Beobachter (Editor-Tab) - wählt er einen anderen NPC, wird sie überschrieben.
    [SpacetimeDB.Table(Accessor = "NpcEinblick", Public = true)]
    public partial struct NpcEinblick
    {
        [PrimaryKey] public Identity Beobachter;
        public ulong  NpcId;
        public uint   MapId;
        public byte   Aktion;          // Aktion
        public bool   HatZiel;
        public short  ZielX;
        public short  ZielY;
        public bool   Hungrig;
        public int    SattSeitS;       // Sekunden seit der letzten Mahlzeit
        public int    AlterS;
        public bool   Erwachsen;
        public byte   Ausdauer;        // Ausdauer
        public int    AusdauerRestS;   // bis Sprint endet bzw. Erholung abgeschlossen ist
        public ulong  GruppeId;        // 0 = Einzelgänger, sonst NpcId des Gründers
        public int    GruppenGroesse;
        public ulong  FeindNpcId;
        public ulong  FeindSpielerId;
        public int    AlarmRestS;      // 0 = kein Alarm
        public short  StreifzielX;     // NpcZustand.ZielX/ZielY, (0, 0) = kein Streifzug
        public short  StreifzielY;
        public int    FortpflanzungInS;// Cooldown-Rest (0 = abgelaufen; Hunger/Alter separat)
        public long   StandUs;         // Zeitpunkt der Werte
    }

    // Spiegel von NPC_VERHALTEN, damit der Editor die Profile anzeigen kann. Wird vom Editor
    // per NpcProfileAbgleichen geschrieben (nach einem Publish ändern sich nur die Konstanten).
    [SpacetimeDB.Table(Accessor = "NpcProfil", Public = true)]
    public partial struct NpcProfil
    {
        [PrimaryKey] public byte Art;
        public bool   WandertBeiLeerlauf;
        public float  WanderChance;
        public byte   Wahrnehmungsradius;
        public ushort BeuteMaske;
        public ushort BedrohungMaske;
        public bool   FliehtVorSpielern;
        public byte   Ernaehrung;
        public byte   SprintSchritte;
        public int    SprintDauerS;
        public int    ErholungS;
        public ushort Schaden;
        public ushort HpMaximum;
        public float  Masse;
        public float  SpawnGewicht;
        public int    HungrigNachS;
        public int    VerhungertNachS;
        public int    LebensdauerS;
        public int    ErwachsenAbS;
        public int    ReproCooldownS;
        public byte   Wurfgroesse;
        public byte   GruppeMin;
        public byte   GruppeMax;
        public bool   GreiftSpielerAn;
    }

    // Etwa eine Zeile pro Minute und Karte; Zählerarrays indiziert nach NpcArt, jeweils seit
    // der vorigen Zeile. Ältere Zeilen als VERLAUF_DAUER_S werden gelöscht.
    [SpacetimeDB.Table(Accessor = "OekoVerlauf", Public = true)]
    public partial struct OekoVerlauf
    {
        [PrimaryKey] [AutoInc] public ulong Id;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public long      ZeitUs;
        public List<int> Bestand;
        public List<int> Geboren;
        public List<int> Verhungert;
        public List<int> Altersschwach;
        public List<int> Gerissen;     // von NPCs getötet (auch Verteidigungs-Kills)
        public List<int> DurchSpieler; // von Spielern getötet
    }
}
