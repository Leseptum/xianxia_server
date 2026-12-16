// NpcTick (jede Spielsekunde, Takt nach Zeitraffer) und OekoTick (5 s echte Zeit, nur Spieler).
//
// Ablauf eines NpcTicks: Spieluhr weiter -> fällige Nachwachs-/Erholungszeilen -> pro nicht pausierter Karte:
// Zeilen laden (KarteLaden: Npc, NpcZustand, Bau, Online-Spieler, Terrain-Cache; auf Karten mit Menschen
// Kultivierung und Lehen) -> Xianxia.Simulation.Tick.Simulieren (Handeln, Statistik, Ökologie) -> geänderte
// Zeilen zurückschreiben (ZustandSpeichern) -> Terrain-Cache -> Einblicke -> einmal pro Spielminute Verlauf.
// Ein Tick ist eine Transaktion und blockiert Spieler-Reducer währenddessen - Seltenes gehört in einen Takt.
public static partial class Module
{
    [SpacetimeDB.Reducer]
    public static void NpcTick(ReducerContext ctx, NpcTickTimer timer)
    {
        var uhr = UhrLesen(ctx);
        // Sicherheitsnetz: SimulationPausieren entfernt den Timer schon; ein noch ausstehender
        // Aufruf oder eine wieder aufgetauchte Timer-Zeile ändert nichts an der Spielzeit.
        if (uhr.Pausiert)
        {
            NpcTimerEntfernen(ctx);
            return;
        }
        uhr.Tick++;
        uhr.ZeitUs += SIM_TICK_US;
        ctx.Db.SimUhr.Id.Update(uhr);
        TimerAbgleichen(ctx, timer, uhr.Faktor);
        ProfileAbgleichenEinmal(ctx);
        long jetzt = uhr.ZeitUs;
        ulong tick = uhr.Tick;

        // Etwa alle 30 s echter Zeit zwei aufeinanderfolgende Ticks vermessen (Messpunkte). Alle Ticks
        // machen dieselbe Arbeit, seit Nachwachsen/Erholung jeden Tick laufen; zwei Stichproben glätten.
        var messung = SIM.Messung;
        messung.TickBeginnen(tick, uhr.Faktor);
        if (messung.Messtick) Log.Info("NpcTick Start");

        // Einzeln pausierte Karten (KartePausieren): kein Tick, ihre fälligen Nachwachs-/Erholungszeilen
        // werden geparkt statt verarbeitet. Karte -> Pausenbeginn.
        var pausiert = new Dictionary<uint, long>();
        foreach (var map in ctx.Db.WorldMeta.Iter())
            if (map.Pausiert) pausiert[map.MapId] = map.PausiertSeitUs;

        int nachgewachsen = RessourcenNachwachsen(ctx, jetzt, pausiert);
        messung.Punkt($"nachwachsen ({nachgewachsen} fällig)");
        int erholt = BodenErholen(ctx, jetzt, pausiert);
        messung.Punkt($"erholung ({erholt} fällig)");
        int gesamt = 0;
        foreach (var map in ctx.Db.WorldMeta.Iter())
            if (!map.Pausiert) gesamt += KarteTicken(ctx, map.MapId, jetzt, tick);
        if (messung.Messtick) Log.Info($"NpcTick Ende: {gesamt} NPCs");
        messung.TickBeenden();
    }

    private static int KarteTicken(ReducerContext ctx, uint mapId, long jetzt, ulong tick)
    {
        var messung = SIM.Messung;
        var k = KarteLaden(ctx, mapId, jetzt, tick);
        if (k == null)
        {
            BaueAufloesen(ctx, mapId); // letzte Tiere z. B. im Editor gelöscht: Baue zerfallen trotzdem
            var leer = Statistik.LeereKarteMinute(SIM, mapId, jetzt);
            if (leer != null) VerlaufSchreiben(ctx, leer.Value);
            return 0;
        }
        Tick.Simulieren(k);
        var (npcGeschrieben, zustandGeschrieben, zustandNeu) = ZustandSpeichern(ctx, k);
        messung.Punkt($"speichern K{mapId} ({npcGeschrieben} npc, {zustandGeschrieben} zustand, {zustandNeu} neu)");
        int terrain = k.BodenAenderungen.Count + k.KraeuterAenderungen.Count + k.SteineAenderungen.Count;
        TerrainAenderungenSpeichern(ctx, k);
        messung.Punkt($"terrain K{mapId} ({terrain} Änderungen)");
        EinblickeSchreiben(ctx, k);
        // Einmal pro Spielminute Bestand loggen und in OekoVerlauf schreiben.
        if (Statistik.NeueVerlaufsMinute(SIM, k.MapId, jetzt)) VerlaufSchreiben(ctx, Statistik.MinuteAbschliessen(k, jetzt));
        messung.Punkt($"einblick_verlauf K{mapId}");
        return k.Lebend;
    }

    // ---------------------------------------------------------------- Laden

    private static KartenZustand? KarteLaden(ReducerContext ctx, uint mapId, long jetzt, ulong tick)
    {
        var messung = SIM.Messung;
        var zeilen = new List<Npc>(ctx.Db.Npc.MapId.Filter(mapId));
        if (zeilen.Count == 0) return null;
        messung.Punkt($"laden_npc K{mapId} ({zeilen.Count})");

        var zustaende = new Dictionary<ulong, NpcZustandDaten>();
        foreach (var z in ctx.Db.NpcZustand.MapId.Filter(mapId)) zustaende[z.NpcId] = SimZustand(z);
        messung.Punkt($"laden_zustand K{mapId}");

        var npcs = NpcsAlsDaten(zeilen);
        var terrain = TerrainCache(ctx, mapId);
        // Die Arrays gehören dem Cache (geteilt): die Simulation kopiert sie vor der ersten Änderung.
        var k = KartenZustand.Aufbauen(mapId, npcs, zustaende, OnlineSpieler(ctx, mapId),
            terrain.Boeden, terrain.Kraeuter, terrain.Steine, terrainGeteilt: true,
            jetzt, tick, new StdbWelt(ctx), ctx.Rng, SIM);
        foreach (var b in ctx.Db.Bau.MapId.Filter(mapId)) k.Baue[b.GruppeId] = (b.X, b.Y, b.Art);
        messung.Punkt($"laden_raster K{mapId}");
        KultivierungLaden(ctx, k);
        messung.Punkt($"laden_aufbau K{mapId}");
        return k;
    }

    private static List<SpielerDaten> OnlineSpieler(ReducerContext ctx, uint mapId)
    {
        var liste = new List<SpielerDaten>();
        foreach (var sp in ctx.Db.Player.MapId.Filter(mapId))
            if (sp.Online) liste.Add(SimSpieler(sp));
        return liste;
    }

    // Nach dem Aufbau, nur auf Karten mit Menschen: Kultivierungs- und Lehen-Zeilen laden, dann bereitet die
    // Simulation sie auf (Kultivierung.Aufbereiten: Maxima, Charakterzüge, Empfänger, Herrschaft). Menschen ohne
    // Zeile - der Bestand von vor dem 11.12.2026 - bekommen eine neue mit gewürfelter Begabung (1:100 Qi-begabt).
    private static void KultivierungLaden(ReducerContext ctx, KartenZustand k)
    {
        if (!k.HatMenschen) return;
        foreach (var q in ctx.Db.Kultivierung.MapId.Filter(k.MapId)) k.Qi[q.NpcId] = SimKultivierung(q);
        SIM.Messung.Punkt($"laden_kult K{k.MapId}");
        // Fehlen Zeilen, einzeln über den Primärschlüssel nachsehen, bevor nachgerüstet wird. Grund (12.12.2026):
        // der MapId-Filter lieferte bei genau 1024 Zeilen (32 Byte je Zeile = 32 KiB) gar nichts - vermutlich ein
        // Pufferfehler der Laufzeit beim exakt gefüllten Lesepuffer. Das Nachrüsten legte dann für alle Menschen
        // doppelte Zeilen an, jeder NpcTick scheiterte, und Karte 2 stand ab 11.12. 20:26 still.
        int geladen = k.Qi.Count, einzeln = 0;
        foreach (var n in k.Npcs)
        {
            if (n.Art != (byte)NpcArt.Mensch || k.Qi.ContainsKey(n.NpcId)) continue;
            var vorhanden = ctx.Db.Kultivierung.NpcId.Find(n.NpcId);
            if (vorhanden != null)
            {
                k.Qi[n.NpcId] = SimKultivierung(vorhanden.Value);
                einzeln++;
                continue;
            }
            k.Qi[n.NpcId] = KultivierungsRegeln.KultivierungInitial(ctx.Rng, n.NpcId, k.MapId);
            k.QiNeu.Add(n.NpcId);
        }
        if (einzeln > 0 && SIM.Messung.Messtick)
            Log.Warn($"KultivierungLaden K{k.MapId}: Filter lieferte {geladen} Zeilen, {einzeln} einzeln nachgeladen, {k.QiNeu.Count} nachgerüstet");
        foreach (var l in ctx.Db.Lehen.MapId.Filter(k.MapId)) k.LehenVon[l.GruppeId] = l.HerrscherId;
        KultivierungsRegeln.Aufbereiten(k);
    }

    // ---------------------------------------------------------------- Speichern

    // Geänderte Npc-/NpcZustand-Zeilen (Tote hat die Simulation schon gelöscht), Kultivierung und Lehen.
    // Rückgabe (geschriebene Npc-Zeilen, NpcZustand-Updates, NpcZustand-Inserts) - für die Messpunkte.
    private static (int Npc, int Zustand, int Neu) ZustandSpeichern(ReducerContext ctx, KartenZustand k)
    {
        Tick.SpeichernVorbereiten(k);
        int npc = 0, zustand = 0, neu = 0;
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i]) continue;
            if (k.NpcGeaendert[i]) { ctx.Db.Npc.NpcId.Update(NpcZeile(k.Npcs[i])); npc++; }
            if (k.ZustandNeu[i])
            {
                var zeile = ZustandZeile(k.Zustand[i]);
                EinfuegenGeprueft("NpcZustand", zeile.NpcId, () => ctx.Db.NpcZustand.Insert(zeile));
                neu++;
            }
            else if (k.ZustandGeaendert[i]) { ctx.Db.NpcZustand.NpcId.Update(ZustandZeile(k.Zustand[i])); zustand++; }
        }
        KultivierungSpeichern(ctx, k);
        HerrschaftSpeichern(ctx, k);
        return (npc, zustand, neu);
    }

    // Neue und geänderte Kultivierungszeilen; Tote hat NpcEntfernen schon gelöscht.
    private static void KultivierungSpeichern(ReducerContext ctx, KartenZustand k)
    {
        foreach (var id in k.QiNeu)
            if (k.Lebt(id))
            {
                var zeile = KultivierungZeile(k.Qi[id]);
                EinfuegenGeprueft("Kultivierung (Nachrüsten)", id, () => ctx.Db.Kultivierung.Insert(zeile));
            }
        foreach (var id in k.QiGeaendert)
            if (k.Lebt(id)) ctx.Db.Kultivierung.NpcId.Update(KultivierungZeile(k.Qi[id]));
    }

    private static void HerrschaftSpeichern(ReducerContext ctx, KartenZustand k)
    {
        foreach (var gid in k.LehenGeloescht) ctx.Db.Lehen.GruppeId.Delete(gid);
        foreach (var gid in k.LehenGeaendert)
        {
            if (!k.LehenVon.TryGetValue(gid, out ulong herr)) continue;
            var zeile = new Lehen { GruppeId = gid, MapId = k.MapId, HerrscherId = herr };
            if (ctx.Db.Lehen.GruppeId.Find(gid) != null) ctx.Db.Lehen.GruppeId.Update(zeile);
            else EinfuegenGeprueft("Lehen", gid, () => ctx.Db.Lehen.Insert(zeile));
        }
    }

    // Für jeden beobachteten NPC dieser Karte die Werte des Ticks schreiben. Meist gibt es keine oder eine Zeile.
    private static void EinblickeSchreiben(ReducerContext ctx, KartenZustand k)
    {
        List<NpcEinblick>? zeilen = null;
        foreach (var e in ctx.Db.NpcEinblick.Iter())
            if (e.MapId == k.MapId) (zeilen ??= new()).Add(e);
        if (zeilen == null) return;

        foreach (var e in zeilen)
        {
            var daten = Einblick.EinblickImTick(k, e.NpcId);
            if (daten != null) ctx.Db.NpcEinblick.Beobachter.Update(EinblickZeile(e.Beobachter, daten.Value));
        }
    }

    // Eine OekoVerlauf-Zeile einfügen und Zeilen älter als VERLAUF_DAUER_S löschen.
    private static void VerlaufSchreiben(ReducerContext ctx, VerlaufDaten v)
    {
        ctx.Db.OekoVerlauf.Insert(new OekoVerlauf
        {
            Id            = 0, // AutoInc
            MapId         = v.MapId,
            ZeitUs        = v.ZeitUs,
            Bestand       = v.Bestand,
            Geboren       = v.Geboren,
            Verhungert    = v.Verhungert,
            Altersschwach = v.Altersschwach,
            Gerissen      = v.Gerissen,
            DurchSpieler  = v.DurchSpieler,
        });
        var alt = new List<ulong>();
        foreach (var z in ctx.Db.OekoVerlauf.MapId.Filter(v.MapId))
            if (z.ZeitUs < v.ZeitUs - Statistik.VERLAUF_DAUER_S * US_PRO_S) alt.Add(z.Id);
        foreach (var id in alt) ctx.Db.OekoVerlauf.Id.Delete(id);
    }

    // ---------------------------------------------------------------- Außerhalb des Ticks

    // Karte geleert oder ohne NPCs: alle Baue der Karte zerfallen (Simulation: Baue.BaueAufloesen).
    private static void BaueAufloesen(ReducerContext ctx, uint mapId)
    {
        var baue = new List<BauDaten>();
        foreach (var b in ctx.Db.Bau.MapId.Filter(mapId)) baue.Add(SimBau(b));
        if (baue.Count == 0) return;
        var aenderungen = Baue.BaueAufloesen(new StdbWelt(ctx), ctx.Rng, mapId, baue, KartenJetzt(ctx, mapId));
        BodenCachePatchen(ctx, mapId, aenderungen);
    }

    // KarteLeerenIntern: alle Lehen der Karte entfernen.
    private static void LehenAufloesen(ReducerContext ctx, uint mapId)
    {
        var lehen = new List<ulong>();
        foreach (var l in ctx.Db.Lehen.MapId.Filter(mapId)) lehen.Add(l.GruppeId);
        foreach (var gid in lehen) ctx.Db.Lehen.GruppeId.Delete(gid);
    }

    // ---------------------------------------------------------------- OekoTick (5 s echte Zeit)

    // Nur noch Spieler: die leben in echter Zeit, unabhängig vom Zeitraffer der NPCs.
    [SpacetimeDB.Reducer]
    public static void OekoTick(ReducerContext ctx, OekoTickTimer timer) => SpielerRegenerieren(ctx);

    private static void SpielerRegenerieren(ReducerContext ctx)
    {
        var verletzt = new List<Player>();
        foreach (var sp in ctx.Db.Player.Iter())
            if (sp.Hp < sp.HpMaximum) verletzt.Add(sp);
        foreach (var sp in verletzt)
        {
            var neu = sp;
            neu.Hp = Regeln.SpielerHpNachRegeneration(sp.Hp, sp.HpMaximum);
            ctx.Db.Player.PlayerId.Update(neu);
        }
    }
}
