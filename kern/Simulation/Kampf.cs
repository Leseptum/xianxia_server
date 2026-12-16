namespace Xianxia.Simulation;

// Wahrnehmung (Ziele suchen), Alarm, Angriffe, Rudeljagd und das Teilen der Beute.
public static class Kampf
{
    // Nächstes Ziel (NPC-Art in artMaske, optional plus Spieler) innerhalb radius, nach
    // Tschebyschew-Distanz - bei mehreren Treffern gewinnt das nächste.
    // deckung: NPCs im Wald zählen erst ab WALD_SICHT Nähe (Jagd - Wald ist Rückzugsort der Beute).
    // ohneVertraute: Menschen, denen Tiere vertrauen (Unschuldiger), zählen nicht (Flucht).
    public static Ziel NaechstesZiel(KartenZustand k, int self, ushort artMaske, bool inklusiveSpieler, int radius,
        bool deckung = false, bool ohneVertraute = false)
    {
        var ziel = Ziel.Keins;
        var s = k.Npcs[self];
        int besteDistanz = radius + 1;

        // Keine lebende Art der Maske auf der Karte (z. B. hungrige Menschen auf einer Karte ohne Hasen): nichts absuchen.
        if (artMaske != 0)
        {
            bool vorhanden = false;
            for (int a = 0; a < NPC_ARTEN; a++)
                if ((artMaske & (1 << a)) != 0 && k.ArtAnzahl[a] > 0) { vorhanden = true; break; }
            if (!vorhanden) artMaske = 0;
        }

        if (artMaske != 0)
        {
            int cy1 = Raster.Zy(s.PosY + radius), cx1 = Raster.Zx(s.PosX + radius);
            for (int cy = Raster.Zy(s.PosY - radius); cy <= cy1; cy++)
            for (int cx = Raster.Zx(s.PosX - radius); cx <= cx1; cx++)
            {
                var zelle = k.Raster.Zelle(cx, cy);
                if (zelle == null) continue;
                for (int t = 0; t < zelle.Count; t++)
                {
                    int j = zelle[t];
                    if (j == self || k.Tot[j]) continue;
                    var other = k.Npcs[j];
                    if ((artMaske & (1 << other.Art)) == 0) continue;
                    if (ohneVertraute && k.Vertraut.Length > 0 && k.Vertraut[j]) continue; // Unschuldiger: Tiere fliehen nicht
                    int dist = Cheb(other.PosX, other.PosY, s.PosX, s.PosY);
                    if (dist < besteDistanz)
                    {
                        if (deckung && dist > WALD_SICHT && ImWald(k, other.PosX, other.PosY)) continue;
                        besteDistanz = dist;
                        ziel = new Ziel { Gefunden = true, X = other.PosX, Y = other.PosY, NpcIndex = j, SpielerIndex = -1 };
                    }
                }
            }
        }

        if (inklusiveSpieler)
        {
            for (int j = 0; j < k.Spieler.Count; j++)
            {
                var p = k.Spieler[j];
                int px = (int)Math.Round(p.PosX), py = (int)Math.Round(p.PosY);
                int dist = Cheb(px, py, s.PosX, s.PosY);
                if (dist < besteDistanz)
                {
                    besteDistanz = dist;
                    ziel = new Ziel { Gefunden = true, X = px, Y = py, NpcIndex = -1, SpielerIndex = j };
                }
            }
        }
        return ziel;
    }

    // Aktiver Feind des NPCs: der Gruppenalarm, sonst der eigene (Einzelgänger verteidigen
    // sich selbst). Nur, solange der Feind lebt/auf der Karte ist und innerhalb ALARM_RADIUS steht.
    // Beide werden geprüft: steht der Feind der Gruppe außer Reichweite, zählt der eigene Angreifer daneben
    // trotzdem (vorher verdeckte ein aktiver Gruppenalarm den eigenen Feind ganz).
    public static Ziel AlarmZiel(KartenZustand k, int i, long jetzt)
    {
        var z = k.Zustand[i];
        if (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var g) && g.FeindBisUs > jetzt)
        {
            var gruppenFeind = FeindInReichweite(k, i, g.FeindNpcId, g.FeindSpielerId);
            if (gruppenFeind.Gefunden) return gruppenFeind;
        }
        if (z.FeindBisUs > jetzt) return FeindInReichweite(k, i, z.FeindNpcId, z.FeindSpielerId);
        return Ziel.Keins;
    }

    // Kämpft die Gruppe (Alarm aktiv), sieht dieses Mitglied den Feind aber nicht in ALARM_RADIUS: Kämpfer rücken
    // zur Gruppenmitte auf (enger als der normale Zusammenhalt) und halten dort, bis der Alarm abläuft - so kämpft
    // die Gruppe geschlossen, statt dass ein Teil weiterfrisst oder wegwandert. Nutzer, 12.12.2026.
    public static bool KampfSammeln(KartenZustand k, int i, long jetzt)
    {
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.Gruppen.TryGetValue(gid, out var g) || g.Anzahl <= 1 || g.FeindBisUs <= jetzt) return false;
        if (OhneZusammenhalt(k, i)) return false; // Entdecker zieht allein umher
        var n = k.Npcs[i];
        int mx = g.MitteX, my = g.MitteY;
        if (Cheb(n.PosX, n.PosY, mx, my) > KAMPF_GRUPPEN_RADIUS) Laufen(k, i, mx, my, weg: false, sprint: false);
        else { k.AktZielGesetzt[i] = true; k.AktZielX[i] = (short)mx; k.AktZielY[i] = (short)my; }
        return true;
    }

    // Feind (NPC oder Spieler) als Ziel, wenn er lebt bzw. online auf der Karte ist und in ALARM_RADIUS steht.
    public static Ziel FeindInReichweite(KartenZustand k, int i, ulong feindNpc, ulong feindSpieler)
    {
        var n = k.Npcs[i];
        if (feindNpc != 0 && k.IndexVonId.TryGetValue(feindNpc, out int j) && !k.Tot[j] && j != i)
        {
            var f = k.Npcs[j];
            if (Cheb(f.PosX, f.PosY, n.PosX, n.PosY) <= ALARM_RADIUS)
                return new Ziel { Gefunden = true, X = f.PosX, Y = f.PosY, NpcIndex = j, SpielerIndex = -1 };
        }
        if (feindSpieler != 0)
        {
            for (int s = 0; s < k.Spieler.Count; s++)
            {
                if (k.Spieler[s].PlayerId != feindSpieler) continue;
                int px = (int)Math.Round(k.Spieler[s].PosX), py = (int)Math.Round(k.Spieler[s].PosY);
                if (Cheb(px, py, n.PosX, n.PosY) <= ALARM_RADIUS)
                    return new Ziel { Gefunden = true, X = px, Y = py, NpcIndex = -1, SpielerIndex = s };
            }
        }
        return Ziel.Keins;
    }

    // Greift das Ziel (NPC oder Spieler) an, falls es nach dem Laufen in Reichweite steht (AngriffsReichweite: der
    // Magier ab Stufe 5 aus der Ferne, für Qi).
    public static void ZielAngreifenWennNah(KartenZustand k, int i, Ziel ziel, long jetzt)
    {
        var n = k.Npcs[i];
        int reichweite = AngriffsReichweite(k, i);
        int abstand;
        if (ziel.NpcIndex >= 0)
        {
            if (k.Tot[ziel.NpcIndex]) return;
            var f = k.Npcs[ziel.NpcIndex];
            abstand = Cheb(n.PosX, n.PosY, f.PosX, f.PosY);
            if (abstand > reichweite) return;
            if (abstand > NPC_ANGRIFF_REICHWEITE) ZauberWirken(k, i);
            NpcGreiftNpcAn(k, i, ziel.NpcIndex, jetzt);
        }
        else if (ziel.SpielerIndex >= 0)
        {
            var sp = k.Spieler[ziel.SpielerIndex];
            abstand = Cheb(n.PosX, n.PosY, (int)Math.Round(sp.PosX), (int)Math.Round(sp.PosY));
            if (abstand > reichweite) return;
            if (abstand > NPC_ANGRIFF_REICHWEITE) ZauberWirken(k, i);
            NpcGreiftSpielerAn(k, i, ziel.SpielerIndex, jetzt);
        }
    }

    // Schaden am Spieler; bei 0 HP: Respawn am Spawnpunkt der Karte mit vollen HP und halbem Qi.
    public static void NpcGreiftSpielerAn(KartenZustand k, int angreifer, int spielerIndex, long jetzt)
    {
        var pa = ProfilVon(k, angreifer);
        if (pa.Schaden == 0) return;
        // Frische Zeile lesen: der Spieler kann sich seit dem Laden bewegt haben (UpdatePosition
        // läuft zwischen den Ticks, nicht während) - die Liste kennt aber nur den Tick-Anfang.
        var aktuell = k.Welt.SpielerLesen(k.Spieler[spielerIndex].PlayerId);
        if (aktuell == null) return;
        var sp = aktuell.Value;

        int hp = sp.Hp - pa.Schaden;
        if (hp <= 0)
        {
            var (sx, sy) = k.Welt.SpawnPunkt(sp.MapId);
            sp.PosX = sx;
            sp.PosY = sy;
            sp.Hp   = sp.HpMaximum;
            sp.Qi  /= 2;
            sp.Tode++;
            k.Sp.Log.Info($"{sp.Name} wurde von {(NpcArt)k.Npcs[angreifer].Art} (#{k.Npcs[angreifer].NpcId}) besiegt.");
            if (pa.BeuteMaske != 0) // ein Jäger wird satt
            {
                k.Zustand[angreifer].LetzteMahlzeitUs = jetzt;
                k.ZustandGeaendert[angreifer] = true;
            }
        }
        else
        {
            sp.Hp = (ushort)hp;
        }
        k.Welt.SpielerSchreiben(sp);
        k.Spieler[spielerIndex] = sp;
    }

    public static void NpcGreiftNpcAn(KartenZustand k, int angreifer, int opfer, long jetzt)
    {
        var pa = ProfilVon(k, angreifer);
        if (pa.Schaden == 0) return;
        int hp = k.Npcs[opfer].Hp - pa.Schaden;
        if (hp <= 0)
        {
            bool istBeute = (pa.BeuteMaske & (1 << k.Npcs[opfer].Art)) != 0;
            Zaehlen(Zaehler(k).Gerissen, k.Npcs[opfer].Art);
            NpcSterben(k, opfer);
            HerausforderungEntschieden(k, angreifer, opfer); // Oberhaupt eines herausgeforderten Hauses gefallen?
            if (istBeute) // Verteidigungs-Kills machen nicht satt
            {
                if (k.Npcs[angreifer].Art < NPC_ARTEN) Verhalten(k).Risse[k.Npcs[angreifer].Art]++;
                BeuteTeilen(k, angreifer, jetzt); // macht auch den Jäger satt
            }
        }
        else
        {
            k.Npcs[opfer].Hp = (ushort)hp;
            k.NpcGeaendert[opfer] = true;
            ref var zo = ref k.Zustand[opfer];
            zo.FeindNpcId = k.Npcs[angreifer].NpcId;
            zo.FeindSpielerId = 0;
            zo.FeindBisUs = jetzt + ALARM_S * US_PRO_S;
            k.ZustandGeaendert[opfer] = true;
            if (k.Npcs[opfer].Art == (byte)NpcArt.Mensch) k.Angegriffen.Add(opfer); // Helden sehen ihn noch in diesem Tick
        }
    }

    // ---------------------------------------------------------------- Rudeljagd

    // Gruppe -> (Beute-NpcId, gültig bis), in SimSpeicher.Rudelziele. NpcIds sind kartenübergreifend eindeutig.
    public static void RudelzielMelden(KartenZustand k, int jaeger, int beute, long jetzt)
    {
        ulong gid = k.Zustand[jaeger].GruppeId;
        if (gid == 0 || NPC_VERHALTEN[k.Npcs[jaeger].Art].Ernaehrung != Ernaehrung.Fleisch) return;
        k.Sp.Rudelziele[gid] = (k.Npcs[beute].NpcId, jetzt + RUDELJAGD_S * US_PRO_S);
    }

    public static bool Rudeljagd(KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        if (p.Ernaehrung != Ernaehrung.Fleisch || p.BeuteMaske == 0) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.Sp.Rudelziele.TryGetValue(gid, out var rz) || rz.BisUs <= jetzt) return false;
        if (!k.IndexVonId.TryGetValue(rz.Beute, out int b) || k.Tot[b]) return false;
        var n = k.Npcs[i];
        var f = k.Npcs[b];
        int abstand = Cheb(n.PosX, n.PosY, f.PosX, f.PosY);
        if (abstand > RUDEL_RADIUS + p.Wahrnehmungsradius) return false;
        if (abstand > WALD_SICHT && ImWald(k, f.PosX, f.PosY)) return false; // Deckung wie bei der eigenen Jagd

        var ziel = new Ziel { Gefunden = true, X = f.PosX, Y = f.PosY, NpcIndex = b, SpielerIndex = -1 };
        Laufen(k, i, f.PosX, f.PosY, weg: false, sprint: true);
        ZielAngreifenWennNah(k, i, ziel, jetzt);
        return true;
    }

    public static bool ImWald(KartenZustand k, int x, int y) =>
        x >= 0 && x < WELT_BREITE && y >= 0 && y < WELT_HOEHE && k.Boeden[x + y * WELT_BREITE] == (byte)Boden.Waldboden;

    internal static void RudelzieleAufraeumen(SimSpeicher sp, long jetzt)
    {
        var alt = new List<ulong>();
        foreach (var e in sp.Rudelziele) if (e.Value.BisUs <= jetzt) alt.Add(e.Key);
        foreach (var gid in alt) sp.Rudelziele.Remove(gid);
    }

    // Ein Rudel teilt die Beute: der Jäger und die Gruppenmitglieder in RUDEL_RADIUS bekommen je
    // 1/n einer Mahlzeit (HungrigNachS/n Sättigung, zur vorhandenen dazu; ein bestehendes Defizit
    // verfällt wie bei einer ganzen Mahlzeit). Früher machte ein Hase das ganze Rudel satt - ein
    // Rudel fraß so ein Fünftel dessen, was fünf Einzelwölfe fressen, und die Wölfe blieben
    // Statisten (Versuch 2026-11-29: 6 h lang 4-6 Wölfe pro Rudel, Hasen wie ohne Wölfe).
    // Nachwuchs kostet Beute (RissBonusS): der Riss verkürzt den Fortpflanzungs-Cooldown aller Esser,
    // geteilt durch ihre Zahl - ein Rudel verdient pro Hase so viel wie ein Einzelgänger. Gutschrift
    // nur bis "jetzt bereit", kein Ansparen darüber hinaus.
    public static void BeuteTeilen(KartenZustand k, int jaeger, long jetzt)
    {
        var esser = new List<int> { jaeger };
        ulong gid = k.Zustand[jaeger].GruppeId;
        if (gid != 0)
        {
            var n = k.Npcs[jaeger];
            int radius = RUDEL_RADIUS;
            foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, radius))
            {
                if (j == jaeger || k.Tot[j] || k.Zustand[j].GruppeId != gid) continue;
                if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > radius) continue;
                esser.Add(j);
            }
        }
        if (AuraHat(k, jaeger, AURA_GEMEINSCHAFT)) GemeinschaftIsstMit(k, jaeger, esser, jetzt); // Jedermann 3
        foreach (int j in esser)
        {
            var p = ProfilVon(k, j);
            ref var z = ref k.Zustand[j];
            long voll = (long)p.HungrigNachS * US_PRO_S;
            z.LetzteMahlzeitUs = Math.Min(jetzt, Math.Max(z.LetzteMahlzeitUs, jetzt - voll) + voll / esser.Count);
            k.ZustandGeaendert[j] = true;
            if (p.RissBonusS == 0) continue;
            long fruehestens = jetzt - (long)p.ReproCooldownS * US_PRO_S; // so weit zurück = sofort bereit
            if (z.LetzteFortpflanzungUs <= fruehestens) continue;
            z.LetzteFortpflanzungUs = Math.Max(fruehestens, z.LetzteFortpflanzungUs - (long)p.RissBonusS * US_PRO_S / esser.Count);
            k.ZustandGeaendert[j] = true;
        }
    }
}
