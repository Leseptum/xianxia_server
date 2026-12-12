// Editor: NPCs setzen, verschieben, löschen, Lasttest-Spawn; Menschen Qi und Charakterzug setzen.
// Anlegen/Löschen nur über Xianxia.Simulation.NpcLeben (hält Npc, NpcZustand, Kultivierung und das Gedächtnis zusammen).
public static partial class Module
{
    [SpacetimeDB.Reducer]
    public static void NpcErstellen(ReducerContext ctx, uint mapId, byte art, short x, short y)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (art >= Arten.NPC_ARTEN) throw new Exception($"Unbekannte NPC-Art {art} (Server kennt {Arten.NPC_ARTEN} Arten - Modul veraltet?).");

        // verteilt: zufälliges Alter/Hunger (wie früher beim Kartenspawn) - sonst altern Editor-Tiere im
        // Gleichschritt und sterben alle in derselben Minute (Insel-Versuch).
        NpcLeben.NpcAnlegen(new StdbWelt(ctx), ctx.Rng, mapId, art, x, y, KartenJetzt(ctx, mapId), verteilt: true);
    }

    // Editor: anzahl NPCs einer Art um (x, y) - Herdenarten (GruppeMax > 1) als eine Gruppe,
    // Einzelgänger-Arten nebeneinander ohne Gruppe.
    [SpacetimeDB.Reducer]
    public static void NpcGruppeErstellen(ReducerContext ctx, uint mapId, byte art, short x, short y, byte anzahl)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (art >= Arten.NPC_ARTEN) throw new Exception($"Unbekannte NPC-Art {art} (Server kennt {Arten.NPC_ARTEN} Arten - Modul veraltet?).");
        int n = Math.Clamp((int)anzahl, 1, 12);

        long jetzt = KartenJetzt(ctx, mapId);
        var boeden = BodenKarte(ctx, mapId);
        var belegt = BelegungLaden(ctx, mapId);
        Xianxia.Welt.Wege.Schritte.Belegen(belegt, x, y); // der erste steht, wo geklickt wurde
        bool gruppe = n > 1 && Arten.NPC_VERHALTEN[art].GruppeMax > 1;
        var erster = NpcLeben.NpcAnlegen(new StdbWelt(ctx), ctx.Rng, mapId, art, x, y, jetzt, verteilt: true, gruendetGruppe: gruppe);
        int gesetzt = 1;
        short px = x, py = y;
        for (; gesetzt < n; gesetzt++)
        {
            if (!Xianxia.Welt.Wege.Schritte.ZufaelligerSchritt(ctx.Rng, boeden, belegt, px, py, out short mx, out short my)) break;
            Xianxia.Welt.Wege.Schritte.Belegen(belegt, mx, my);
            NpcLeben.NpcAnlegen(new StdbWelt(ctx), ctx.Rng, mapId, art, mx, my, jetzt, verteilt: true,
                gruppeId: gruppe ? erster.NpcId : 0);
            px = mx; py = my;
        }
        Log.Info($"Karte {mapId}: Editor setzt {gesetzt}x {(NpcArt)art} bei ({x}, {y}){(gruppe ? $" als Gruppe #{erster.NpcId}" : "")}.");
    }

    [SpacetimeDB.Reducer]
    public static void NpcVerschieben(ReducerContext ctx, ulong npcId, short x, short y)
    {
        if (!EditorAuthorized(ctx)) return;
        var npc = ctx.Db.Npc.NpcId.Find(npcId);
        if (npc == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;

        var n = npc.Value;
        n.PosX = x;
        n.PosY = y;
        ctx.Db.Npc.NpcId.Update(n);
    }

    [SpacetimeDB.Reducer]
    public static void NpcLoeschen(ReducerContext ctx, ulong npcId)
    {
        if (!EditorAuthorized(ctx)) return;
        NpcLeben.NpcEntfernen(new StdbWelt(ctx), SIM, npcId);
    }

    // Lasttest-Werkzeug: setzt `anzahl` zufällige NPCs auf zufällige begehbare Kacheln,
    // Arten gleichverteilt.
    [SpacetimeDB.Reducer]
    public static void NpcsMassenSpawnen(ReducerContext ctx, uint mapId, uint anzahl)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        anzahl = Math.Min(anzahl, 10000u);
        long jetzt = KartenJetzt(ctx, mapId);

        uint gesetzt = 0;
        for (int versuch = 0; gesetzt < anzahl && versuch < anzahl * 20; versuch++)
        {
            int x = ctx.Rng.Next(WELT_BREITE), y = ctx.Rng.Next(WELT_HOEHE);
            if (!IstBegehbar(ctx, mapId, x, y)) continue;
            byte art = (byte)ctx.Rng.Next(Arten.NPC_ARTEN);
            NpcLeben.NpcAnlegen(new StdbWelt(ctx), ctx.Rng, mapId, art, (short)x, (short)y, jetzt, verteilt: true,
                gruendetGruppe: Arten.NPC_VERHALTEN[art].GruppeMax > 1);
            gesetzt++;
        }
        Log.Info($"NpcsMassenSpawnen: {gesetzt} NPCs auf Karte {mapId} gesetzt.");
    }

    // Editor: einen Menschen Qi-begabt machen (oder nicht) und sein Qi setzen - zum Testen und Beobachten,
    // weil 1:100 bei wenigen Menschen oft niemanden trifft. Qi wird auf das Maximum begrenzt; ein volles
    // Qi löst beim nächsten Meditieren bzw. der nächsten Spende den Durchbruch aus.
    [SpacetimeDB.Reducer]
    public static void MenschQiSetzen(ReducerContext ctx, ulong npcId, bool qiBegabt, ulong qi)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        var zeile = ctx.Db.Kultivierung.NpcId.Find(npcId);
        if (zeile == null)
        {
            var npc = ctx.Db.Npc.NpcId.Find(npcId);
            if (npc == null || npc.Value.Art != (byte)NpcArt.Mensch) throw new Exception($"NPC #{npcId} ist kein Mensch.");
            zeile = KultivierungZeile(KultivierungsRegeln.KultivierungInitial(ctx.Rng, npcId, npc.Value.MapId)); // Bestand vor dem ersten Tick nach dem Publish
            ctx.Db.Kultivierung.Insert(zeile.Value);
        }
        var q = zeile.Value;
        q.QiBegabt = qiBegabt;
        q.Qi = Math.Min(qi, q.QiMaximum);
        ctx.Db.Kultivierung.NpcId.Update(q);
        SIM.QiPufferVergessen(npcId); // angespartes Meditations-Qi gehört zum alten Stand
        Log.Info($"Karte {q.MapId}: Editor setzt Mensch #{npcId} {(qiBegabt ? "Qi-begabt" : "nicht Qi-begabt")}, Qi {q.Qi}/{q.QiMaximum}.");
    }

    // Editor: Charakterzug und Stufe eines Menschen setzen (zum Testen und Beobachten - Erwachen ist selten).
    // Qi-Maximum folgt der Stufe, Qi wird 0; HP, Rebellen-Trennung und Auren zieht der nächste Tick nach.
    [SpacetimeDB.Reducer]
    public static void MenschZugSetzen(ReducerContext ctx, ulong npcId, byte charakterzug, byte stufe)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        if (charakterzug > Charakterzuege.CHARAKTERZUEGE) throw new Exception($"Unbekannter Charakterzug {charakterzug}.");
        if (stufe > 30) throw new Exception("Stufe höchstens 30.");
        if (charakterzug == 0 && stufe > 0) throw new Exception("Ab Stufe 1 braucht ein Mensch einen Charakterzug.");
        if (charakterzug != 0 && stufe == 0) throw new Exception("Einen Charakterzug gibt es erst ab Stufe 1.");
        var zeile = ctx.Db.Kultivierung.NpcId.Find(npcId);
        if (zeile == null)
        {
            var npc = ctx.Db.Npc.NpcId.Find(npcId);
            if (npc == null || npc.Value.Art != (byte)NpcArt.Mensch) throw new Exception($"NPC #{npcId} ist kein Mensch.");
            zeile = KultivierungZeile(KultivierungsRegeln.KultivierungInitial(ctx.Rng, npcId, npc.Value.MapId));
            ctx.Db.Kultivierung.Insert(zeile.Value);
        }
        var q = zeile.Value;
        q.Charakterzug = charakterzug;
        q.Stufe = stufe;
        q.QiMaximum = KultivierungsRegeln.QiMaximumFuerStufe(stufe);
        q.Qi = 0;
        ctx.Db.Kultivierung.NpcId.Update(q);
        SIM.QiPufferVergessen(npcId); // angespartes Meditations-Qi gehört zum alten Stand
        Log.Info($"Karte {q.MapId}: Editor setzt Mensch #{npcId} auf Stufe {stufe}, {(Charakterzug)charakterzug}.");
    }

    // Für Reducer außerhalb des Ticks (Editor, Spawn): Belegung (NPCs je Kachel) aus den Npc-Zeilen der Karte.
    private static byte[] BelegungLaden(ReducerContext ctx, uint mapId)
    {
        var belegt = new byte[WELT_BREITE * WELT_HOEHE];
        foreach (var n in ctx.Db.Npc.MapId.Filter(mapId))
            if (n.PosX >= 0 && n.PosX < WELT_BREITE && n.PosY >= 0 && n.PosY < WELT_HOEHE) Xianxia.Welt.Wege.Schritte.Belegen(belegt, n.PosX, n.PosY);
        return belegt;
    }
}
