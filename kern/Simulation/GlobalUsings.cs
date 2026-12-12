// Innerhalb der Simulation rufen sich die Teilbereiche (Bewegung, Kampf, Baue, ...) gegenseitig ohne
// Klassenpräfix auf - die Aufteilung in Klassen ist Ordnung nach Thema, keine Kapselung. Nach außen
// (SpacetimeDB-Modul, Tests) zählt die öffentliche Oberfläche: KartenZustand, Tick, ISimWelt, SimSpeicher,
// die Daten-Structs und die Formeln.
global using static Xianxia.Welt.Karte;
global using static Xianxia.Welt.Gelaende;
global using static Xianxia.Welt.SimZeit;
global using static Xianxia.Welt.Wege.Schritte;
global using static Xianxia.Simulation.Arten;
global using static Xianxia.Simulation.Regeln;
global using static Xianxia.Simulation.Statistik;
global using static Xianxia.Simulation.NpcLeben;
global using static Xianxia.Simulation.Bewegung;
global using static Xianxia.Simulation.Kampf;
global using static Xianxia.Simulation.Futter;
global using static Xianxia.Simulation.Baue;
global using static Xianxia.Simulation.Gruppen;
global using static Xianxia.Simulation.Kultivierung;
global using static Xianxia.Simulation.Charakterzuege;
global using static Xianxia.Simulation.Herrschaft;
global using static Xianxia.Simulation.Einblick;
global using static Xianxia.Simulation.Handeln;
global using static Xianxia.Simulation.Oekologie;
global using Xianxia.Welt;
