using Godot;
using Millbrook;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Services;
using MillbrookGame.Render;
using Millbrook.Zoning;
using MillbrookGame.Tools;

namespace MillbrookGame.Ui;

/// <summary>Top bar, tool rail, tool options, inspector and messages.</summary>
public partial class Hud : Control
{
    Main _game;
    Label _date, _pop, _funds, _jobs, _happy, _cursor, _toast, _hint, _legend;
    Control _demandR, _demandC, _demandI;
    VBoxContainer _options, _info, _rail, _budget, _overlayBox;
    PanelContainer _infoPanel, _budgetPanel;
    int _newsSeen;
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
        _happy = Stat(bar, "HAPPINESS");
        var dem = new VBoxContainer(); bar.AddChild(dem);
        UiKit.Small(dem, "DEMAND R C I");
        var bars = new HBoxContainer { CustomMinimumSize = new Vector2(60, 22) }; dem.AddChild(bars);
        _demandR = DemandBar(bars, UiKit.Mint); _demandC = DemandBar(bars, UiKit.Blue); _demandI = DemandBar(bars, UiKit.Amber);
        UiKit.Button(bar, "Budget (M)", ToggleBudget, false, 0);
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

        // budget panel (toggled)
        _budgetPanel = new PanelContainer { Visible = false };
        _budgetPanel.AnchorLeft = 0.5f; _budgetPanel.AnchorRight = 0.5f; _budgetPanel.OffsetLeft = -260; _budgetPanel.OffsetRight = 260; _budgetPanel.OffsetTop = 72;
        AddChild(_budgetPanel);
        _budget = new VBoxContainer { CustomMinimumSize = new Vector2(500, 0) }; _budget.AddThemeConstantOverride("separation", 6);
        _budgetPanel.AddChild(_budget);

        // overlay picker, bottom right
        var ov = new PanelContainer();
        ov.AnchorLeft = 1; ov.AnchorRight = 1; ov.AnchorTop = 1; ov.AnchorBottom = 1;
        ov.OffsetLeft = -560; ov.OffsetRight = -14; ov.OffsetBottom = -48; ov.GrowVertical = GrowDirection.Begin; ov.OffsetTop = -48;
        AddChild(ov);
        _overlayBox = new VBoxContainer(); ov.AddChild(_overlayBox);
        RebuildOverlays();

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

    public void RebuildOverlays()
    {
        foreach (var c in _overlayBox.GetChildren()) c.QueueFree();
        var row = new HFlowContainer(); _overlayBox.AddChild(row);
        UiKit.Small(row, "OVERLAY ");
        foreach (var (mode, name, legend) in DataOverlay.Modes)
        {
            var m = mode;
            UiKit.Button(row, name, () => { _game.Data.Mode = m; RebuildOverlays(); }, _game.Data.Mode == m, 0);
        }
        var cur = DataOverlay.Modes.First(x => x.mode == _game.Data.Mode);
        if (cur.legend != "") _legend = UiKit.Small(_overlayBox, cur.legend);
    }

    public void ToggleBudget()
    {
        _budgetPanel.Visible = !_budgetPanel.Visible;
        if (_budgetPanel.Visible) RebuildBudget();
    }

    void RebuildBudget()
    {
        foreach (var ch in _budget.GetChildren()) ch.QueueFree();
        var c = _game.City; var co = c.Council;
        var head = new HBoxContainer(); _budget.AddChild(head);
        UiKit.Title(head, "Council budget");
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        UiKit.Button(head, "Close", ToggleBudget, false, 0);

        Slider("Council tax", co.TaxRate, v => co.TaxRate = v, 0.5, 1.5, 0.05,
               $"Band D £{1950 * co.TaxRate:N0}/yr · higher tax brings money in but makes people less happy");
        var up = c.Services.MonthlyUpkeep();
        for (int i = 0; i < 5; i++)
        {
            int k = i;
            int count = c.Services.BuiltIn((ServiceCategory)i).Count();
            Slider(Millbrook.Economy.Council.CategoryNames[k], co.Budget[k], v => co.Budget[k] = v, 0.5, 1.5, 0.1,
                   count == 0 ? "Nothing built yet" : $"{count} buildings · £{up[i]:N0}/month · more budget = better staffed, faster, better rated");
        }

        var m = co.History.Count > 0 ? co.History[^1] : co.Current;
        UiKit.Label(_budget, co.History.Count > 0 ? "LAST MONTH" : "THIS MONTH SO FAR (income is collected at the end of each month)", 12, UiKit.Amber);
        var grid = new GridContainer { Columns = 4 }; grid.AddThemeConstantOverride("h_separation", 22); _budget.AddChild(grid);
        void Row(string a, double x, string b, double y)
        {
            UiKit.Label(grid, a, 13); UiKit.Label(grid, $"£{x:N0}", 13, UiKit.Mint);
            UiKit.Label(grid, b, 13); UiKit.Label(grid, y == 0 && b == "" ? "" : $"£{y:N0}", 13, UiKit.Red);
        }
        Row("Council tax", m.CouncilTax, "Services", m.ServiceUpkeep.Sum());
        Row("Business rates", m.BusinessRates, "Road upkeep", m.RoadUpkeep);
        Row("Social rents", m.SocialRents, "Building", m.RoadBuilding + m.ServiceBuilding);
        Row("Government grant", m.Grants, "Council homes", m.SocialUpkeep);
        Row("Utility bills", m.UtilityBills, "Paupers' funerals", m.Funerals);
        Row("Lot sales", m.LotSales, "", 0);
        UiKit.Label(_budget, $"Balance {(m.Income - m.Spending >= 0 ? "+" : "-")}£{Math.Abs(m.Income - m.Spending):N0}   ·   funds £{co.Funds:N0}", 15,
                    m.Income >= m.Spending ? UiKit.Mint : UiKit.Red);
    }

    void Slider(string name, double value, Action<double> set, double min, double max, double step, string note)
    {
        var row = new HBoxContainer(); _budget.AddChild(row);
        UiKit.Label(row, name, 14).CustomMinimumSize = new Vector2(130, 0);
        UiKit.Button(row, "−", () => { set(Math.Max(min, Math.Round((value - step) * 100) / 100)); RebuildBudget(); }, false, 30);
        var bar = new ProgressBar { MinValue = min, MaxValue = max, Value = value, ShowPercentage = false, CustomMinimumSize = new Vector2(150, 16), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        bar.AddThemeStyleboxOverride("fill", UiKit.Box(value > 1.001 ? UiKit.Amber : value < 0.999 ? UiKit.Blue : UiKit.Mint, UiKit.Shadow, 0, 0));
        bar.AddThemeStyleboxOverride("background", UiKit.Box(UiKit.BgDark, UiKit.Border, 0, 1));
        row.AddChild(bar);
        UiKit.Button(row, "+", () => { set(Math.Min(max, Math.Round((value + step) * 100) / 100)); RebuildBudget(); }, false, 30);
        UiKit.Label(row, $"{value * 100:F0}%", 14, UiKit.Amber);
        UiKit.Small(_budget, "   " + note);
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
        _happy.Text = $"{c.Life.AvgHappiness:F0}%";
        _happy.AddThemeColorOverride("font_color", DataOverlay.Ramp((c.Life.AvgHappiness - 35) / 50f));
        // the Gazette prints the latest town news
        if (c.NewsLog.Count != _newsSeen)
        {
            if (c.NewsLog.Count > 0 && c.NewsLog.Count > _newsSeen) Toast(c.NewsLog[^1].text);
            _newsSeen = c.NewsLog.Count;
        }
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
            if (v.Alive && v.TripId < 0 && c.Services.Trips.TryGetValue(-v.TripId, out var st)) { ServiceVehicleCard(v, st); return; }
            if (!v.Alive || !c.Pop.Trips.TryGetValue(v.TripId, out var trip)) { UiKit.Small(_info, "This car has arrived."); return; }
            var p = c.Pop.Persons[trip.Person];
            PersonCard(p);
            var to = c.Zones.Buildings[trip.To];
            Box("RIGHT NOW", $"Driving to {c.Describe(to)} ({trip.Purpose.ToString().ToLower()})",
                $"{v.Speed * 2.237f:F0} mph · {v.Route.Length - v.RouteIdx} road sections to go{(insp.Follow ? " · following" : "")}");
        }
        else
        {
            var b = c.Zones.Buildings[insp.Building];
            if (b.IsService) { ServiceCard(b); return; }
            UiKit.Title(_info, c.Describe(b));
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
                    var hh0 = c.Pop.Households[b.Households[0]];
                    var p = c.Pop.Persons[hh0.Members.FirstOrDefault(m => c.Pop.Persons[m].Alive, hh0.Members[0])];
                    PersonCard(p);
                }
                if (b.Waste >= 6) UiKit.Label(_info, $"{(int)(b.Waste / 6)} bin bags waiting for collection", 13, UiKit.Amber);
                if (!b.Powered) UiKit.Label(_info, "Power cut", 13, UiKit.Red);
                if (!b.Watered) UiKit.Label(_info, "No running water", 13, UiKit.Red);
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
        string job = p.Dead ? "Died" : p.Job >= 0 ? $"{(c.Zones.Buildings[p.Job].IsService ? ServiceInfo.Get(c.Zones.Buildings[p.Job].Service).Name : StyleInfo.Get(c.Zones.Buildings[p.Job].Style).Name)} worker, shift {p.ShiftStart / 60:00}:{p.ShiftStart % 60:00}" :
            p.School >= 0 ? $"Pupil at {c.Describe(c.Zones.Buildings[p.School])}" :
            p.Retired ? "Retired" : p.Age < 4 ? "Too young for school" : p.Age < 16 ? "Child (no school place!)" : $"Looking for work ({p.DaysUnemployed} days)";
        UiKit.Small(_info, job);
        string[] edu = { "No qualifications", "GCSEs", "A-levels", "Apprenticeship", "Degree" };
        var hh = c.Pop.Households[p.Household];
        if (hh.Home >= 0) UiKit.Label(_info, $"Home: {c.Describe(c.Zones.Buildings[hh.Home])}", 13);
        UiKit.Label(_info, $"Household: {hh.Members.Count} · {(hh.HasCar ? "has a car" : "no car")}", 13);
        UiKit.Label(_info, $"Education: {edu[p.Edu]}", 13);
        if (p.Wage > 0 && p.Job >= 0) UiKit.Label(_info, $"Wage: £{p.Wage:N0}/month", 13);
        UiKit.Label(_info, $"Doing: {p.Activity}", 13);
        Meter("Health", p.Health / 100f, p.Condition == Condition.None ? "" : p.Condition switch
        {
            Condition.Minor => "a cold", Condition.Serious => p.WaitingList ? "seriously ill · on a waiting list" : "seriously ill",
            Condition.Chronic => "long-term condition", _ => "emergency",
        });
        Meter("Happiness", p.Happiness / 100f, p.GriefDays > 0 ? "grieving" : p.CrimeVictimDays > 0 ? "burgled recently" : "");
        if (p.Gp >= 0) UiKit.Small(_info, $"GP: {c.Describe(c.Zones.Buildings[p.Gp])}");
        if (p.PregnantDue >= 0) UiKit.Small(_info, $"Expecting a baby in {Math.Max(0, p.PregnantDue - c.Clock.Day)} days");
        if (p.Life.Count > 0)
        {
            UiKit.Label(_info, "LIFE STORY", 11, UiKit.Amber);
            foreach (var e in p.Life.TakeLast(7))
                UiKit.Small(_info, $"{Millbrook.Core.GameClock.Epoch.AddDays(e.Day):d MMM yyyy}  {e.Text}");
        }
    }

    void Meter(string name, float v, string note)
    {
        var row = new HBoxContainer(); _info.AddChild(row);
        UiKit.Label(row, name, 13).CustomMinimumSize = new Vector2(82, 0);
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, Value = v, ShowPercentage = false, CustomMinimumSize = new Vector2(110, 12), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        bar.AddThemeStyleboxOverride("fill", UiKit.Box(DataOverlay.Ramp(v), UiKit.Shadow, 0, 0));
        bar.AddThemeStyleboxOverride("background", UiKit.Box(UiKit.BgDark, UiKit.Border, 0, 1));
        row.AddChild(bar);
        if (note != "") UiKit.Small(row, note);
    }

    void ServiceCard(Building b)
    {
        var c = _game.City;
        var info = ServiceInfo.Get(b.Service);
        var st = c.Services.State(b);
        UiKit.Title(_info, c.Describe(b));
        UiKit.Small(_info, info.Blurb);
        if (b.State != BuildState.Built) { UiKit.Label(_info, $"Under construction · {b.Progress * 100:F0}%", 13, UiKit.Amber); return; }
        if (b.Jobs > 0)
        {
            Meter("Staff", c.Services.Staffing(b), $"{b.Workers.Count}/{b.Jobs}");
            Meter("Quality", Math.Min(1, c.Services.Quality(b)), $"budget {c.Council.Budget[(int)info.Category] * 100:F0}%");
        }
        switch (info.Category)
        {
            case ServiceCategory.Education:
                UiKit.Label(_info, $"Pupils {st.Pupils.Count} / {info.Capacity}", 13);
                UiKit.Label(_info, $"Inspection: {st.Rating}", 13, st.Rating switch { "Outstanding" or "Good" => UiKit.Mint, "Not inspected" => UiKit.Muted, _ => UiKit.Red });
                int here = st.Pupils.Count(id => c.Pop.Persons[id].Location == b.Id);
                UiKit.Small(_info, $"{here} pupils in school right now");
                break;
            case ServiceCategory.Health when b.Service == ServiceType.GpSurgery:
                UiKit.Label(_info, $"Patients registered {st.Patients.Count:N0} / {info.Capacity:N0}", 13);
                UiKit.Label(_info, $"Waiting for an appointment: {st.Queue.Count}", 13);
                UiKit.Small(_info, $"{st.Served} appointments so far · average wait {c.Health.AvgGpWaitDays:F1} days");
                break;
            case ServiceCategory.Health:
                UiKit.Label(_info, $"{(b.Service == ServiceType.CareHome ? "Residents" : "Beds in use")} {st.Patients.Count} / {info.Capacity}", 13);
                if (b.Service == ServiceType.Hospital)
                {
                    UiKit.Label(_info, $"Waiting list {st.Queue.Count}", 13);
                    UiKit.Small(_info, $"{st.Served} admissions · {st.Births} babies born here");
                }
                break;
            case ServiceCategory.Emergency:
                UiKit.Label(_info, $"Vehicles out {st.UnitsOut} / {info.Units}", 13);
                UiKit.Label(_info, $"Call-outs {st.Incidents} · average response {st.AvgResponseMin:F1} min", 13);
                foreach (var inc in c.Emergency.Log.Where(i => i.Responder == b.Id).TakeLast(4).Reverse())
                    UiKit.Small(_info, $"{Millbrook.Core.GameClock.Epoch.AddSeconds(inc.Time):ddd HH:mm} {inc.Type}: {inc.Outcome}");
                break;
            case ServiceCategory.DeathCare:
                if (b.Service == ServiceType.Cemetery) Meter("Plots used", st.Plots / (float)info.Capacity, $"{st.Plots}/{info.Capacity}");
                else if (b.Service == ServiceType.FuneralDirector) UiKit.Label(_info, $"Hearses out {st.UnitsOut} / {info.Units} · funerals waiting {c.DeathCare.Waiting}", 13);
                UiKit.Small(_info, $"{st.Served} funerals so far");
                foreach (var r in c.DeathCare.Records.Where(r => r.Venue == b.Id || r.FuneralDirector == b.Id).TakeLast(3).Reverse())
                    UiKit.Small(_info, $"{c.Pop.Persons[r.Person].Name}: {(r.Result != "" ? r.Result : r.Stage.ToString())}");
                break;
            case ServiceCategory.Utilities:
                var u = c.Utilities;
                switch (b.Service)
                {
                    case ServiceType.GasPowerStation or ServiceType.WindTurbine or ServiceType.Substation:
                        Meter("Grid load", (float)(u.PowerDemandKw / Math.Max(1, u.PowerSupplyKw)), $"{u.PowerDemandKw / 1000:F1} of {u.PowerSupplyKw / 1000:F1} MW");
                        if (b.Service == ServiceType.WindTurbine) UiKit.Small(_info, $"Wind {u.Wind * 100:F0}% · makes up to {info.Capacity / 1000.0:F1} MW");
                        if (u.Unpowered > 0) UiKit.Label(_info, $"{u.Unpowered} buildings without power", 13, UiKit.Red);
                        break;
                    case ServiceType.WasteDepot:
                        UiKit.Label(_info, $"Lorries out {st.UnitsOut} / {info.Units}", 13);
                        UiKit.Small(_info, $"{u.BinRounds:N0} rounds · {u.BagsCollected:N0} bags collected");
                        break;
                    case ServiceType.SewageWorks:
                        UiKit.Label(_info, u.RiverPolluted ? "Overloaded: sewage is reaching the river" : "Treating the town's sewage", 13, u.RiverPolluted ? UiKit.Red : UiKit.Mint);
                        break;
                    default:
                        Meter("Water use", (float)(u.WaterDemand / Math.Max(1, u.WaterSupply)), $"{u.WaterDemand:N0} of {u.WaterSupply:N0} m³/day");
                        if (u.Unwatered > 0) UiKit.Label(_info, $"{u.Unwatered} buildings with dry taps", 13, UiKit.Red);
                        break;
                }
                break;
        }
        UiKit.Small(_info, $"Upkeep £{info.Upkeep * c.Council.Budget[(int)info.Category]:N0}/month");
    }

    void ServiceVehicleCard(Millbrook.Traffic.Vehicle v, ServiceTrip t)
    {
        var c = _game.City;
        string[] names = { "Car", "Fire engine", "Police car", "Ambulance", "Hearse", "Bin lorry" };
        UiKit.Title(_info, names[Math.Min(5, (int)v.Kind)]);
        UiKit.Small(_info, $"From {c.Describe(c.Zones.Buildings[t.Base])}");
        string job = t.Incident >= 0 ? c.Emergency.Log.LastOrDefault(i => i.Id == t.Incident)?.Outcome ?? "" :
                     t.Death >= 0 ? "Funeral director at work" : t.Round >= 0 ? "Bin round" : "";
        Box(v.Blue ? "BLUE LIGHTS" : "ON DUTY", $"Heading to {c.Describe(c.Zones.Buildings[t.To])}", $"{v.Speed * 2.237f:F0} mph · {job}");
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

}
