// Editor-Beobachtung: einen NPC beobachten (NpcEinblick, im Tick geschrieben von EinblickeSchreiben) und die
// Artprofile (NpcProfil) mit Xianxia.Simulation.Arten.NPC_VERHALTEN abgleichen.
public static partial class Module
{
    // Editor: NPC zur Beobachtung auswählen (npcId = 0 beendet sie). Die Zeile wird sofort mit
    // dem gespeicherten Zustand gefüllt; Aktion/Ziel/Gruppengröße liefert der nächste NpcTick.
    [SpacetimeDB.Reducer]
    public static void NpcBeobachten(ReducerContext ctx, ulong npcId)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");

        var npc = npcId == 0 ? null : ctx.Db.Npc.NpcId.Find(npcId);
        var zustand = npcId == 0 ? null : ctx.Db.NpcZustand.NpcId.Find(npcId);
        if (npc == null || zustand == null)
        {
            ctx.Db.NpcEinblick.Beobachter.Delete(ctx.Sender);
            return;
        }

        // Außerhalb des Ticks gibt es kein Profil pro NPC - Artprofil, der nächste NpcTick schreibt die angepassten Werte.
        var zeile = EinblickZeile(ctx.Sender, Einblick.EinblickBerechnen(SimNpc(npc.Value), SimZustand(zustand.Value),
            Arten.NPC_VERHALTEN[npc.Value.Art], KartenJetzt(ctx, npc.Value.MapId), Aktion.Unbekannt, false, 0, 0, 0));
        if (ctx.Db.NpcEinblick.Beobachter.Find(ctx.Sender) != null) ctx.Db.NpcEinblick.Beobachter.Update(zeile);
        else ctx.Db.NpcEinblick.Insert(zeile);
    }

    // Editor: NpcProfil mit den aktuell kompilierten NPC_VERHALTEN-Konstanten abgleichen.
    [SpacetimeDB.Reducer]
    public static void NpcProfileAbgleichen(ReducerContext ctx)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        ProfileSchreiben(ctx);
    }

    // Modulspeicher: nach jedem Publish leer, also gleicht der erste NpcTick die Profile ab - sonst
    // fehlte eine neue Art im Editor, bis er neu geladen wird (er zeigte dann "unsterblich").
    private static bool PROFILE_ABGEGLICHEN;

    private static void ProfileAbgleichenEinmal(ReducerContext ctx)
    {
        if (PROFILE_ABGEGLICHEN) return;
        ProfileSchreiben(ctx);
        PROFILE_ABGEGLICHEN = true;
        Log.Info($"Zeilen-Zuordnung Tabelle <-> Simulation: {(GLEICHES_LAYOUT ? "umgedeutet (gleiches Layout)" : "feldweise (Layout weicht ab)")}");
    }

    private static void ProfileSchreiben(ReducerContext ctx)
    {
        for (byte art = 0; art < Arten.NPC_ARTEN; art++)
        {
            var p = Arten.NPC_VERHALTEN[art];
            var zeile = new NpcProfil
            {
                Art                 = art,
                WandertBeiLeerlauf  = p.WandertBeiLeerlauf,
                WanderChance        = p.WanderChance,
                Wahrnehmungsradius  = p.Wahrnehmungsradius,
                BeuteMaske          = p.BeuteMaske,
                BedrohungMaske      = p.BedrohungMaske,
                FliehtVorSpielern   = p.FliehtVorSpielern,
                Ernaehrung          = (byte)p.Ernaehrung,
                SprintSchritte      = p.SprintSchritte,
                SprintDauerS        = p.SprintDauerS,
                ErholungS           = p.ErholungS,
                Schaden             = p.Schaden,
                HpMaximum           = Arten.NPC_HP[art],
                Masse               = p.Masse,
                SpawnGewicht        = p.SpawnGewicht,
                HungrigNachS        = p.HungrigNachS,
                VerhungertNachS     = p.VerhungertNachS,
                LebensdauerS        = p.LebensdauerS,
                ErwachsenAbS        = Arten.ErwachsenAbS(p),
                ReproCooldownS      = p.ReproCooldownS,
                Wurfgroesse         = p.Wurfgroesse,
                GruppeMin           = p.GruppeMin,
                GruppeMax           = p.GruppeMax,
                GreiftSpielerAn     = p.GreiftSpielerAn,
            };
            if (ctx.Db.NpcProfil.Art.Find(art) != null) ctx.Db.NpcProfil.Art.Update(zeile);
            else ctx.Db.NpcProfil.Insert(zeile);
        }
    }
}
