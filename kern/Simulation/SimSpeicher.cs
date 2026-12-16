using Xianxia.Welt.Wege;

namespace Xianxia.Simulation;

// Gedächtnis der Simulation zwischen den Ticks, das nicht in Tabellen steht: nur Verhalten und Statistik,
// kein Spielstand. Im Modul gibt es eine Instanz (Modulspeicher - nach einem Publish leer, dann wird eben
// neu gesucht/gezählt; ein zurückgerollter Tick verfälscht höchstens das Verhalten eines Ticks), jeder Test
// legt seine eigene an. Früher waren das statische Felder verteilt über die Moduldateien.
public sealed class SimSpeicher
{
    public SimSpeicher(ISimLog log) { Log = log; Messung = new Messung(log); }

    public readonly ISimLog Log;
    public readonly Messung Messung;

    // ---- Wege (Bewegung.cs)
    internal readonly Dictionary<ulong, Umweg> Umwege = new();        // NpcId -> gespeicherter Umweg
    internal readonly Dictionary<uint, int[]> Landstuecke = new();    // MapId -> Landstück je Kachel
    internal readonly AStern AStern = new();

    // ---- Baue und Rudel (Baue.cs, Kampf.cs). X < 0: zuletzt nichts gefunden, bis BisUs nicht erneut suchen.
    internal readonly Dictionary<ulong, (short X, short Y, long BisUs)> Bauziele = new(); // GruppeId -> Bauplatz
    internal readonly Dictionary<ulong, (ulong Beute, long BisUs)> Rudelziele = new();    // GruppeId -> Beute

    // ---- Kultivierung (Kultivierung.cs)
    internal readonly Dictionary<ulong, long> LetzteSpende = new();                         // Spender -> Spielzeit
    internal readonly Dictionary<ulong, (ulong Empfaenger, long BisUs)> Spendeziele = new(); // Spender -> Empfänger
    // Angespartes, noch nicht gutgeschriebenes Meditations-Qi (Bruchteile inklusive). Geht bei Publish/Neustart
    // verloren (höchstens MEDITATION_BLOCK Ticks Meditation) und bei einem zurückgerollten Tick doppelt an.
    internal readonly Dictionary<ulong, double> QiPuffer = new();

    // ---- Charakterzüge (Charakterzuege.cs)
    internal readonly Dictionary<ulong, long> LetzteHeilung = new();                        // Heiler -> Spielzeit
    internal readonly Dictionary<ulong, (short X, short Y, byte Steine)> QiOrte = new();     // Entdecker -> bester Qi-Ort
    internal readonly Dictionary<ulong, (short X, short Y, long BisUs)> Patrouillen = new();  // Held -> Langhaus der Etappe
    // Neue Familie eines Entdeckers (GruppeId) -> Wegpunkt, restliche Etappen, spätestens bis (NeuesLandZiehen).
    internal readonly Dictionary<ulong, (short X, short Y, byte Etappen, long BisUs)> NeuesLand = new();

    // ---- Herrschaft (Herrschaft.cs): laufende Herausforderung pro Herrscher und frühestens nächste Suche.
    internal readonly Dictionary<ulong, (ulong Kopf, ulong Familie, long BisUs)> Herausforderungen = new();
    internal readonly Dictionary<ulong, long> HerausforderungPause = new();

    // ---- Statistik pro Karte (Statistik.cs)
    internal readonly Dictionary<uint, OekoZaehler> OekoZaehler = new();
    internal readonly Dictionary<uint, VerhaltenZaehler> VerhaltenZaehler = new();
    internal readonly Dictionary<uint, KultivierungsZaehler> KultivierungsZaehler = new();
    internal readonly Dictionary<uint, HerrschaftsZaehler> HerrschaftsZaehler = new();
    internal readonly Dictionary<uint, long> LetzteVerlaufsminute = new();

    // Ein NPC ist weg (Tod, Editor): sein Gedächtnis in Kultivierung, Charakterzügen und Herrschaft löschen.
    // Umwege, Bau- und Rudelziele laufen ab und werden einmal pro Minute aufgeräumt.
    public void NpcVergessen(ulong npcId)
    {
        LetzteSpende.Remove(npcId);
        Spendeziele.Remove(npcId);
        QiPuffer.Remove(npcId);
        LetzteHeilung.Remove(npcId);
        QiOrte.Remove(npcId);
        Patrouillen.Remove(npcId);
        Herausforderungen.Remove(npcId);
        HerausforderungPause.Remove(npcId);
    }

    // Eine Karte wurde gelöscht (MapIds werden nie wiederverwendet).
    public void KarteVergessen(uint mapId)
    {
        Landstuecke.Remove(mapId);
        OekoZaehler.Remove(mapId);
        LetzteVerlaufsminute.Remove(mapId);
        VerhaltenZaehler.Remove(mapId);
        KultivierungsZaehler.Remove(mapId);
        HerrschaftsZaehler.Remove(mapId);
    }

    // Der Editor hat Böden geändert: die Begehbarkeit kann sich geändert haben (die Simulation selbst ändert sie nie).
    public void LandstueckeVergessen(uint mapId) => Landstuecke.Remove(mapId);

    // Editor-Reducer, die das Qi eines Menschen setzen: angespartes Meditations-Qi gehört zum alten Stand.
    public void QiPufferVergessen(ulong npcId) => QiPuffer.Remove(npcId);

    // KartePausieren: beim Fortsetzen auch die Spendenzeit um die Pausendauer verschieben.
    public void SpendeVerschieben(ulong npcId, long dauer)
    {
        if (LetzteSpende.TryGetValue(npcId, out long spende)) LetzteSpende[npcId] = spende + dauer;
    }
}

// Messpunkte des NpcTicks. Stopwatch liefert in WASM keine brauchbaren Werte, aber der Host stempelt jede
// Logzeile mit echter Uhrzeit: die Abstände zwischen "NpcTick Start", den Messpunkten und "NpcTick Ende"
// sind die Laufzeiten der Phasen (scripts/tick_phasen.py, Gesamtdauer scripts/tick_dauer.sh).
public sealed class Messung
{
    private readonly ISimLog log;
    public Messung(ISimLog log) { this.log = log; }

    // Ist der laufende NpcTick ein Messtick? Wird am Anfang jedes Ticks neu gesetzt.
    public bool Messtick;

    // Zweig-Messung (scripts/handeln_zweige.py): in den ersten ZWEIG_MESSTICKS Messticks nach einem
    // Publish schreibt die handeln-Phase nach jedem NPC eine Zeile "NpcZweig <aktion> <art> <sammelt>
    // <zug>". Der Abstand zur vorigen Zeile ist die Laufzeit dieses NPCs (plus der Logzeile selbst);
    // das Skript ordnet sie dem Zweig zu, den NpcHandeln gewählt hat. Danach schaltet sie sich ab
    // (ein Publish startet sie neu) - sonst ~120 Logzeilen/s bei 3.600 NPCs.
    public const int ZWEIG_MESSTICKS = 4;
    public int ZweigMessungen;
    public bool Zweigtick;

    // Stichprobe (jeder ZWEIG_STICHPROBE-te NPC im Zweigtick): zusätzlich "NpcSchritt <name>" an festen
    // Stellen in NpcHandeln - der Abstand zur vorigen Zeile ist die Laufzeit des Abschnitts davor.
    public const int ZWEIG_STICHPROBE = 8;
    public bool Schritte;

    // Am Anfang jedes NpcTicks: etwa alle 30 s echter Zeit zwei aufeinanderfolgende Ticks vermessen; die
    // Zweig-Messung nur im ersten Tick des Paars, damit der zweite die Phasen unverfälscht misst.
    public void TickBeginnen(ulong tick, byte faktor)
    {
        ulong messRest = tick % (30UL * Math.Max((byte)1, faktor));
        Messtick = messRest <= 1;
        Zweigtick = messRest == 0 && ZweigMessungen < ZWEIG_MESSTICKS;
        if (Zweigtick) ZweigMessungen++;
    }

    public void TickBeenden()
    {
        Messtick = false;
        Zweigtick = false;
    }

    public void Punkt(string name)
    {
        if (Messtick) log.Info($"NpcTick Messpunkt {name}");
    }

    public void Schritt(string name)
    {
        if (Schritte) log.Info($"NpcSchritt {name}");
    }
}
