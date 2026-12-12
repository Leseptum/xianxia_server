namespace Xianxia.Welt;

// Generator-Parameter einer Karte. Das SpacetimeDB-Modul hat dazu den Reducer-Typ KartenParameter
// (gleiche Felder) und rechnet beim Aufruf um.
public struct GeneratorParameter
{
    public int    Seed;
    public double WasserAnteil;
    public double Skala;
    public byte   Oktaven;
    public double Persistenz;
    public double InselFalloff;
    public double Feuchtigkeit;
    public byte   Fluesse;
}

// Kartengenerator: 1:1-Port von web_client/src/kartengenerator.ts (dort ausführlich kommentiert).
// Im Spiel nur für Init (Standardkarte) gebraucht - Editor-Karten kommen als fertige Bytes über
// KarteSpeichern. Beide Seiten rechnen in double mit denselben Operationen in derselben
// Reihenfolge und demselben PRNG (Mulberry32), daher dieselben Bytes: Init loggt die
// FNV-Prüfsumme, scripts/karten_vorschau.mjs gibt sie für dieselben Parameter aus, und
// Tests/KartengeneratorTests.cs pinnt denselben Wert wie kartengenerator.test.ts.
// Achtung beim Ändern: int/int-Divisionen (in TS gibt es keine) und Rechenreihenfolge.
public static class Kartengenerator
{
    // = STANDARD_PARAMETER in kartengenerator.ts
    public static GeneratorParameter StandardParameter() => new GeneratorParameter
    {
        Seed = 42, WasserAnteil = 0.3, Skala = 0.012, Oktaven = 6, Persistenz = 0.5,
        InselFalloff = 0.3, Feuchtigkeit = 0.5, Fluesse = 6,
    };

    private const double KG_LACUNARITY      = 2.0;
    private const double KG_GRAT_STAERKE    = 0.8;
    private const double KG_SCHNEE_ANTEIL   = 0.03;
    private const double KG_BERG_ANTEIL     = 0.1;
    private const double KG_HOCHLAND_ANTEIL = 0.17;
    private const double KG_SUMPF_HOEHE     = 0.35;
    private const int    KG_FEUCHTE_NAEHE   = 24;
    private const int    KG_FLUSS_ABSTAND   = 28;
    private const int    KG_SEE_MAX         = 260;
    private const int    KG_FURT_ABSTAND    = 12;
    public const int     BYTES_PRO_KACHEL   = 5; // biom, kraeuter, spirit_stones, holz, erz

    private static readonly int[] KG_DX4 = { 1, -1, 0, 0 };
    private static readonly int[] KG_DY4 = { 0, 0, 1, -1 };

    internal sealed class Zufall
    {
        private uint a;
        public Zufall(int seed) { a = unchecked((uint)seed); }
        public double Naechste()
        {
            unchecked
            {
                a += 0x6D2B79F5u;
                uint t = (a ^ (a >> 15)) * (1u | a);
                t = (t + (t ^ (t >> 7)) * (61u | t)) ^ t;
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }
        public int Ganz(int n) => (int)Math.Floor(Naechste() * n);
    }

    private static int TeilSeed(int seed, int k) => unchecked(seed + k * 7919);

    private static int[] KgPermutation(int seed)
    {
        var p = new int[256];
        for (int i = 0; i < 256; i++) p[i] = i;
        var z = new Zufall(seed);
        for (int i = 255; i > 0; i--)
        {
            int j = z.Ganz(i + 1);
            (p[i], p[j]) = (p[j], p[i]);
        }
        var perm = new int[512];
        for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
        return perm;
    }

    private static double KgFade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
    private static double KgLerp(double a, double b, double t) => a + t * (b - a);

    private static double KgGrad(int hash, double x, double y)
    {
        int h = hash & 7;
        double u = h < 4 ? x : y;
        double v = h < 4 ? y : x;
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    private static double KgNoise(int[] perm, double x, double y)
    {
        double fx = Math.Floor(x);
        double fy = Math.Floor(y);
        int xi = (int)fx & 255;
        int yi = (int)fy & 255;
        double xf = x - fx;
        double yf = y - fy;
        double u = KgFade(xf);
        double v = KgFade(yf);
        int aa = perm[perm[xi] + yi];
        int ab = perm[perm[xi] + yi + 1];
        int ba = perm[perm[xi + 1] + yi];
        int bb = perm[perm[xi + 1] + yi + 1];
        return KgLerp(KgLerp(KgGrad(aa, xf, yf), KgGrad(ba, xf - 1, yf), u),
                      KgLerp(KgGrad(ab, xf, yf - 1), KgGrad(bb, xf - 1, yf - 1), u), v);
    }

    private static double KgFbm(int[] perm, double x, double y, int oktaven, double persistenz)
    {
        double wert = 0, amplitude = 1, frequenz = 1, summe = 0;
        for (int i = 0; i < oktaven; i++)
        {
            wert += KgNoise(perm, x * frequenz, y * frequenz) * amplitude;
            summe += amplitude;
            amplitude *= persistenz;
            frequenz *= KG_LACUNARITY;
        }
        return wert / summe;
    }

    private static double Klemme01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    private static double Glatt(double a, double b, double v)
    {
        double t = Klemme01((v - a) / (b - a));
        return t * t * (3 - 2 * t);
    }

    private static double Quantil(double[] sortiert, double q)
    {
        int n = sortiert.Length;
        if (n == 0) return 0;
        int i = (int)Math.Floor(Klemme01(q) * (n - 1));
        if (i < 0) i = 0;
        if (i > n - 1) i = n - 1;
        return sortiert[i];
    }

    // Min-Heap über (Wert, Index), total geordnet - wie Heap in kartengenerator.ts.
    private sealed class KgHeap
    {
        private readonly List<double> werte = new();
        private readonly List<int> idx = new();
        public int Groesse => idx.Count;
        private bool Kleiner(int a, int b)
        {
            double wa = werte[a], wb = werte[b];
            return wa < wb || (wa == wb && idx[a] < idx[b]);
        }
        private void Tausch(int a, int b)
        {
            (werte[a], werte[b]) = (werte[b], werte[a]);
            (idx[a], idx[b]) = (idx[b], idx[a]);
        }
        public void Push(double wert, int index)
        {
            werte.Add(wert);
            idx.Add(index);
            int k = idx.Count - 1;
            while (k > 0)
            {
                int p = (k - 1) >> 1;
                if (!Kleiner(k, p)) break;
                Tausch(k, p);
                k = p;
            }
        }
        public int Pop()
        {
            int oben = idx[0];
            int letzter = idx.Count - 1;
            Tausch(0, letzter);
            werte.RemoveAt(letzter);
            idx.RemoveAt(letzter);
            int n = idx.Count, k2 = 0;
            for (;;)
            {
                int l = 2 * k2 + 1, r = l + 1, m = k2;
                if (l < n && Kleiner(l, m)) m = l;
                if (r < n && Kleiner(r, m)) m = r;
                if (m == k2) break;
                Tausch(k2, m);
                k2 = m;
            }
            return oben;
        }
    }

    private static int[] KgAbstandZu(byte[] quelle, int w, int h, int max)
    {
        int n = w * h;
        var dist = new int[n];
        Array.Fill(dist, max);
        var schlange = new int[n];
        int kopf = 0, ende = 0;
        for (int i = 0; i < n; i++)
            if (quelle[i] != 0) { dist[i] = 0; schlange[ende++] = i; }
        while (kopf < ende)
        {
            int i = schlange[kopf++];
            int d = dist[i] + 1;
            if (d >= max) continue;
            int x = i % w, y = (i - x) / w;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                int j = nx + ny * w;
                if (dist[j] <= d) continue;
                dist[j] = d;
                schlange[ende++] = j;
            }
        }
        return dist;
    }

    // Liefert BYTES_PRO_KACHEL Bytes pro Kachel (Index x + y*w) und die normierte Höhe.
    public static (byte[] Kacheln, double[] Hoehen) KarteGenerieren(GeneratorParameter p, int w, int h)
    {
        int n = w * h;
        int seed = p.Seed;
        int oktaven = Math.Max(1, Math.Min(8, (int)p.Oktaven));

        var permHoehe = KgPermutation(seed);
        var permGrat = KgPermutation(TeilSeed(seed, 1));
        var permFeuchte = KgPermutation(TeilSeed(seed, 2));
        var permKraut = KgPermutation(TeilSeed(seed, 3));
        var permHolz = KgPermutation(TeilSeed(seed, 4));
        var permErz = KgPermutation(TeilSeed(seed, 5));
        var permStein = KgPermutation(TeilSeed(seed, 6));
        var zufall = new Zufall(TeilSeed(seed, 7));

        // ---- 1. Höhe
        var roh = new double[n];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            double nx = x * p.Skala;
            double ny = y * p.Skala;
            double basis = KgFbm(permHoehe, nx, ny, oktaven, p.Persistenz);
            double grat = 1 - Math.Abs(KgFbm(permGrat, nx * 1.1 + 17.31, ny * 1.1 + 41.77, 4, 0.45) * 2.6);
            grat = Klemme01(grat);
            grat = grat * grat * grat * grat;
            double v = basis + KG_GRAT_STAERKE * grat * Glatt(-0.25, 0.15, basis);
            double dx = (2.0 * x) / (w - 1) - 1;
            double dy = (2.0 * y) / (h - 1) - 1;
            double dx2 = dx * dx;
            double dy2 = dy * dy;
            double d = Math.Sqrt(Math.Sqrt(dx2 * dx2 + dy2 * dy2)) + 0.25 * KgFbm(permFeuchte, nx * 1.7 + 71.3, ny * 1.7 + 23.9, 3, 0.5);
            v -= p.InselFalloff * 3.0 * Glatt(0.4, 1.0, d);
            roh[x + y * w] = v;
            if (v < min) min = v;
            if (v > max) max = v;
        }
        double spanne = max - min > 0 ? max - min : 1;
        for (int i = 0; i < n; i++) roh[i] = (roh[i] - min) / spanne;

        double meeresspiegel;
        if (p.WasserAnteil <= 0) meeresspiegel = -1;
        else
        {
            var sortiert = (double[])roh.Clone();
            Array.Sort(sortiert);
            meeresspiegel = Quantil(sortiert, p.WasserAnteil);
        }
        var wasser = new byte[n];
        for (int i = 0; i < n; i++) wasser[i] = roh[i] <= meeresspiegel ? (byte)1 : (byte)0;

        // ---- 2. Flüsse und Seen
        var fluss = new byte[n];
        int anzahlFluesse = Math.Max(0, Math.Min(16, (int)p.Fluesse));
        if (anzahlFluesse > 0)
        {
            var gefuellt = new double[n];
            var abfluss = new int[n];
            Array.Fill(abfluss, -1);
            var besucht = new byte[n];
            var heap = new KgHeap();
            for (int i = 0; i < n; i++)
            {
                int x = i % w, y = (i - x) / w;
                if (wasser[i] != 0 || x == 0 || y == 0 || x == w - 1 || y == h - 1)
                {
                    besucht[i] = 1;
                    gefuellt[i] = roh[i];
                    heap.Push(roh[i], i);
                }
            }
            while (heap.Groesse > 0)
            {
                int i = heap.Pop();
                int x = i % w, y = (i - x) / w;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + KG_DX4[k], ny = y + KG_DY4[k];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int j = nx + ny * w;
                    if (besucht[j] != 0) continue;
                    besucht[j] = 1;
                    gefuellt[j] = roh[j] > gefuellt[i] ? roh[j] : gefuellt[i];
                    abfluss[j] = i;
                    heap.Push(gefuellt[j], j);
                }
            }

            int landAnzahlQ = 0;
            for (int i = 0; i < n; i++) if (wasser[i] == 0) landAnzahlQ++;
            var landHoehen = new double[landAnzahlQ];
            for (int i = 0, k = 0; i < n; i++) if (wasser[i] == 0) landHoehen[k++] = roh[i];
            Array.Sort(landHoehen);
            double quelleMin = Quantil(landHoehen, 0.72);
            double quelleMax = Quantil(landHoehen, 1 - KG_SCHNEE_ANTEIL - KG_BERG_ANTEIL);

            var quellen = new List<int>();
            var flussId = new int[n];

            // true = ganze Senke voll, der Fluss läuft am Überlauf weiter; sonst endet er im See.
            bool SeeFuellen(int start, double spiegel, int id)
            {
                var offen = new KgHeap();
                var gesehen = new HashSet<int> { start };
                offen.Push(roh[start], start);
                int gefuellteKacheln = 0;
                while (offen.Groesse > 0 && gefuellteKacheln < KG_SEE_MAX)
                {
                    int i = offen.Pop();
                    gefuellteKacheln++;
                    if (flussId[i] == 0) { flussId[i] = id; fluss[i] = 1; }
                    int x = i % w, y = (i - x) / w;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = x + KG_DX4[k], ny = y + KG_DY4[k];
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int j = nx + ny * w;
                        if (gesehen.Contains(j) || wasser[j] != 0 || roh[j] >= spiegel) continue;
                        gesehen.Add(j);
                        offen.Push(roh[j], j);
                    }
                }
                return offen.Groesse == 0;
            }

            for (int versuch = 0; versuch < anzahlFluesse * 60 && quellen.Count < anzahlFluesse; versuch++)
            {
                int i = zufall.Ganz(n);
                if (wasser[i] != 0 || flussId[i] != 0 || roh[i] < quelleMin || roh[i] > quelleMax) continue;
                int x = i % w, y = (i - x) / w;
                bool nah = false;
                foreach (int q in quellen)
                {
                    int qx = q % w, qy = (q - qx) / w;
                    if (Math.Abs(qx - x) < KG_FLUSS_ABSTAND && Math.Abs(qy - y) < KG_FLUSS_ABSTAND) { nah = true; break; }
                }
                if (nah) continue;
                quellen.Add(i);
                int id = quellen.Count;

                int laenge = 0;
                int c = i;
                while (c >= 0 && wasser[c] == 0)
                {
                    if (flussId[c] != 0 && flussId[c] != id) break;
                    if (flussId[c] == 0)
                    {
                        laenge++;
                        flussId[c] = id;
                        fluss[c] = laenge % KG_FURT_ABSTAND == 0 ? (byte)2 : (byte)1;
                        if (gefuellt[c] > roh[c] && !SeeFuellen(c, gefuellt[c], id)) break;
                    }
                    c = abfluss[c];
                }
            }
        }

        // ---- 3. Feuchtigkeit
        var nass = new byte[n];
        for (int i = 0; i < n; i++) nass[i] = wasser[i] != 0 || fluss[i] == 1 ? (byte)1 : (byte)0;
        var wasserAbstand = KgAbstandZu(nass, w, h, KG_FEUCHTE_NAEHE);
        var meerAbstand = KgAbstandZu(wasser, w, h, 3);
        var feuchte = new double[n];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = x + y * w;
            double f = KgFbm(permFeuchte, x * p.Skala * 1.3 + 103.7, y * p.Skala * 1.3 + 59.3, 4, 0.5);
            double naehe = 1 - (double)wasserAbstand[i] / KG_FEUCHTE_NAEHE;
            feuchte[i] = f + 0.45 * naehe * naehe;
        }

        int landAnzahl = 0;
        for (int i = 0; i < n; i++) if (wasser[i] == 0 && fluss[i] == 0) landAnzahl++;
        var landH = new double[landAnzahl];
        var landF = new double[landAnzahl];
        for (int i = 0, k = 0; i < n; i++)
            if (wasser[i] == 0 && fluss[i] == 0) { landH[k] = roh[i]; landF[k] = feuchte[i]; k++; }
        Array.Sort(landH);
        Array.Sort(landF);
        double schneeH = Quantil(landH, 1 - KG_SCHNEE_ANTEIL);
        double bergH = Quantil(landH, 1 - KG_SCHNEE_ANTEIL - KG_BERG_ANTEIL);
        double hochH = Quantil(landH, 1 - KG_SCHNEE_ANTEIL - KG_BERG_ANTEIL - KG_HOCHLAND_ANTEIL);
        double sumpfH = Quantil(landH, KG_SUMPF_HOEHE);
        double nassVerschiebung = p.Feuchtigkeit - 0.5;
        double wuesteF = Quantil(landF, 0.16 - 0.3 * nassVerschiebung);
        double waldF = Quantil(landF, 0.55 - 0.4 * nassVerschiebung);
        double sumpfF = Quantil(landF, 0.88 - 0.16 * nassVerschiebung);

        // ---- 4. Biome und Ressourcen
        var kacheln = new byte[n * BYTES_PRO_KACHEL];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int i = x + y * w;
            double v = roh[i];
            double m = feuchte[i];
            Biom biom;
            if (wasser[i] != 0 || fluss[i] == 1) biom = Biom.Wasser;
            else if (fluss[i] == 2) biom = Biom.Strand;
            else if (v > schneeH) biom = Biom.Schnee;
            else if (v > bergH) biom = Biom.Berg;
            else if (meerAbstand[i] <= 1 && v <= sumpfH) biom = Biom.Strand;
            else if (v > hochH) biom = m > waldF ? Biom.Wald : Biom.Ebene;
            else if (m <= wuesteF) biom = Biom.Wueste;
            else if (m > sumpfF && v <= sumpfH) biom = Biom.Sumpf;
            else if (m > waldF) biom = Biom.Wald;
            else biom = Biom.Ebene;

            double sx = x * p.Skala * 2.5;
            double sy = y * p.Skala * 2.5;
            double kraut = Klemme01(0.5 + 1.6 * KgFbm(permKraut, sx + 7.1, sy + 3.3, 3, 0.5));
            double holz = Klemme01(0.5 + 1.6 * KgFbm(permHolz, sx + 11.9, sy + 5.7, 3, 0.5));
            double ader = Klemme01(1 - Math.Abs(KgFbm(permErz, x * p.Skala * 4 + 2.3, y * p.Skala * 4 + 9.1, 2, 0.5)) * 8);
            double stein = Klemme01((KgFbm(permStein, x * p.Skala * 5 + 13.3, y * p.Skala * 5 + 1.9, 2, 0.5) - 0.25) * 4);
            double r1 = zufall.Naechste();
            double r2 = zufall.Naechste();
            double r3 = zufall.Naechste();
            double r4 = zufall.Naechste();

            int kraeuter = 0, holzMenge = 0, erz = 0, steine = 0;
            switch (biom)
            {
                case Biom.Ebene:
                    kraeuter = (int)Math.Floor(2 * kraut + r1);
                    holzMenge = (int)Math.Floor(2 * Glatt(0.55, 0.9, holz) + r2 * 0.999);
                    erz = (int)Math.Floor(2 * ader + r3 * 0.15);
                    steine = (int)Math.Floor(1.5 * stein + r4 * 0.1);
                    break;
                case Biom.Wald:
                    kraeuter = (int)Math.Floor(2 + 6 * kraut + r1);
                    holzMenge = (int)Math.Floor(2 + 4 * holz + r2);
                    erz = (int)Math.Floor(2 * ader + r3 * 0.1);
                    steine = (int)Math.Floor(2 * stein + r4 * 0.1);
                    break;
                case Biom.Sumpf:
                    kraeuter = (int)Math.Floor(1 + 4 * kraut + r1);
                    holzMenge = (int)Math.Floor(holz + r2 * 0.6);
                    steine = (int)Math.Floor(2 * stein + r4 * 0.15);
                    break;
                case Biom.Wueste:
                    kraeuter = (int)Math.Floor(kraut * r1 * 1.2);
                    erz = (int)Math.Floor(3 * ader + r3 * 0.3);
                    steine = (int)Math.Floor(2.5 * stein + r4 * 0.1);
                    break;
                case Biom.Strand:
                    erz = (int)Math.Floor(ader + r3 * 0.1);
                    break;
                case Biom.Berg:
                    erz = (int)Math.Floor(1 + 3 * ader + r3 * 0.999);
                    steine = (int)Math.Floor(5 * stein + r4 * 0.7);
                    break;
                case Biom.Schnee:
                    steine = (int)Math.Floor(5 * stein + r4 * 0.999);
                    break;
            }

            int o = i * BYTES_PRO_KACHEL;
            kacheln[o]     = (byte)biom;
            kacheln[o + 1] = (byte)Math.Min(kraeuter, 8);
            kacheln[o + 2] = (byte)Math.Min(steine, 5);
            kacheln[o + 3] = (byte)Math.Min(holzMenge, 6);
            kacheln[o + 4] = (byte)Math.Min(erz, 4);
        }
        return (kacheln, roh);
    }

    // FNV-1a 32 bit über die Kachel-Bytes - = kachelPruefsumme in kartengenerator.ts.
    public static uint KachelPruefsumme(byte[] kacheln)
    {
        uint h = 0x811C9DC5u;
        unchecked
        {
            foreach (byte b in kacheln) { h ^= b; h *= 0x01000193u; }
        }
        return h;
    }
}
