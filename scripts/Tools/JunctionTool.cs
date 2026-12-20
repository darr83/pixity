using Godot;
using Millbrook;
using Millbrook.Core;
using Millbrook.Roads;
using MillbrookGame.Render;
using MillbrookGame.Ui;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Tools;

/// <summary>
/// Junction control. Click a junction to choose traffic lights or signs, set the sign on each
/// road in (priority, give way, stop), say which way each lane turns, and add crossings on its
/// arms. The crossing brushes put a zebra or push-button crossing anywhere along a road.
/// </summary>
public sealed class JunctionTool : Tool
{
    public override string Name => "Junctions";
    public enum Mode { Select, Zebra, Signal, RemoveCrossing }
    public Mode Current = Mode.Select;
    public int Node = -1;

    public override string Hint => Current switch
    {
        Mode.Select => Node < 0 ? "Click a junction to control it" : "Use the panel to set lights, signs, lanes and crossings · click another junction to change it",
        Mode.RemoveCrossing => "Click a crossing to take it out",
        _ => "Click a road to put a crossing there (near a junction it goes on that arm)",
    };

    static readonly Color[] ArmCols = { new("5aa9f0"), new("f4c440"), new("50e68c"), new("e05555"), new("c58af9"), new("f08a5a") };
    static readonly (Mode m, string name)[] Modes = { (Mode.Select, "1 Junction"), (Mode.Zebra, "2 Zebra"), (Mode.Signal, "3 Push-button"), (Mode.RemoveCrossing, "4 Remove crossing") };

    float Reach => Mathf.Max(3f, Game.Cam.OrthoSize * 0.016f);

    bool Valid(int n) => n >= 0 && n < City.Roads.Nodes.Count && City.Roads.Nodes[n].Alive && City.Roads.Nodes[n].Segs.Count >= 3 && City.Roads.Nodes[n].RoundaboutId < 0;

    /// <summary>The junction of three or more roads under the cursor, if any.</summary>
    int JunctionAt(SV2 p)
    {
        int best = -1; float bd = float.MaxValue;
        foreach (var n in City.Roads.Nodes)
        {
            if (!Valid(n.Id)) continue;
            float r = Reach + 4;
            foreach (var sid in n.Segs) { var s = City.Roads.Segments[sid]; r = Mathf.Max(r, (s.A == n.Id ? s.TrimA : s.TrimB) + Reach); }
            float d = SV2.Distance(n.Pos, p);
            if (d < r && d < bd) { bd = d; best = n.Id; }
        }
        return best;
    }

    /// <summary>The marked crossing nearest the cursor: its road and the node end it is on.</summary>
    (int seg, int node) CrossingAt(SV2 p)
    {
        (int, int) best = (-1, -1); float bd = Reach + 6;
        foreach (var s in City.Roads.Segments)
        {
            if (!s.Alive) continue;
            for (int e = 0; e < 2; e++)
            {
                if (s.Cross[e] == Crossing.None) continue;
                float d = SV2.Distance(s.Center.PointAt(s.CrossingS(e)), p);
                if (d < bd) { bd = d; best = (s.Id, s.NodeAt(e)); }
            }
        }
        return best;
    }

    /// <summary>Arms of the selected junction, clockwise from north, with a name for each.</summary>
    List<(RoadSegment seg, string name)> Arms()
    {
        var list = new List<(RoadSegment, string, float)>();
        var n = City.Roads.Nodes[Node];
        foreach (var sid in n.Segs)
        {
            var s = City.Roads.Segments[sid];
            var away = -City.Roads.EndDir(s, Node, true);
            float bearing = Mathf.PosMod(Mathf.Atan2(away.X, -away.Y), Mathf.Tau); // 0 = north (up the map), clockwise
            string[] names = { "North", "North-east", "East", "South-east", "South", "South-west", "West", "North-west" };
            list.Add((s, names[Mathf.RoundToInt(bearing / (Mathf.Tau / 8)) % 8], bearing));
        }
        list.Sort((a, b) => a.Item3.CompareTo(b.Item3));
        return list.Select(x => (x.Item1, x.Item2)).ToList();
    }

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button == MouseButton.Right) { Cancel(); Game.Hud.RefreshOptions(); return; }
        if (button != MouseButton.Left) return;
        switch (Current)
        {
            case Mode.Select:
            {
                int n = JunctionAt(p);
                if (n < 0) { Say(City.Roads.NearestSegment(p, Reach + 6, out _) >= 0 ? "Click where three or more roads meet (use the crossing buttons for a crossing along a road)" : "Click a junction"); return; }
                Node = n; Game.Hud.RefreshOptions();
                break;
            }
            case Mode.Zebra or Mode.Signal:
                if (City.BuildCrossing(p, Current == Mode.Zebra ? Crossing.Zebra : Crossing.Signal, Reach + 6)) Audio.AudioManager.Play("build");
                Say(City.LastMessage); Game.Hud.RefreshOptions();
                break;
            case Mode.RemoveCrossing:
            {
                var (seg, node) = CrossingAt(p);
                if (seg < 0) { Say("No crossing there"); return; }
                City.SetCrossing(seg, node, Crossing.None);
                Say(City.LastMessage); Game.Hud.RefreshOptions();
                break;
            }
        }
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key >= Key.Key1 && key <= Key.Key4) { SetMode(Modes[(int)(key - Key.Key1)].m); return true; }
        if (key == Key.L && Valid(Node))
        {
            var n = City.Roads.Nodes[Node];
            Do(City.SetJunctionControl(Node, n.Control == JunctionControl.Lights ? JunctionControl.Priority : JunctionControl.Lights));
            return true;
        }
        return false;
    }

    public void SetMode(Mode m) { Current = m; Game.Hud.RefreshOptions(); }
    /// <summary>For the screenshot runs: select a junction as a click would.</summary>
    public void Select(int node) { Node = node; Current = Mode.Select; Game.Hud.RefreshOptions(); }

    public override void Cancel() { Node = -1; }

    void Do(bool ok)
    {
        if (ok) Audio.AudioManager.Play("build");
        Say(City.LastMessage);
        Game.Hud.RefreshOptions();
    }

    public override void Draw(Overlay o)
    {
        if (Node >= 0 && !Valid(Node)) { Node = -1; Game.Hud.RefreshOptions(); }
        var net = City.Roads;
        if (Node >= 0)
        {
            var n = net.Nodes[Node];
            o.Ring(n.Pos, 5f, 0.6f, new Color(1, 0.85f, 0.3f, 0.95f));
            var arms = Arms();
            for (int i = 0; i < arms.Count; i++)
            {
                // a coloured band along each arm, matching its heading in the panel
                var s = arms[i].seg;
                bool atA = s.A == Node;
                float trim = atA ? s.TrimA : s.TrimB;
                float a = atA ? trim : s.Length - trim, b = atA ? Mathf.Min(s.Length, trim + 16) : Mathf.Max(0, s.Length - trim - 16);
                var part = s.Center.Slice(Mathf.Min(a, b), Mathf.Max(a, b));
                o.Ribbon(part.P, s.HalfWidthWithPavement + 0.4f, new Color(ArmCols[i % ArmCols.Length], 0.28f));
                o.Ribbon(part.Offset(s.HalfWidthWithPavement + 0.6f).P, 0.45f, new Color(ArmCols[i % ArmCols.Length], 0.95f));
                o.Ribbon(part.Offset(-s.HalfWidthWithPavement - 0.6f).P, 0.45f, new Color(ArmCols[i % ArmCols.Length], 0.95f));
            }
        }
        if (!HoverValid) return;
        switch (Current)
        {
            case Mode.Select:
            {
                int h = JunctionAt(Hover);
                if (h >= 0 && h != Node)
                {
                    var n = net.Nodes[h];
                    o.Ring(n.Pos, 5f, 0.6f, new Color(1, 1, 1, 0.9f));
                    Game.Hud.SetCursorText($"{Millbrook.City.ControlName(n.Control).ToLower()} · click to change");
                }
                else Game.Hud.SetCursorText(h < 0 && Node < 0 ? "pick a junction" : null);
                break;
            }
            case Mode.Zebra or Mode.Signal:
            {
                int seg = net.NearestSegment(Hover, Reach + 6, out float along);
                if (seg < 0 || net.Segments[seg].Type == RoadType.RoundaboutRing) { o.Marker(Hover, 1.5f, new Color(1, 0.3f, 0.3f, 0.8f)); Game.Hud.SetCursorText("pick a road"); break; }
                var s = net.Segments[seg];
                // near a junction the crossing goes on that arm, where people cross
                bool nearA = along < s.TrimA + 14, nearB = s.Length - along < s.TrimB + 14;
                float at = nearA ? s.CrossingS(0) + (s.Cross[0] == Crossing.None ? RoadNetwork.CrossDepth : 0) : nearB ? s.CrossingS(1) - (s.Cross[1] == Crossing.None ? RoadNetwork.CrossDepth : 0) : along;
                var c = s.Center.PointAt(at); var d = s.Center.DirAt(at); var l = Geo.Left(d);
                var kind = Current == Mode.Zebra ? Crossing.Zebra : Crossing.Signal;
                float cost = Millbrook.City.CrossingCost(kind);
                bool afford = City.Settings.FreeBuilding || City.Council.CanAfford(cost);
                var col = afford ? new Color(0.31f, 0.9f, 0.55f, 0.75f) : new Color(1, 0.3f, 0.3f, 0.75f);
                o.Fill(new[] { c - l * s.HalfWidth - d * 1.5f, c + l * s.HalfWidth - d * 1.5f, c + l * s.HalfWidth + d * 1.5f, c - l * s.HalfWidth + d * 1.5f }, col);
                o.Marker(c + l * (s.HalfWidth + 0.8f), 0.8f, new Color(1, 1, 1, 0.95f));
                o.Marker(c - l * (s.HalfWidth + 0.8f), 0.8f, new Color(1, 1, 1, 0.95f));
                Game.Hud.SetCursorText($"{Millbrook.City.CrossingName(kind)} crossing · £{cost:N0}{(nearA || nearB ? " · on the junction arm" : "")}{(afford ? "" : " · not enough money")}");
                break;
            }
            case Mode.RemoveCrossing:
            {
                var (seg, node) = CrossingAt(Hover);
                if (seg < 0) { Game.Hud.SetCursorText("pick a crossing"); break; }
                var s = net.Segments[seg];
                o.Ring(s.Center.PointAt(s.CrossingS(s.EndAt(node))), s.HalfWidth + 1.5f, 0.6f, new Color(1, 0.3f, 0.3f, 0.9f));
                Game.Hud.SetCursorText("remove this crossing");
                break;
            }
        }
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Junctions");
        var modes = new GridContainer { Columns = 2 }; box.AddChild(modes);
        foreach (var (m, name) in Modes)
        {
            var mm = m;
            UiKit.Button(modes, name, () => SetMode(mm), Current == m, 150);
        }
        if (Current is Mode.Zebra or Mode.Signal)
        {
            UiKit.Small(box, Current == Mode.Zebra
                ? $"£{Millbrook.City.ZebraCost:N0}. Stripes and flashing beacons: drivers stop\nfor anyone crossing. Best on quieter streets."
                : $"£{Millbrook.City.SignalCrossingCost:N0}. Walkers press the button and wait for the\ngreen man; traffic gets at least 15 seconds between.\nAt traffic lights it becomes a stage of the lights.");
            UiKit.Small(box, $"{City.AllCrossings().Count()} crossings in town · {City.Crossings.Crossed:N0} crossings made");
            return;
        }
        if (Current == Mode.RemoveCrossing) { UiKit.Small(box, "Click a crossing to take it out."); return; }
        if (!Valid(Node))
        {
            UiKit.Small(box, "Click a junction where three or more roads meet.\nThen choose lights or signs, who gives way,\nwhich lanes turn, and where people cross.");
            return;
        }
        var n = City.Roads.Nodes[Node];
        var arms = Arms();
        UiKit.Label(box, string.Join(" / ", arms.Select(a => City.StreetName(a.seg.Id)).Distinct().Take(2)), 15, UiKit.Mint);
        bool lights = n.Control == JunctionControl.Lights;
        UiKit.Small(box, "CONTROL (L)");
        var row = new HBoxContainer(); box.AddChild(row);
        UiKit.Button(row, "Traffic lights", () => Do(City.SetJunctionControl(Node, JunctionControl.Lights)), lights, 110);
        UiKit.Button(row, "Signs", () => Do(City.SetJunctionControl(Node, JunctionControl.Priority)), !lights, 70);
        UiKit.Button(row, "Reset", () => Do(City.ResetJunction(Node)), false, 60);
        if (lights)
        {
            int green = n.GreenSeconds > 0 ? n.GreenSeconds : (int)Millbrook.Traffic.TrafficSim.DefaultGreen;
            var g = new HBoxContainer(); box.AddChild(g);
            UiKit.Button(g, "−", () => Do(City.SetGreenTime(Node, green - 5)), false, 34);
            UiKit.Label(g, $" green {green} s each way ", 13);
            UiKit.Button(g, "+", () => Do(City.SetGreenTime(Node, green + 5)), false, 34);
        }
        else UiKit.Small(box, arms.Any(a => a.seg.Sign[a.seg.EndAt(Node)] != ApproachSign.Auto) ? "Signs as set below; roads on Auto rank by size."
            : n.ControlLocked ? "Signs and road markings (your choice)." : "Automatic: smaller roads give way.");

        // one block per road; long junctions scroll rather than run off the screen
        var outer = box;
        int rows = arms.Sum(a => 2 + (a.seg.LanesInto(a.seg.EndAt(Node)) > 0 && !lights ? 1 : 0) + (a.seg.LanesInto(a.seg.EndAt(Node)) > 0 ? 1 : 0));
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(340, Mathf.Min(rows * 33, 396)), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        outer.AddChild(scroll);
        box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(box);
        for (int i = 0; i < arms.Count; i++)
        {
            var (s, name) = arms[i];
            int seg = s.Id, e = s.EndAt(Node);
            UiKit.Label(box, $"■ {name}: {s.RT.Name.ToLower()}", 13, ArmCols[i % ArmCols.Length]);
            int lanes = s.LanesInto(e);
            if (lanes > 0 && !lights)
            {
                var sr = new HBoxContainer(); box.AddChild(sr);
                foreach (var sg in new[] { ApproachSign.Auto, ApproachSign.Priority, ApproachSign.GiveWay, ApproachSign.Stop })
                {
                    var sign = sg;
                    UiKit.Button(sr, sg == ApproachSign.Auto ? "Auto" : Millbrook.City.SignName(sg), () => Do(City.SetSign(seg, Node, sign)), s.Sign[e] == sg, 0);
                }
            }
            if (lanes > 0)
            {
                // lane control: one group of arrows per lane, as the driver sees them (kerbside lane on the left)
                byte can = LaneGraph.TurnsAvailable(City.Roads, s, Node);
                var set = s.LaneTurns[e] != null && s.LaneTurns[e].Length == lanes ? s.LaneTurns[e] : null;
                var mask = set ?? LaneGraph.DefaultLaneTurns(lanes);
                var lr = new HBoxContainer(); box.AddChild(lr);
                UiKit.Label(lr, "lanes ", 12, UiKit.Muted);
                for (int li = lanes - 1; li >= 0; li--)
                {
                    foreach (var (bit, glyph) in new[] { (TurnBits.Left, "←"), (TurnBits.Straight, "↑"), (TurnBits.Right, "→") })
                    {
                        if ((can & bit) == 0) continue;
                        int lane = li; byte b = bit;
                        UiKit.Button(lr, glyph, () =>
                        {
                            var next = (byte[])mask.Clone();
                            next[lane] ^= b;
                            Do(City.SetLaneTurns(seg, Node, next));
                        }, (mask[li] & bit) != 0, 30);
                    }
                    if (li > 0) UiKit.Label(lr, " | ", 12, UiKit.Muted);
                }
                if (set != null) UiKit.Button(lr, "auto", () => Do(City.SetLaneTurns(seg, Node, null)), false, 0);
            }
            else UiKit.Small(box, "one way, leading away");
            if (s.Type != RoadType.RoundaboutRing)
            {
                var cr = new HBoxContainer(); box.AddChild(cr);
                UiKit.Label(cr, "crossing ", 12, UiKit.Muted);
                foreach (var ck in new[] { Crossing.None, Crossing.Zebra, Crossing.Signal })
                {
                    var kind = ck;
                    UiKit.Button(cr, Millbrook.City.CrossingName(ck), () => Do(City.SetCrossing(seg, Node, kind)), s.Cross[e] == ck, 0);
                }
            }
        }
        UiKit.Small(outer, $"Lights £{Millbrook.City.LightsCost:N0} · signs £{Millbrook.City.SignCost:N0} · zebra £{Millbrook.City.ZebraCost:N0}\npush-button £{Millbrook.City.SignalCrossingCost:N0} · lane arrows free");
    }
}
