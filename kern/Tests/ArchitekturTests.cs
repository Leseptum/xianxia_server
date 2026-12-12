using Xunit;

namespace Xianxia.Tests;

// Die Schichten dürfen nur nach unten zeigen:
//   spacetimedb (Modul) -> Xianxia.Simulation -> Xianxia.Welt
// Keine der Bibliotheken kennt SpacetimeDB - sonst ließen sie sich nicht ohne Datenbank testen.
public class ArchitekturTests
{
    private static string[] Referenzen(Type t) =>
        t.Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();

    [Fact]
    public void Welt_haengt_von_nichts_Eigenem_ab()
    {
        var refs = Referenzen(typeof(Xianxia.Welt.Karte));
        Assert.DoesNotContain(refs, r => r.StartsWith("Xianxia"));
        Assert.DoesNotContain(refs, r => r.StartsWith("SpacetimeDB"));
    }

    [Fact]
    public void Simulation_haengt_nur_an_Welt()
    {
        var refs = Referenzen(typeof(Xianxia.Simulation.KartenZustand));
        Assert.Equal(new[] { "Xianxia.Welt" }, refs.Where(r => r.StartsWith("Xianxia")).ToArray());
        Assert.DoesNotContain(refs, r => r.StartsWith("SpacetimeDB"));
    }
}
