// Spieluhr, Timer, Zeitraffer und Pausen.
//
// Spieluhr (SimUhr): jeder NpcTick ist SIM_TICK_US Spielzeit; alle NPC-Zeiten rechnen mit ihr statt mit der
// echten Zeit. Der Zeitraffer (SimUhr.Faktor, Editor-Reducer ZeitrafferSetzen) bestimmt nur, wie oft der Tick
// in echter Zeit läuft; das Intervall zählt ab dem Ende des vorigen Laufs - schafft der Server es nicht, läuft
// die ganze Simulation gleichmäßig langsamer. Pause (SimulationPausieren): der NpcTickTimer wird entfernt, die
// Spieluhr steht. Einzelne Karten hält KartePausieren an: die Uhr läuft weiter, die Karte wird übersprungen und
// ihre Zeiten werden beim Fortsetzen um die Pausendauer verschoben. Spieler laufen weiter in echter Zeit (OekoTick).
public static partial class Module
{
    // TimeSpan.FromSeconds ist keine Compile-Time-Konstante, daher static readonly statt const.
    private static readonly TimeSpan OEKO_TICK_INTERVALL = TimeSpan.FromSeconds(5); // echte Zeit (Spieler)

    // ---------------------------------------------------------------- Timer

    // Von Init aufgerufen; legt fehlende Timer an.
    private static void NpcTimerAnlegen(ReducerContext ctx)
    {
        if (!UhrLesen(ctx).Pausiert && !ctx.Db.NpcTickTimer.Iter().Any())
            ctx.Db.NpcTickTimer.Insert(new NpcTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(TickIntervall(UhrLesen(ctx).Faktor)) });
        if (!ctx.Db.OekoTickTimer.Iter().Any())
            ctx.Db.OekoTickTimer.Insert(new OekoTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(OEKO_TICK_INTERVALL) });
    }

    // Init läuft auf einer bestehenden DB nicht erneut - daher gleicht der NpcTick selbst ab:
    // passt das Intervall seiner Timer-Zeile nicht zum Zeitraffer, wird die Zeile ersetzt;
    // fehlt der OekoTickTimer, wird er angelegt.
    private static void TimerAbgleichen(ReducerContext ctx, NpcTickTimer timer, byte faktor)
    {
        var soll = TickIntervall(faktor);
        long sollUs = (long)(soll.TotalMilliseconds * 1000);
        if (timer.ScheduledAt is ScheduleAt.Interval iv && iv.Interval_.Microseconds != sollUs)
        {
            ctx.Db.NpcTickTimer.ScheduledId.Delete(timer.ScheduledId);
            ctx.Db.NpcTickTimer.Insert(new NpcTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(soll) });
            Log.Info($"NpcTickTimer auf {soll.TotalMilliseconds} ms umgestellt (Zeitraffer {faktor}x).");
        }
        if (!ctx.Db.OekoTickTimer.Iter().Any())
        {
            ctx.Db.OekoTickTimer.Insert(new OekoTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(OEKO_TICK_INTERVALL) });
            Log.Info("OekoTickTimer angelegt.");
        }
    }

    private static void NpcTimerEntfernen(ReducerContext ctx)
    {
        var alt = new List<ulong>();
        foreach (var t in ctx.Db.NpcTickTimer.Iter()) alt.Add(t.ScheduledId);
        foreach (var id in alt) ctx.Db.NpcTickTimer.ScheduledId.Delete(id);
    }

    // Ersetzt alle NpcTickTimer-Zeilen durch genau eine mit dem Intervall zum Faktor.
    private static void NpcTimerNeu(ReducerContext ctx, byte faktor)
    {
        NpcTimerEntfernen(ctx);
        ctx.Db.NpcTickTimer.Insert(new NpcTickTimer { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(TickIntervall(faktor)) });
    }

    // ---------------------------------------------------------------- Spieluhr

    private static SimUhr UhrLesen(ReducerContext ctx)
    {
        var u = ctx.Db.SimUhr.Id.Find(0);
        if (u != null) return u.Value;
        var neu = new SimUhr { Id = 0, Tick = 0, ZeitUs = ctx.Timestamp.MicrosecondsSinceUnixEpoch, Faktor = ZEITRAFFER_START, Pausiert = false };
        ctx.Db.SimUhr.Insert(neu);
        return neu;
    }

    // Aktuelle Spielzeit für Reducer außerhalb des Ticks (Editor, Spielerangriff) - nie ctx.Timestamp.
    private static long SimJetzt(ReducerContext ctx) => UhrLesen(ctx).ZeitUs;

    // Spielzeit einer Karte außerhalb des Ticks: auf einer pausierten Karte steht ihre Uhr beim Pausenbeginn -
    // so bekommen z. B. im Editor gesetzte NPCs Zeiten, die nach dem Verschieben beim Fortsetzen stimmen.
    private static long KartenJetzt(ReducerContext ctx, uint mapId)
    {
        var meta = ctx.Db.WorldMeta.MapId.Find(mapId);
        return meta != null && meta.Value.Pausiert ? meta.Value.PausiertSeitUs : SimJetzt(ctx);
    }

    // ---------------------------------------------------------------- Editor-Reducer

    // Editor: Zeitraffer = NpcTicks pro echter Sekunde (1 = Echtzeit). Wirkt sofort.
    [SpacetimeDB.Reducer]
    public static void ZeitrafferSetzen(ReducerContext ctx, byte faktor)
    {
        if (!EditorAuthorized(ctx)) return;
        faktor = ZeitrafferBegrenzen(faktor);
        var u = UhrLesen(ctx);
        u.Faktor = faktor;
        ctx.Db.SimUhr.Id.Update(u);
        // In der Pause nur den Faktor merken - der Timer entsteht erst beim Fortsetzen.
        if (!u.Pausiert) NpcTimerNeu(ctx, faktor);
        Log.Info($"Editor setzt Zeitraffer auf {faktor}x (NpcTick alle {TickIntervall(faktor).TotalMilliseconds} ms)"
            + (u.Pausiert ? ", Simulation pausiert." : "."));
    }

    // Editor: NPC-Simulation anhalten (true) oder fortsetzen (false). Wirkt sofort, global für
    // alle Karten; mehrfaches Setzen desselben Werts ist harmlos.
    [SpacetimeDB.Reducer]
    public static void SimulationPausieren(ReducerContext ctx, bool pausiert)
    {
        if (!EditorAuthorized(ctx)) return;
        var u = UhrLesen(ctx);
        u.Pausiert = pausiert;
        ctx.Db.SimUhr.Id.Update(u);
        if (pausiert) NpcTimerEntfernen(ctx);
        else NpcTimerNeu(ctx, u.Faktor);
        Log.Info(pausiert
            ? $"Editor pausiert die NPC-Simulation (Tick {u.Tick})."
            : $"Editor setzt die NPC-Simulation fort (Tick {u.Tick}, Zeitraffer {u.Faktor}x).");
    }

    // Editor: nur diese Karte anhalten bzw. fortsetzen. Alle Karten teilen eine Spieluhr, deshalb:
    // Pausieren = die Karte wird im NpcTick übersprungen, ihre Nachwachs-/Erholungszeilen geparkt (SimZeit.Parken);
    // Fortsetzen = alle Zeiten der Karte (NpcZustand, geparkte Zeilen) um die Pausendauer verschieben -
    // für die Tiere ist keine Zeit vergangen (sonst wären beim Fortsetzen alle verhungert oder alt).
    // Kostet einmal ein Update pro NPC und Nachwachs-Zeile der Karte. Unabhängig von SimulationPausieren.
    [SpacetimeDB.Reducer]
    public static void KartePausieren(ReducerContext ctx, uint mapId, bool pausieren)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        var meta = ctx.Db.WorldMeta.MapId.Find(mapId);
        if (meta == null) throw new Exception($"Karte {mapId} gibt es nicht.");
        var m = meta.Value;
        if (m.Pausiert == pausieren) return;
        long jetzt = SimJetzt(ctx);

        if (pausieren)
        {
            int zeilen = FaelligkeitenVerschieben(ctx, mapId, f => Parken(f, jetzt));
            m.Pausiert = true;
            m.PausiertSeitUs = jetzt;
            ctx.Db.WorldMeta.MapId.Update(m);
            Log.Info($"Karte {mapId}: Editor pausiert die Karte ({zeilen} Nachwachs-/Erholungszeilen geparkt).");
            return;
        }

        long dauer = Math.Max(0, jetzt - m.PausiertSeitUs);
        int npcs = NpcZeitenVerschieben(ctx, mapId, dauer);
        int geparkt = FaelligkeitenVerschieben(ctx, mapId, f => Fortsetzen(f, jetzt, dauer));
        m.Pausiert = false;
        m.PausiertSeitUs = 0;
        ctx.Db.WorldMeta.MapId.Update(m);
        Log.Info($"Karte {mapId}: Editor setzt die Karte fort nach {dauer / US_PRO_S} s Spielzeit Pause " +
                 $"({npcs} NPCs und {geparkt} Nachwachs-/Erholungszeilen verschoben).");
    }

    // Alle zeitabhängigen Felder der NPCs einer Karte um dauer verschieben (Regeln.ZeitenVerschoben).
    private static int NpcZeitenVerschieben(ReducerContext ctx, uint mapId, long dauer)
    {
        var zustaende = new List<NpcZustand>(ctx.Db.NpcZustand.MapId.Filter(mapId));
        foreach (var alt in zustaende)
        {
            ctx.Db.NpcZustand.NpcId.Update(ZustandZeile(Regeln.ZeitenVerschoben(SimZustand(alt), dauer)));
            SIM.SpendeVerschieben(alt.NpcId, dauer);
        }
        return zustaende.Count;
    }

    // Nachwuchs- und Erholungszeilen der Karte (KarteVonKachel(TileId) = MapId) mit neu(FaelligAbUs) umschreiben.
    // Beide Tabellen haben keinen MapId-Index - einmaliger Durchlauf über alle Zeilen, nur beim Pausieren/Fortsetzen.
    private static int FaelligkeitenVerschieben(ReducerContext ctx, uint mapId, Func<long, long> neu)
    {
        var nachwuchs = new List<Nachwuchs>();
        foreach (var n in ctx.Db.Nachwuchs.Iter()) if (KarteVonKachel(n.TileId) == mapId) nachwuchs.Add(n);
        foreach (var n in nachwuchs)
            ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = n.TileId, FaelligAbUs = neu(n.FaelligAbUs) });
        var erholung = new List<Erholung>();
        foreach (var e in ctx.Db.Erholung.Iter()) if (KarteVonKachel(e.TileId) == mapId) erholung.Add(e);
        foreach (var e in erholung)
            ctx.Db.Erholung.TileId.Update(new Erholung { TileId = e.TileId, FaelligAbUs = neu(e.FaelligAbUs) });
        return nachwuchs.Count + erholung.Count;
    }
}
