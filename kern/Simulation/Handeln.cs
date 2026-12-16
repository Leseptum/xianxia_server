namespace Xianxia.Simulation;

// Ein Entscheidungsschritt pro NPC und Tick, in fester Priorität: Alarm (auch Held, Herrschaft) -> kämpfende
// Gruppe: zusammenrücken -> Bedrohung fliehen -> hungrig jagen -> Rudeljagd -> hungrig Kräuter fressen/suchen
// -> Streifzug -> neues Land (Entdecker) -> Bausuche -> zum Bau (paarungsbereit) -> herausfordern (Herrscher, seine Familie
// kämpft mit) -> Qi spenden -> Zusammenhalt -> heilen -> Leerlauf der Charakterzüge (auch Patrouille des Helden) ->
// meditieren -> versammeln (Jedermann) -> mit WanderChance wandern.
// Jeder Zweig setzt k.Aktionen[i] (Einblick, Statistik) - ein neuer Zweig braucht eine neue Aktion.
public static class Handeln
{
    public static void NpcHandeln(KartenZustand k, int i)
    {
        long jetzt = k.Jetzt;
        var m = k.Sp.Messung;
        ref readonly var p = ref ProfilVon(k, i); // Artprofil, angepasst nach Charakterzug und Auren (Narr in der Nähe: später hungrig)
        bool hungrig = IstHungrig(p, k.Zustand[i], jetzt);
        k.Aktionen[i] = (byte)Aktion.Nichts;
        m.Schritt("profil");

        // Alarm: die eigene Gruppe (oder der NPC selbst) wurde angegriffen. Kämpfer (Schaden > 0)
        // stellen den Angreifer, alle anderen fliehen vor ihm - überstimmt die normale Flucht,
        // so verteidigt z. B. ein Wolfsrudel ein Mitglied gegen einen Spieler.
        var feind = AlarmZiel(k, i, jetzt);
        m.Schritt("alarm");
        if (!feind.Gefunden) feind = HeldenAlarm(k, i, jetzt); // Held: hilft jedem angegriffenen Menschen
        m.Schritt("heldenalarm");
        if (!feind.Gefunden) feind = HerrschaftsAlarm(k, i, jetzt); // Familien einer Herrschaft verteidigen einander
        if (feind.Gefunden)
        {
            k.Aktionen[i] = (byte)(p.Schaden > 0 ? Aktion.AlarmAngriff : Aktion.AlarmFlucht);
            if (p.Schaden > 0 && Beschuetzen(k, i, feind, jetzt)) return; // Fürsorger stellt sich dazwischen
            if (p.Schaden > 0)
            {
                if (!AusDerFerne(k, i, feind.X, feind.Y)) Laufen(k, i, feind.X, feind.Y, weg: false, sprint: true); // Magier 5
                ZielAngreifenWennNah(k, i, feind, jetzt);
            }
            else
            {
                Laufen(k, i, feind.X, feind.Y, weg: true, sprint: true);
            }
            return;
        }
        // Die Gruppe kämpft, der Feind ist aber außer Reichweite: Kämpfer rücken zusammen.
        if (p.Schaden > 0 && KampfSammeln(k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.KampfSammeln; return; }
        m.Schritt("kampfsammeln");

        var bedrohung = NaechstesZiel(k, i, p.BedrohungMaske, p.FliehtVorSpielern, p.Wahrnehmungsradius, ohneVertraute: true);
        m.Schritt("bedrohung");
        if (bedrohung.Gefunden)
        {
            k.Aktionen[i] = (byte)Aktion.Flucht;
            Laufen(k, i, bedrohung.X, bedrohung.Y, weg: true, sprint: true);
            return;
        }

        if (hungrig && p.BeuteMaske != 0 && (p.Ernaehrung == Ernaehrung.Fleisch || p.Ernaehrung == Ernaehrung.Alles))
        {
            var beute = NaechstesZiel(k, i, p.BeuteMaske, p.GreiftSpielerAn, p.Wahrnehmungsradius, deckung: true);
            if (beute.Gefunden)
            {
                k.Aktionen[i] = (byte)Aktion.Jagd;
                if (beute.NpcIndex >= 0) RudelzielMelden(k, i, beute.NpcIndex, jetzt);
                var vorher = k.Npcs[i];
                var ausdauerVorher = AusdauerJetzt(p, k.Zustand[i], jetzt, out _);
                if (!AusDerFerne(k, i, beute.X, beute.Y)) Laufen(k, i, beute.X, beute.Y, weg: false, sprint: true);
                JagdZaehlen(k, i, Cheb(vorher.PosX, vorher.PosY, beute.X, beute.Y), vorher.PosX, vorher.PosY, beute.NpcIndex, ausdauerVorher);
                ZielAngreifenWennNah(k, i, beute, jetzt);
                return;
            }
        }

        m.Schritt("jagd");
        // Rudeljagd: ein Mitglied jagt gerade -> mitlaufen, auch satt (sonst steht der Rest beim
        // Riss zu weit weg, um mitzufressen - Insel-Versuch: zwei von vier Wölfen nie satt).
        if (Rudeljagd(k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.Rudeljagd; return; }
        m.Schritt("rudeljagd");

        if (hungrig && (p.Ernaehrung == Ernaehrung.Pflanzen || p.Ernaehrung == Ernaehrung.Alles))
        {
            if (KraeuterFressen(k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.Fressen; return; }
            m.Schritt("kraeuterfressen");
            if (FutterSuchen(k, i, out int fx, out int fy))
            {
                k.Aktionen[i] = (byte)Aktion.FutterSuche;
                // Gefressen wird nur auf der eigenen Kachel - also drauftreten. Ohne betreten
                // blieben Pflanzenfresser neben dem Futter stehen und verhungerten (Langzeittest:
                // 700 Hasen am Limit verhungernd neben vollem Wald).
                Laufen(k, i, fx, fy, weg: false, sprint: false, betreten: true);
                return;
            }
        }

        // Hungrig, aber nichts in Sicht: gezielt auf Streifzug gehen statt nur gelegentlich zu
        // wandern - sonst finden Jäger ihre Beute kaum (Langzeittest: Wölfe verhungerten).
        // In Gruppen streift nur der Gründer, der Rest folgt über den Zusammenhalt.
        m.Schritt("futtersuchen");
        if (hungrig && p.WandertBeiLeerlauf && Streifzug(k, i)) { k.Aktionen[i] = (byte)Aktion.Streifzug; return; }
        m.Schritt("streifzug");

        // Gruppe ohne Bau (frisch abgespalten, neu gebildet, Bau übermalt): alle Mitglieder ziehen zu
        // einem freien Bauplatz, dort wird gegraben. Ersetzt das Abwandern aus dem Gedränge - das staute
        // die Wölfe an der Küste, wo sie sich gegenseitig die Fortpflanzung sperrten (08.12.2026).
        // Entdecker ab Stufe 5: seine neue Familie zieht erst umher, bevor sie in neuem Land einen Bauplatz sucht.
        if (NeuesLandZiehen(k, i, jetzt)) return;
        if (BauSuchen(k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.BauSuchen; return; }
        m.Schritt("bausuchen");

        // Paarungsbereit (also satt): zum eigenen Bau gehen und dort auf die Fortpflanzungsprüfung warten.
        if (ZumBau(k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.ZumBau; return; }
        m.Schritt("zumbau");

        // Regierender Herrscher: Oberhäupter fremder Familien in Reichweite herausfordern (Herrschaft.cs); seine
        // Familie kämpft mit.
        if (Herausfordern(k, i, hungrig, jetzt)) return;
        if (HerausforderungFolgen(k, i, hungrig, jetzt)) return;

        // Sammelfähige Menschen mit genug Qi gehen zu einem Empfänger und spenden (Kultivierung.cs) - vor dem
        // Zusammenhalt, sonst zöge der den Spender unterwegs zurück.
        if (KultivierungSpenden(k, i, hungrig, jetzt)) return;
        m.Schritt("spenden");

        // Zusammenhalt: zu weit vom Gruppenmittelpunkt entfernt -> zurück zur Gruppe.
        var gid = k.Zustand[i].GruppeId;
        if (gid != 0 && k.Gruppen.TryGetValue(gid, out var gruppe) && gruppe.Anzahl > 1 && !OhneZusammenhalt(k, i)
            && !Patrouilliert(k, i)) // Held auf einer Etappe zwischen den Langhäusern
        {
            var n = k.Npcs[i];
            if (Cheb(n.PosX, n.PosY, gruppe.MitteX, gruppe.MitteY) > GRUPPEN_RADIUS)
            {
                k.Aktionen[i] = (byte)Aktion.Zusammenhalt;
                Laufen(k, i, gruppe.MitteX, gruppe.MitteY, weg: false, sprint: false);
                return;
            }
        }

        m.Schritt("zusammenhalt");
        // Charakterzüge im Leerlauf: Fürsorger heilt, Narr ist unberechenbar, Entdecker zieht umher.
        if (Heilen(k, i, hungrig, jetzt)) return;
        m.Schritt("heilen");
        if (ZugLeerlauf(k, i, hungrig)) return;
        m.Schritt("zugleerlauf");

        // Satt und untätig: sammelfähige Menschen meditieren statt zu wandern.
        if (KultivierungMeditieren(k, i, hungrig)) return;
        m.Schritt("meditieren");

        // Statt zu wandern: zum Jedermann der Familie/Herrschaft (Gemeinschaft, Stufe 3).
        if (Versammeln(k, i, hungrig)) return;

        if (p.WandertBeiLeerlauf && k.Rng.NextDouble() < p.WanderChance)
        {
            var n = k.Npcs[i];
            if (ZufaelligerSchritt(k.Rng, k.Boeden, k.Belegt, n.PosX, n.PosY, out short wx, out short wy))
            {
                k.Aktionen[i] = (byte)Aktion.Wandern;
                Bewegen(k, i, wx, wy);
            }
        }
    }

    // Gruppenmitglied, dessen Gründer noch führt? Dann folgt es über den Zusammenhalt.
    public static bool FolgtGruender(KartenZustand k, int i)
    {
        if (OhneZusammenhalt(k, i)) return false; // Entdecker streift selbst
        var z = k.Zustand[i];
        return z.GruppeId != 0 && z.GruppeId != k.Npcs[i].NpcId && k.IndexVonId.TryGetValue(z.GruppeId, out int gruender)
            && !k.Tot[gruender] && k.Zustand[gruender].GruppeId == z.GruppeId;
    }
}
