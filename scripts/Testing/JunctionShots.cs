using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Transport;
using Millbrook.Zoning;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Screenshots of junction control and the building polish: traffic lights with a pedestrian
/// stage, lane arrows, stop and give way signs, zebra and push-button crossings in use, the
/// junction tool's panel, and snapping while drawing a zone.
/// Start with: godot --path . -- --junctionshots=/some/dir
/// </summary>
public partial class JunctionShots : Node
{
    public Main Game;
    public string OutDir;
    int _step = -1, _wait = 40;
    readonly List<(string name, Action setup)> _shots = new();
    readonly List<string> _log = new();
    SV2 _o;
    int _trip = 900000;

    City C => Game.City;
    JunctionTool Tool => Game.ToolList.OfType<JunctionTool>().First();
    SV2 P(float u, float v) => _o + new SV2(u, v);

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        C.Settings.FreeBuilding = true;
        double goal = Millbrook.Core.GameClock.At(C.Clock.Day, 10.5);
        if (C.Clock.Seconds < goal) C.RunFor(goal - C.Clock.Seconds);
        Game.Speed = 0;
        BuildShowcase();
        Plan();
        Log($"{_shots.Count} shots planned; showcase at {_o}");
    }

    void Log(string s) { GD.Print("[junctionshots] " + s); _log.Add(s); }

    void View(SV2 p, int zoomIndex, int yaw)
    {
        Game.Cam.Target = new Vector3(p.X, C.Terrain.HeightAt(p), p.Y);
        Game.Cam.ZoomIndex = zoomIndex; Game.Cam.Yaw = yaw;
    }

    int NodeAt(SV2 p) => C.Roads.Nodes.Where(n => n.Alive).OrderBy(n => SV2.Distance(n.Pos, p)).First().Id;
    int SegAt(SV2 p) => C.Roads.NearestSegment(p, 6, out _);
    void Check(bool ok) { if (!ok) Log("failed: " + C.LastMessage); }

    void BuildShowcase()
    {
        var t = C.Terrain;
        SV2 best = new(300, 300); float bestScore = float.MaxValue;
        for (float y = 200; y < 2400; y += 40)
        for (float x = 200; x < 2400; x += 40)
        {
            bool ok = true; float lo = float.MaxValue, hi = float.MinValue;
            for (float v = -10; v <= 260 && ok; v += 30)
            for (float u = -10; u <= 390 && ok; u += 30)
            {
                var p = new SV2(x + u, y + v);
                if (!t.InBounds(p, 10) || t.HeightAt(p) < t.WaterLevel + 1f || C.Roads.NearRoad(p, 12)) ok = false;
                else { float h = t.HeightAt(p); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
            }
            if (!ok || hi - lo > 14) continue;
            float score = SV2.Distance(new SV2(x + 190, y + 130), new SV2(1300, 1330)) + (hi - lo) * 30;
            if (score < bestScore) { bestScore = score; best = new SV2(x, y); }
        }
        _o = best;
        void Road(SV2 a, SV2 b, int type) { if (!C.BuildRoad(a, null, b, RoadSpec.Default(type))) Log($"road failed: {C.LastMessage}"); }
        Road(P(0, 100), P(380, 100), RoadType.DualCarriageway);
        Road(P(110, 0), P(110, 250), RoadType.Street);
        Road(P(260, 0), P(260, 250), RoadType.Street);
        Road(P(110, 200), P(380, 200), RoadType.Street);

        // A: lights, a green man stage, and a right-turn lane from the west
        int a = NodeAt(P(110, 100));
        Check(C.SetJunctionControl(a, JunctionControl.Lights));
        Check(C.SetCrossing(SegAt(P(110, 60)), a, Crossing.Signal));
        Check(C.SetCrossing(SegAt(P(110, 140)), a, Crossing.Signal));
        Check(C.SetCrossing(SegAt(P(150, 100)), a, Crossing.Signal));
        Check(C.SetLaneTurns(SegAt(P(60, 100)), a, new[] { TurnBits.Right, (byte)(TurnBits.Straight | TurnBits.Left) }));
        // B: stop signs on the side street
        int b = NodeAt(P(260, 100));
        Check(C.SetJunctionControl(b, JunctionControl.Priority));
        Check(C.SetSign(SegAt(P(260, 60)), b, ApproachSign.Stop));
        Check(C.SetSign(SegAt(P(260, 140)), b, ApproachSign.Stop));
        // C: two streets, give way signs and zebras
        int c = NodeAt(P(260, 200));
        Check(C.SetSign(SegAt(P(260, 170)), c, ApproachSign.GiveWay));
        Check(C.SetSign(SegAt(P(260, 230)), c, ApproachSign.GiveWay));
        Check(C.SetCrossing(SegAt(P(230, 200)), c, Crossing.Zebra));
        Check(C.SetCrossing(SegAt(P(260, 170)), c, Crossing.Zebra));
        // along the roads: a zebra and a push-button crossing
        Check(C.BuildCrossing(P(185, 200), Crossing.Zebra));
        Check(C.BuildCrossing(P(110, 45), Crossing.Signal));
        Log($"{C.AllCrossings().Count()} crossings built");
    }

    void Car(SV2 from, SV2 to)
    {
        int a = C.Roads.NearestSegment(from, 6, out float sa), b = C.Roads.NearestSegment(to, 6, out float sb);
        if (a < 0 || b < 0) return;
        var route = C.Router.Route(a, sa, b, sb, out _);
        if (route != null) C.Traffic.Spawn(route, sa, b, sb, _trip++, (int)(Millbrook.Core.Rng.Hash(_trip, 7) % 12));
    }

    void Walker(SV2 from, SV2 to)
    {
        int a = C.Roads.NearestSegment(from, 12, out float sa), b = C.Roads.NearestSegment(to, 12, out float sb);
        if (a < 0 || b < 0) return;
        var path = C.Walk.Route(new Spot(from, a, sa), new Spot(to, b, sb), out _);
        C.Travel.Peds.Add(path, C.Clock.Seconds, 1.25f + (_trip++ % 5) * 0.05f, -1, (byte)(_trip % 12));
    }

    /// <summary>Runs the showcase block for a while with cars and people passing through.</summary>
    void Busy(double seconds)
    {
        double end = C.Clock.Seconds + seconds; int i = 0;
        while (C.Clock.Seconds < end)
        {
            if (i % 8 == 0) Car(P(8, 97), P(372, 97));
            if (i % 8 == 4) Car(P(372, 103), P(8, 103));
            if (i % 14 == 2) Car(P(8, 97), P(108, 240));    // right turn at the lights
            if (i % 16 == 6) Car(P(112, 8), P(112, 240));
            if (i % 16 == 10) Car(P(108, 240), P(108, 8));
            if (i % 18 == 3) Car(P(262, 8), P(262, 240));
            if (i % 18 == 12) Car(P(258, 240), P(258, 8));
            if (i % 12 == 5) Car(P(120, 198), P(372, 198));
            if (i % 12 == 11) Car(P(372, 202), P(120, 202));
            if (i % 10 == 1) Walker(P(160, 206), P(215, 194));   // over the zebra along the street
            if (i % 10 == 6) Walker(P(215, 194), P(160, 206));
            if (i % 12 == 3) Walker(P(225, 206), P(266, 160));   // round the give way junction
            if (i % 12 == 9) Walker(P(266, 160), P(225, 206));
            if (i % 9 == 2) Walker(P(104, 30), P(116, 70));      // push-button crossing
            if (i % 9 == 7) Walker(P(116, 70), P(104, 30));
            if (i % 11 == 4) Walker(P(104, 70), P(170, 110));    // the lights: over the side street, then the dual carriageway
            if (i % 11 == 8) Walker(P(170, 90), P(104, 135));
            C.Tick(); i++;
        }
    }

    /// <summary>Runs on until someone is on the crossing nearest p (or 90 seconds pass).</summary>
    void UntilSomeoneCrosses(SV2 p)
    {
        var near = C.AllCrossings().OrderBy(x => SV2.Distance(x.pos, p)).First();
        for (int i = 0; i < 180; i++)
        {
            Busy(0.5);
            double now = C.Clock.Seconds;
            if (C.Travel.Peds.All.Any(w => w.Alive && C.Travel.Peds.OnCrossing(w, now) == near.key)) return;
        }
    }

    void Plan()
    {
        _shots.Add(("jn_01_overview", () => { Busy(150); View(P(190, 125), 3, 0); }));
        _shots.Add(("jn_02_lights_lane_arrows_crossings", () => { Busy(20); UntilSomeoneCrosses(P(110, 60)); View(P(105, 100), 1, 0); }));
        _shots.Add(("jn_03_stop_signs", () => { Busy(10); View(P(260, 100), 0, 2); }));
        _shots.Add(("jn_04_zebra_in_use", () => { UntilSomeoneCrosses(P(185, 200)); View(P(190, 200), 0, 0); }));
        _shots.Add(("jn_05_give_way_and_zebras", () => { UntilSomeoneCrosses(P(250, 200)); View(P(255, 198), 1, 1); }));
        _shots.Add(("jn_06_push_button", () => { UntilSomeoneCrosses(P(110, 45)); View(P(110, 48), 0, 0); }));
        _shots.Add(("jn_07_tool_lights", () =>
        {
            Game.SetTool(Tool); Tool.Select(NodeAt(P(110, 100)));
            View(P(120, 100), 1, 0);
        }));
        _shots.Add(("jn_08_tool_signs", () =>
        {
            Tool.Select(NodeAt(P(260, 200)));
            View(P(270, 200), 1, 0);
        }));
        _shots.Add(("jn_09_tool_new_crossing", () =>
        {
            Tool.SetMode(JunctionTool.Mode.Zebra);
            Tool.OnHover(P(330, 201));
            View(P(320, 200), 1, 0);
        }));
        _shots.Add(("jn_10_zone_snapping", () =>
        {
            var zone = Game.ToolList.OfType<ZoneTool>().First();
            Game.SetTool(zone); zone.Cancel();
            foreach (var p in new[] { P(291, 203), P(292, 152), P(349, 151) })
            {
                zone.OnHover(p); zone.OnClick(p, MouseButton.Left, false);
            }
            zone.OnHover(P(350, 196));   // back onto the road, squared off
            Log("zone points: " + string.Join(" ", zone.Points.Select(q => $"({q.X - _o.X:F1},{q.Y - _o.Y:F1})")));
            View(P(320, 175), 1, 0);
        }));
        _shots.Add(("jn_11_town_crossings", () =>
        {
            // the demo town: zebras on the high street, then a look at the busiest one at lunchtime
            Game.SetTool(Game.ToolList[0]);
            int made = 0;
            foreach (var s in C.Roads.Segments.Where(s => s.Alive && s.Type == RoadType.HighStreet && s.Length > 40).ToList())
                if (C.Roads.Segments[s.Id].Alive && C.BuildCrossing(s.Center.PointAt(s.Length * 0.5f), Crossing.Zebra)) made++;
            Log($"{made} zebras on the high street");
            C.RunFor(Millbrook.Core.GameClock.At(C.Clock.Day, 12.4) - C.Clock.Seconds);
            var busiest = C.AllCrossings().Where(x => x.kind == Crossing.Zebra).OrderByDescending(x => C.Crossings.UsedAt(x.key)).First();
            for (int i = 0; i < 600; i++)
            {
                C.Tick();
                double now = C.Clock.Seconds;
                if (C.Travel.Peds.All.Any(w => w.Alive && C.Travel.Peds.OnCrossing(w, now) == busiest.key)) break;
            }
            Log($"busiest zebra used {C.Crossings.UsedAt(busiest.key)} times; {C.Crossings.Crossed} crossings made in town; drivers held {C.Traffic.CrossingStops} times");
            View(busiest.pos, 1, 1);
        }));
    }

    public override void _Process(double delta)
    {
        if (_wait-- > 0) return;
        if (_step >= 0 && _step < _shots.Count)
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(System.IO.Path.Combine(OutDir, _shots[_step].name + ".png"));
            Log($"shot {_shots[_step].name}");
        }
        _step++;
        if (_step >= _shots.Count)
        {
            System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "junctionshots.log"), _log);
            GetTree().Quit();
            return;
        }
        _shots[_step].setup();
        _wait = 14;
    }
}
