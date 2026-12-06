// Headless tests for the WW2.Sim assembly (no Unity needed).
// Run: tools/test_sim.sh   (needs mono: mcs + mono)
using System;
using System.Collections.Generic;
using WW2.Sim;

static class SimTests
{
    static int failed, passed;

    static void Check(bool ok, string what)
    {
        if (ok) { passed++; Console.WriteLine("  ok   " + what); }
        else { failed++; Console.WriteLine("  FAIL " + what); }
    }

    static int Main()
    {
        Projection();
        FrontlineStraight();
        Movement();
        ContactAndGround();
        LakeBlocks();
        FormationOrders();
        Clock();
        Breakthrough();
        DefenceHolds();
        RiverCrossing();
        Trapped();
        Recovery();
        Console.WriteLine();
        Console.WriteLine(failed == 0 ? "All " + passed + " checks passed." : failed + " FAILED, " + passed + " passed.");
        return failed == 0 ? 0 : 1;
    }

    // 200 x 100 km test map: west half Germany (Axis), east half USSR. A lake at x 150-160, y 0-20.
    static World MakeWorld(out MapFile map)
    {
        map = new MapFile
        {
            name = "test", projLon = 28, projLat = 52.5f, originX = -725.9f, originY = -941f, earthRadiusKm = 6371,
            widthKm = 200, heightKm = 100, cellsPerKm = 1, gridW = 200, gridH = 100,
            countries = new[]
            {
                new CountryDef { id = 1, code = "GER", name = "Germany", side = "Axis" },
                new CountryDef { id = 2, code = "SOV", name = "Soviet Union", side = "Soviet" },
            }
        };
        map.rivers = new[] { new RiverDef { name = "Testa", major = true, pts = new float[] { 125, 0, 125, 45 } } };
        map.cities = new[] { new CityDef { name = "Testgrad", x = 140, y = 70, tier = 2 } };
        var t = new byte[200 * 100]; var c = new byte[200 * 100];
        for (int y = 0; y < 100; y++)
            for (int x = 0; x < 200; x++)
            {
                int i = y * 200 + x;
                t[i] = (byte)Terrain.Plain;
                c[i] = (byte)(x < 100 ? 1 : 2);
                if (x >= 150 && x < 160 && y < 20) { t[i] = (byte)Terrain.Lake; c[i] = 0; }
            }
        return new World(map, new TerrainGrid(200, 100, 1, t, c));
    }

    static Formation Add(World w, string id, Side side, Echelon e, UnitKind k, float x, float y)
    {
        return w.AddUnit(new Formation { Id = id, Name = id, ShortName = id, Side = side, Echelon = e, Kind = k, X = x, Y = y,
                                         Nation = side == Side.Axis ? "GER" : "SOV" });
    }

    static void Run(World w, int ticks) { for (int i = 0; i < ticks; i++) w.Tick(0f); }

    static void Projection()
    {
        Console.WriteLine("Projection");
        var m = new MapFile { projLon = 28, projLat = 52.5f, originX = -725.9f, originY = -941f, earthRadiusKm = 6371 };
        float wx, wy, mx, my;
        m.Project(21.01, 52.23, out wx, out wy);     // Warsaw
        m.Project(37.62, 55.75, out mx, out my);     // Moscow
        double lon, lat;
        m.Unproject(wx, wy, out lon, out lat);
        Check(Math.Abs(lon - 21.01) < 1e-3 && Math.Abs(lat - 52.23) < 1e-3, "round trip Warsaw (" + lon.ToString("0.000") + ", " + lat.ToString("0.000") + ")");
        double d = Math.Sqrt((wx - mx) * (wx - mx) + (wy - my) * (wy - my));
        Check(Math.Abs(d - 1149) < 25, "Warsaw–Moscow ≈ 1149 km great-circle (map: " + d.ToString("0") + " km)");
    }

    static void FrontlineStraight()
    {
        Console.WriteLine("Frontline");
        MapFile m; var w = MakeWorld(out m);
        var lines = Frontline.Extract(w.Control);
        int pts = 0; float minX = 999, maxX = -1;
        foreach (var l in lines) for (int i = 0; i < l.Length; i += 2) { pts++; minX = Math.Min(minX, l[i]); maxX = Math.Max(maxX, l[i]); }
        Check(lines.Count == 1, "one polyline (" + lines.Count + ")");
        Check(minX > 98 && maxX < 102, "line sits on the border x≈100 (" + minX.ToString("0.0") + "–" + maxX.ToString("0.0") + ")");
        Check(pts >= 40, "runs the height of the map (" + pts + " points)");
    }

    static void Movement()
    {
        Console.WriteLine("Movement");
        MapFile m; var w = MakeWorld(out m);
        var inf = Add(w, "inf", Side.Axis, Echelon.Division, UnitKind.Infantry, 20, 50);
        var pz = Add(w, "pz", Side.Axis, Echelon.Division, UnitKind.Armoured, 20, 80);
        w.OrderMove(inf, 90, 50); w.OrderMove(pz, 90, 80);
        Run(w, 24 * 4);   // one day
        Check(Math.Abs(inf.X - 50) < 1, "infantry marches ~30 km/day (" + (inf.X - 20).ToString("0.0") + ")");
        Check(Math.Abs(pz.X - 90) < 0.01f && pz.State == UnitState.Idle, "panzers arrive and halt (" + pz.X.ToString("0.0") + ")");
    }

    static void ContactAndGround()
    {
        Console.WriteLine("Contact and ground");
        MapFile m; var w = MakeWorld(out m);
        var sov = Add(w, "sov", Side.Soviet, Echelon.Army, UnitKind.Infantry, 140, 50);
        var pz = Add(w, "pz", Side.Axis, Echelon.Corps, UnitKind.Armoured, 60, 50);
        w.OrderMove(pz, 190, 50);
        Run(w, 24 * 4);
        float gap = sov.X - pz.X;
        Check(pz.State == UnitState.Contact, "panzer corps halts in contact (" + pz.State + ")");
        Check(gap > 20 && gap <= 24.5f, "halts at the combined contact radius (gap " + gap.ToString("0.0") + " km)");
        Check(w.Control.AtKm(110, 50) == Side.Axis, "took ground across the border");
        Check(w.Control.AtKm(138, 50) == Side.Soviet, "did not take ground the Soviet army holds");
        Check(w.Control.AtKm(110, 90) == Side.Soviet, "ground away from the thrust stays Soviet");
        var lines = Frontline.Extract(w.Control);
        float maxX = 0;
        foreach (var l in lines) for (int i = 0; i < l.Length; i += 2) if (Math.Abs(l[i + 1] - 50) < 3) maxX = Math.Max(maxX, l[i]);
        Check(maxX > 115, "frontline bulges east around the thrust (x " + maxX.ToString("0") + ")");
        // Pulling back is allowed
        w.OrderMove(pz, 60, 50);
        Run(w, 4);
        Check(pz.State == UnitState.Moving, "can break contact by moving away");
    }

    static void LakeBlocks()
    {
        Console.WriteLine("Water");
        MapFile m; var w = MakeWorld(out m);
        var u = Add(w, "u", Side.Soviet, Echelon.Division, UnitKind.Motorized, 155, 40);
        w.OrderMove(u, 155, 5);
        Run(w, 40);
        Check(u.State == UnitState.Blocked && u.Y >= 19.5f, "stops at the lake shore (y " + u.Y.ToString("0.0") + ")");
    }

    static void FormationOrders()
    {
        Console.WriteLine("Formations");
        MapFile m; MakeWorld(out m);
        var s = new ScenarioFile
        {
            name = "t", start = "1941-06-22T03:15",
            formations = new[]
            {
                new FormationDef { id = "ag", name = "Army Group", side = "Axis", echelon = "ArmyGroup", kind = "Headquarters" },
                new FormationDef { id = "pg", name = "Panzer Group", side = "Axis", echelon = "PanzerGroup", kind = "Panzer", parent = "ag" },
                new FormationDef { id = "c1", name = "Corps 1", side = "Axis", echelon = "Corps", kind = "Panzer", parent = "pg", lon = 28.0f, lat = 52.5f },
                new FormationDef { id = "c2", name = "Corps 2", side = "Axis", echelon = "Corps", kind = "Infantry", parent = "pg", lon = 28.2f, lat = 52.5f },
                new FormationDef { id = "bad", name = "Orphan", side = "Axis", echelon = "Corps", parent = "nope", lon = 28.1f, lat = 52.4f },
            }
        };
        var w2 = new World(new MapFile { projLon = 28, projLat = 52.5f, originX = -725.9f, originY = -941f, earthRadiusKm = 6371,
                                         countries = m.countries }, new TerrainGrid(2000, 2000, 1, new byte[4000000], new byte[4000000]));
        var problems = w2.Load(s);
        Check(problems.Count == 1 && problems[0].Contains("unknown parent"), "reports the unknown parent (" + string.Join("; ", problems.ToArray()) + ")");
        Check(w2.Start == new DateTime(1941, 6, 22, 3, 15, 0), "reads the start time");
        var pg = w2.ById["pg"];
        Check(pg.IsPanzerGroup && pg.Echelon == Echelon.Army && pg.Children.Count == 2 && !pg.OnMap, "panzer group is an army-level command echelon");
        float x, y; pg.TryGetDisplayPos(out x, out y);
        Check(Math.Abs(x - (725.9f + 6.8f)) < 1f && Math.Abs(y - 941f) < 1f, "command echelon sits at the centre of its corps (" + x.ToString("0.0") + ", " + y.ToString("0.0") + ")");
        var c1 = w2.ById["c1"]; var c2 = w2.ById["c2"];
        float gap0 = c2.X - c1.X;
        w2.OrderMove(pg, x + 50, y);
        Check(Math.Abs(c1.TargetX - (c1.X + 50)) < 0.01f && Math.Abs((c2.TargetX - c1.TargetX) - gap0) < 0.01f, "order to the group moves both corps and keeps their spacing");
        Check(c1.IsDescendantOf(w2.ById["ag"]), "hierarchy links up to the army group");
    }

    // ---------- Combat ----------

    static int CountEvents(World w, string word)
    {
        int n = 0;
        foreach (var e in w.Events) if (e.Text.Contains(word)) n++;
        return n;
    }

    static void Breakthrough()
    {
        Console.WriteLine("Combat: breakthrough");
        MapFile m; var w = MakeWorld(out m);
        var pz = Add(w, "pz", Side.Axis, Echelon.Corps, UnitKind.Armoured, 80, 70);
        var rc = Add(w, "rc", Side.Soviet, Echelon.Corps, UnitKind.Infantry, 120, 70);
        w.OrderMove(pz, 180, 70);
        int broke = -1; float odds = 0;
        for (int i = 0; i < 4 * 24 && broke < 0; i++)
        {
            w.Tick(0f);
            if (odds == 0 && w.Engagements.Count > 0) odds = w.Engagements[0].Ratio;
            if (rc.State == UnitState.Retreating) broke = i;
        }
        Check(odds > 2f && odds < 2.8f, "panzer corps attacks a rifle corps in the open at ~2.3:1 (" + odds.ToString("0.00") + ")");
        Check(broke > 4 * 6 && broke < 4 * 20, "the rifle corps breaks after 6–20 h of fighting (" + (broke / 4f).ToString("0.0") + " h)");
        Check(rc.Men < rc.Men0 && pz.Men < pz.Men0 && pz.Tanks < pz.Tanks0, "both sides take casualties (Soviet " + (rc.Men0 - rc.Men).ToString("0") + ", German " + (pz.Men0 - pz.Men).ToString("0") + " men, " + (pz.Tanks0 - pz.Tanks).ToString("0") + " tanks)");
        Check(rc.Men0 - rc.Men > pz.Men0 - pz.Men, "the loser loses more");
        Check(CountEvents(w, "falls back") > 0, "the log records the retreat");
        float x0 = pz.X;
        for (int i = 0; i < 24; i++) w.Tick(0f);
        Check(pz.X > x0 + 3, "the panzers push on after the break (" + (pz.X - x0).ToString("0.0") + " km in 6 h)");
    }

    static void DefenceHolds()
    {
        Console.WriteLine("Combat: dug in, in forest");
        MapFile m; var w = MakeWorld(out m);
        // Paint a forest under the defender
        var t = new byte[200 * 100]; var c = new byte[200 * 100];
        for (int y = 0; y < 100; y++) for (int x = 0; x < 200; x++)
        {
            int i = y * 200 + x;
            t[i] = (byte)((x >= 110 && x < 140 && y >= 55 && y < 85) ? Terrain.Forest : Terrain.Plain);
            c[i] = (byte)(x < 100 ? 1 : 2);
        }
        w = new World(m, new TerrainGrid(200, 100, 1, t, c));
        var inf = Add(w, "inf", Side.Axis, Echelon.Corps, UnitKind.Infantry, 95, 70);
        var rc = Add(w, "rc", Side.Soviet, Echelon.Corps, UnitKind.Infantry, 122, 70);
        rc.Entrench = 1f;
        w.OrderMove(inf, 180, 70);
        for (int i = 0; i < 4 * 24; i++) w.Tick(0f);
        Check(inf.Exhausted || inf.Org < 0.6f, "the German attack wears out (org " + inf.Org.ToString("0.00") + ")");
        Check(rc.State != UnitState.Retreating && rc.Org > 0.25f, "the entrenched rifle corps holds (org " + rc.Org.ToString("0.00") + ")");
        Check(CountEvents(w, "stalls") == 1, "the log records the stalled attack");
    }

    static void RiverCrossing()
    {
        Console.WriteLine("Combat: across a major river");
        MapFile m; var w = MakeWorld(out m);
        var pz = Add(w, "pz", Side.Axis, Echelon.Corps, UnitKind.Armoured, 100, 30);
        Add(w, "rc", Side.Soviet, Echelon.Corps, UnitKind.Infantry, 140, 30);
        w.OrderMove(pz, 190, 30);
        Engagement eng = new Engagement();
        for (int i = 0; i < 40 && eng.Attacker == null; i++) { w.Tick(0f); if (w.Engagements.Count > 0) eng = w.Engagements[0]; }
        Check(eng.Attacker == pz && eng.River == 2, "the attack is across the river");
        Check(eng.Ratio < 1.7f, "the river cuts the odds (" + eng.Ratio.ToString("0.00") + " vs ~2.9 in the open)");
        // Moving across a major river costs a crossing delay
        MapFile m2; var w2 = MakeWorld(out m2);
        var a = Add(w2, "a", Side.Axis, Echelon.Division, UnitKind.Motorized, 120, 40);
        var b = Add(w2, "b", Side.Axis, Echelon.Division, UnitKind.Motorized, 120, 80);
        w2.OrderMove(a, 135, 40); w2.OrderMove(b, 135, 80);
        for (int i = 0; i < 10; i++) w2.Tick(0f);
        Check(a.X < b.X - 1.5f, "crossing the river holds a unit up (" + a.X.ToString("0.0") + " vs " + b.X.ToString("0.0") + ")");
    }

    static void Trapped()
    {
        Console.WriteLine("Combat: encircled");
        MapFile m; var w = MakeWorld(out m);
        var div = Add(w, "div", Side.Soviet, Echelon.Division, UnitKind.Infantry, 60, 50);   // stranded in Axis ground
        var n = Add(w, "n", Side.Axis, Echelon.Corps, UnitKind.Infantry, 60, 65);
        var s = Add(w, "s", Side.Axis, Echelon.Corps, UnitKind.Infantry, 60, 35);
        var e = Add(w, "e", Side.Axis, Echelon.Corps, UnitKind.Infantry, 75, 50);
        var wv = Add(w, "w", Side.Axis, Echelon.Corps, UnitKind.Infantry, 45, 50);
        foreach (var f in new[] { n, s, e, wv }) w.OrderMove(f, 60, 50);
        for (int i = 0; i < 4 * 24 && !div.Destroyed; i++) w.Tick(0f);
        Check(CountEvents(w, "trapped") > 0, "the division has nowhere to retreat");
        Check(div.Destroyed && !w.Units.Contains(div), "and is destroyed");
        Check(CountEvents(w, "destroyed") == 1, "the log records it");
    }

    static void Recovery()
    {
        Console.WriteLine("Recovery");
        MapFile m; var w = MakeWorld(out m);
        var u = Add(w, "u", Side.Axis, Echelon.Corps, UnitKind.Infantry, 50, 50);
        u.Org = 0.4f;
        for (int i = 0; i < 10; i++) w.Tick(0f);
        Check(Math.Abs(u.Org - (0.4f + 10 * Tuning.OrgRecoverIdle)) < 0.001f, "organisation recovers at rest (" + u.Org.ToString("0.00") + ")");
        Check(Math.Abs(u.Entrench - 10 * Tuning.EntrenchPerTick) < 0.001f, "and the unit digs in (" + u.Entrench.ToString("0.00") + ")");
        w.OrderMove(u, 70, 50); w.Tick(0f);
        Check(u.Entrench == 0f, "moving abandons the trenches");
    }

    static void Clock()
    {
        Console.WriteLine("Clock");
        var c = new GameClock();
        Check(c.Now == new DateTime(1941, 6, 22, 3, 15, 0) && c.Paused, "starts paused at 03:15, 22 June 1941");
        Check(c.Darkness < 0.2f, "03:15 is near dawn (darkness " + c.Darkness.ToString("0.00") + ")");
        for (int i = 0; i < 4 * 20; i++) c.Step();
        Check(c.Now.Hour == 23 && c.IsNight, "23:15 is night");
    }
}
