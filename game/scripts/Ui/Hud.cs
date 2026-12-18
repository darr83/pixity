using Godot;
using Millbrook;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Zoning;
using MillbrookGame.Tools;

namespace MillbrookGame.Ui;

/// <summary>Top bar, tool rail, tool options, inspector and messages.</summary>
public partial class Hud : Control
{
    Main _game;
    Label _date, _pop, _funds, _jobs, _cursor, _toast, _hint;
    Control _demandR, _demandC, _demandI;
    VBoxContainer _options, _info, _rail;
    PanelContainer _infoPanel;
    HBoxContainer _speeds;
    double _toastTime, _infoTimer;

    public void Setup(Main game)
    {
        _game = game;
        Theme = UiKit.MakeTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;

        // top bar
        var top = new PanelContainer { Position = Vector2.Zero, CustomMinimumSize = new Vector2(1600, 56) };
        top.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.Bg, UiKit.Shadow, 0, 0));
        top.SetAnchorsPreset(LayoutPreset.TopWide);
        AddChild(top);
        var bar = new HBoxContainer(); bar.AddThemeConstantOverride("separation", 18);
        top.AddChild(bar);
        var logo = new PanelContainer(); logo.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.Mint, UiKit.Shadow, 3, 0));
        UiKit.Label(logo, "M", 18, UiKit.Shadow); bar.AddChild(logo);
        var name = new VBoxContainer(); bar.AddChild(name);
        UiKit.Label(name, "MILLBROOK", 18);
        UiKit.Small(name, "Pennine valley borough");
        _date = UiKit.Label(bar, "", 16, UiKit.Amber);
        _speeds = new HBoxContainer(); bar.AddChild(_speeds);
        RebuildSpeeds();
        bar.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _pop = Stat(bar, "POPULATION");
        _jobs = Stat(bar, "JOBS");
        _funds = Stat(bar, "FUNDS");
        var dem = new VBoxContainer(); bar.AddChild(dem);
        UiKit.Small(dem, "DEMAND R C I");
        var bars = new HBoxContainer { CustomMinimumSize = new Vector2(60, 22) }; dem.AddChild(bars);
        _demandR = DemandBar(bars, UiKit.Mint); _demandC = DemandBar(bars, UiKit.Blue); _demandI = DemandBar(bars, UiKit.Amber);
        UiKit.Button(bar, "Save (F5)", () => _game.SaveGame(), false, 0);
        UiKit.Button(bar, "Load (F9)", () => _game.LoadGame(), false, 0);
        UiKit.Button(bar, "New demo", () => _game.NewCity(true), false, 0);

        // tool rail
        var railPanel = new PanelContainer { Position = new Vector2(14, 72) };
        AddChild(railPanel);
        _rail = new VBoxContainer(); railPanel.AddChild(_rail);
        RebuildRail();

        // options panel
        var opt = new PanelContainer();
        opt.SetAnchorsPreset(LayoutPreset.BottomLeft);
        opt.Position = new Vector2(150, 0);
        opt.GrowVertical = GrowDirection.Begin;
        opt.AnchorTop = 1; opt.AnchorBottom = 1; opt.OffsetBottom = -48; opt.OffsetLeft = 150; opt.OffsetTop = -48;
        AddChild(opt);
        _options = new VBoxContainer { CustomMinimumSize = new Vector2(330, 0) }; _options.AddThemeConstantOverride("separation", 8);
        opt.AddChild(_options);

        // inspector
        _infoPanel = new PanelContainer { Visible = false };
        _infoPanel.AnchorLeft = 1; _infoPanel.AnchorRight = 1; _infoPanel.OffsetLeft = -340; _infoPanel.OffsetRight = -14; _infoPanel.OffsetTop = 72;
        AddChild(_infoPanel);
        _info = new VBoxContainer { CustomMinimumSize = new Vector2(310, 0) }; _info.AddThemeConstantOverride("separation", 6);
        _infoPanel.AddChild(_info);

        // footer: hint and toast
        var foot = new PanelContainer();
        foot.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.Bg, UiKit.Shadow, 0, 0));
        foot.AnchorTop = 1; foot.AnchorBottom = 1; foot.AnchorRight = 1; foot.OffsetTop = -36;
        AddChild(foot);
        var fb = new HBoxContainer(); fb.AddThemeConstantOverride("separation", 16); foot.AddChild(fb);
        var tag = new PanelContainer(); tag.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.Red, UiKit.Red, 0, 0)); UiKit.Label(tag, "GAZETTE", 12); fb.AddChild(tag);
        _toast = UiKit.Label(fb, "Welcome to Millbrook.", 13);
        fb.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _hint = UiKit.Label(fb, "", 13, UiKit.Muted);

        _cursor = new Label { Visible = false };
        _cursor.AddThemeFontSizeOverride("font_size", 13);
        _cursor.AddThemeColorOverride("font_color", UiKit.Mint);
        var cs = UiKit.Box(UiKit.Shadow, UiKit.Mint, 0, 2); cs.ContentMarginTop = 2; cs.ContentMarginBottom = 2; cs.ContentMarginLeft = 6; cs.ContentMarginRight = 6;
        _cursor.AddThemeStyleboxOverride("normal", cs);
        AddChild(_cursor);
        RefreshOptions();
    }

    Label Stat(Control parent, string title)
    {
        var v = new VBoxContainer(); parent.AddChild(v);
        UiKit.Small(v, title);
        return UiKit.Label(v, "", 17);
    }

    static Control DemandBar(Control parent, Color c)
    {
        var holder = new Control { CustomMinimumSize = new Vector2(14, 22) };
        var bar = new ColorRect { Color = c, Size = new Vector2(14, 10), Position = new Vector2(0, 12) };
        holder.AddChild(bar);
        parent.AddChild(holder);
        return bar;
    }

    public void RebuildSpeeds()
    {
        foreach (var c in _speeds.GetChildren()) c.QueueFree();
        string[] labels = { "II", "1", "2", "3" };
        for (int i = 0; i < 4; i++)
        {
            int s = i;
            UiKit.Button(_speeds, labels[i], () => { _game.Speed = s; RebuildSpeeds(); }, _game.Speed == i, 34);
        }
    }

    public void RebuildRail()
    {
        foreach (var c in _rail.GetChildren()) c.QueueFree();
        foreach (var t in _game.ToolList)
        {
            var tool = t;
            var b = UiKit.Button(_rail, tool.Name, () => _game.SetTool(tool), _game.CurrentTool == tool, 104);
            b.CustomMinimumSize = new Vector2(104, 44);
        }
    }

    public void RefreshOptions()
    {
        foreach (var c in _options.GetChildren()) c.QueueFree();
        _game.CurrentTool?.BuildOptions(_options);
        RebuildRail();
    }

    public void Toast(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return;
        _toast.Text = msg;
        _toastTime = 6;
    }

    string _cursorText;
    public void SetCursorText(string t) => _cursorText = t;

    public void UpdateHud(double delta)
    {
        var vs = GetViewportRect().Size;
        if (Size != vs) { Position = Vector2.Zero; Size = vs; }
        var c = _game.City;
        _date.Text = c.Clock.Format();
        _pop.Text = c.Pop.Count.ToString("N0");
        int jobs = c.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built).Sum(b => b.Jobs);
        _jobs.Text = $"{c.Pop.Employed:N0} / {jobs:N0}";
        _funds.Text = $"£{c.Council.Funds:N0}";
        _funds.AddThemeColorOverride("font_color", c.Council.Funds < 0 ? UiKit.Red : UiKit.Text);
        float r = (float)c.Demand, cm = Mathf.Clamp(c.Pop.Count / 4000f, 0.1f, 1), ind = Mathf.Clamp(c.Pop.Unemployed / 300f, 0.05f, 1);
        Set(_demandR, r); Set(_demandC, cm); Set(_demandI, ind);
        _hint.Text = _game.CurrentTool?.Hint ?? "";

        if (_cursorText != null)
        {
            _cursor.Visible = true; _cursor.Text = _cursorText;
            _cursor.Position = GetViewport().GetMousePosition() + new Vector2(18, 14);
        }
        else _cursor.Visible = false;
        _cursorText = null;

        _infoTimer -= delta;
        if (_infoTimer <= 0) { _infoTimer = 0.25; UpdateInfo(); }
    }

    static void Set(Control bar, float v) { float h = 4 + 18 * Mathf.Clamp(v, 0, 1); bar.Size = new Vector2(14, h); bar.Position = new Vector2(0, 22 - h); }

    void UpdateInfo()
    {
        foreach (var ch in _info.GetChildren()) ch.QueueFree();
        var insp = _game.CurrentTool as InspectTool;
        var c = _game.City;
        if (insp == null || (insp.Vehicle < 0 && insp.Building < 0)) { _infoPanel.Visible = false; return; }
        _infoPanel.Visible = true;
        if (insp.Vehicle >= 0)
        {
            var v = c.Traffic.Vehicles[insp.Vehicle];
            if (!v.Alive || !c.Pop.Trips.TryGetValue(v.TripId, out var trip)) { UiKit.Small(_info, "This car has arrived."); return; }
            var p = c.Pop.Persons[trip.Person];
            PersonCard(p);
            var to = c.Zones.Buildings[trip.To];
            Box("RIGHT NOW", $"Driving to {Describe(to)} ({trip.Purpose.ToString().ToLower()})",
                $"{v.Speed * 2.237f:F0} mph · {v.Route.Length - v.RouteIdx} road sections to go{(insp.Follow ? " · following" : "")}");
        }
        else
        {
            var b = c.Zones.Buildings[insp.Building];
            UiKit.Title(_info, Describe(b));
            UiKit.Small(_info, $"{StyleInfo.Get(b.Style).Name} · {b.Tenure} · {b.State}");
            if (b.Homes > 0)
            {
                UiKit.Label(_info, $"Homes {b.Households.Count}/{b.Homes}", 13);
                foreach (var hid in b.Households.Take(6))
                {
                    var hh = c.Pop.Households[hid];
                    var names = string.Join(", ", hh.Members.Select(m => c.Pop.Persons[m]).Select(m => $"{Names.First(m.First, m.Female)} {m.Age}"));
                    UiKit.Small(_info, $"{Names.Last(c.Pop.Persons[hh.Members[0]].Last)}: {names}{(hh.HasCar ? " · car" : "")}");
                }
                if (b.Households.Count > 0)
                {
                    var p = c.Pop.Persons[c.Pop.Households[b.Households[0]].Members[0]];
                    PersonCard(p);
                }
            }
            if (b.Jobs > 0)
            {
                UiKit.Label(_info, $"Jobs filled {b.Workers.Count}/{b.Jobs}", 13);
                int here = b.Workers.Count(w => c.Pop.Persons[w].Location == b.Id);
                UiKit.Small(_info, $"{here} at work right now");
            }
        }
    }

    void PersonCard(Person p)
    {
        var c = _game.City;
        UiKit.Title(_info, $"{p.Name}, {p.Age}");
        string job = p.Job >= 0 ? $"{StyleInfo.Get(c.Zones.Buildings[p.Job].Style).Name} worker, shift {p.ShiftStart / 60:00}:{p.ShiftStart % 60:00}" :
            p.Retired ? "Retired" : p.Age < 17 ? "Child" : $"Looking for work ({p.DaysUnemployed} days)";
        UiKit.Small(_info, job);
        string[] edu = { "No qualifications", "GCSEs", "A-levels", "Apprenticeship", "Degree" };
        var hh = c.Pop.Households[p.Household];
        UiKit.Label(_info, $"Home: {Describe(c.Zones.Buildings[hh.Home])}", 13);
        UiKit.Label(_info, $"Household: {hh.Members.Count} · {(hh.HasCar ? "has a car" : "no car")}", 13);
        UiKit.Label(_info, $"Education: {edu[p.Edu]}", 13);
        if (p.Wage > 0 && p.Job >= 0) UiKit.Label(_info, $"Wage: £{p.Wage:N0}/month", 13);
        UiKit.Label(_info, $"Doing: {p.Activity}", 13);
    }

    void Box(string title, string line1, string line2)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.BgDark, UiKit.Amber, 0));
        var v = new VBoxContainer(); panel.AddChild(v);
        UiKit.Label(v, title, 11, UiKit.Amber);
        UiKit.Label(v, line1, 13);
        UiKit.Small(v, line2);
        _info.AddChild(panel);
    }

    string Describe(Building b)
    {
        var c = _game.City;
        var seg = c.Roads.Segments[b.Seg];
        int no = (b.Lot % 60) * 2 + 1;
        string street = StreetName(seg.Id);
        return b.Style switch
        {
            Style.Shops => $"{ShopName(b.Seed)}, {street}",
            Style.Offices => $"{street} House offices",
            Style.Factory or Style.Warehouse => $"Unit {b.Lot % 90 + 1}, {street}",
            Style.Flats => $"{(new[] { "Mill", "Canal", "Weaver", "Brook", "Moor" })[b.Seed % 5]} Court, {street}",
            _ => $"{no} {street}",
        };
    }

    static readonly string[] Streets = { "Canal Row", "Mill Lane", "Station Road", "Church Street", "Victoria Road", "Albert Street", "Moor Lane", "Brook Street", "Peel Road", "Cotton Street", "Chapel Street", "Park Avenue", "Bridge Road", "Weaver Close", "Heather Way", "Hollins Road", "Spinners Way", "Clough Lane" };
    static string StreetName(int seg) => Streets[Millbrook.Core.Rng.Hash(seg / 3) % Streets.Length];
    static string ShopName(uint seed) => new[] { "FreshWay", "The Red Lion", "Patel's News", "Brookside Bakery", "Mill Café", "Valley Chippy", "Hair by Gemma", "Pennine Pharmacy", "Corner Hardware", "Bloom Florist" }[seed % 10];
}
