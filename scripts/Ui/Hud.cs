using Godot;
using Millbrook;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.Services;
using MillbrookGame.Render;
using Millbrook.Transport;
using Millbrook.Zoning;
using MillbrookGame.Tools;

namespace MillbrookGame.Ui;

/// <summary>Top bar, tool rail, tool options, inspector and messages.</summary>
public partial class Hud : Control
{
    public int CouncilTab;
    Main _game;
    Label _date, _pop, _funds, _jobs, _happy, _cursor, _toast, _hint, _legend;
    Control _demandR, _demandC, _demandI;
    VBoxContainer _options, _info, _rail, _budget, _overlayBox;
    PanelContainer _infoPanel, _budgetPanel, _linesPanel;
    VBoxContainer _lines;
    int _lineSel = -1;
    double _statsTimer, _linesTimer;
    public bool LinesOpen => _linesPanel.Visible;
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
        UiKit.Button(bar, "Lines", () => { if (_linesPanel.Visible) _linesPanel.Visible = false; else OpenLines(-1); }, false, 0);
        UiKit.Button(bar, "Council", ToggleBudget, false, 0);
        // one Game menu: save, load, new games and sound
        var menu = new PopupMenu();
        menu.AddItem("Save (F5)", 10);
        menu.AddItem("Load (F9)", 11);
        menu.AddSeparator();
        menu.AddItem("New game: empty map (one road in)", 0);
        menu.AddItem("New game: empty map with the tutorial", 3);
        menu.AddItem("New game: demo town (10,000 people)", 1);
        menu.AddItem("New game: demo city (54,000 people)", 2);
        menu.AddSeparator();
        menu.AddItem("Sound volume", 20);
        menu.AddItem("Music on/off (N)", 21);
        menu.IdPressed += id =>
        {
            switch (id)
            {
                case 10: _game.SaveGame(); break;
                case 11: _game.LoadGame(); break;
                case 0 or 3: _game.NewCity(false, tutorial: id == 3); break;
                case 1 or 2: _game.NewCity(true, big: id == 2); break;
                case 20: if (_game.Audio != null) Toast(_game.Audio.CycleVolume()); break;
                case 21: if (_game.Audio != null) { _game.Audio.Music = !_game.Audio.Music; Toast(_game.Audio.Music ? "Music on" : "Music off"); } break;
            }
        };
        AddChild(menu);
        Button menuBtn = null;
        menuBtn = UiKit.Button(bar, "Game ▾", () => menu.Popup(new Rect2I((Vector2I)(menuBtn.GlobalPosition + new Vector2(-180, menuBtn.Size.Y + 4)), Vector2I.Zero)), false, 0);
        SetupLife(bar, _date);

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
        _budgetPanel.AnchorLeft = 0.5f; _budgetPanel.AnchorRight = 0.5f; _budgetPanel.OffsetLeft = -340; _budgetPanel.OffsetRight = 340; _budgetPanel.OffsetTop = 72;
        AddChild(_budgetPanel);
        var bscroll = new ScrollContainer { CustomMinimumSize = new Vector2(680, 640), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _budgetPanel.AddChild(bscroll);
        _budget = new VBoxContainer { CustomMinimumSize = new Vector2(660, 0) }; _budget.AddThemeConstantOverride("separation", 6);
        bscroll.AddChild(_budget);

        // lines and timetables (toggled)
        _linesPanel = new PanelContainer { Visible = false };
        _linesPanel.AnchorLeft = 0.5f; _linesPanel.AnchorRight = 0.5f; _linesPanel.OffsetLeft = -330; _linesPanel.OffsetRight = 330; _linesPanel.OffsetTop = 72;
        AddChild(_linesPanel);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(640, 600), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _linesPanel.AddChild(scroll);
        _lines = new VBoxContainer { CustomMinimumSize = new Vector2(620, 0) }; _lines.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_lines);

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
        if (_budgetPanel.Visible) { _game.City.Tutorial.CouncilOpened = true; _lifePanel.Visible = false; RebuildBudget(); }
    }

    public void OpenCouncil(int tab) { CouncilTab = tab; _budgetPanel.Visible = true; _linesPanel.Visible = false; _lifePanel.Visible = false; _game.City.Tutorial.CouncilOpened = true; RebuildBudget(); }

    double _councilTimer;

    void RebuildBudget()
    {
        foreach (var ch in _budget.GetChildren()) ch.QueueFree();
        var c = _game.City; var co = c.Council;
        var head = new HBoxContainer(); _budget.AddChild(head);
        UiKit.Title(head, "Council");
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        UiKit.Small(head, $"Approval {co.Approval:F0}%   ");
        UiKit.Button(head, "Close", ToggleBudget, false, 0);
        var tabs = new HBoxContainer(); _budget.AddChild(tabs);
        string[] names = { "Budget", "Economy", "Housing", "Welfare", "Justice", "Policies" };
        for (int i = 0; i < names.Length; i++) { int k = i; UiKit.Button(tabs, names[i], () => { CouncilTab = k; RebuildBudget(); }, CouncilTab == i, 0); }
        if (CouncilTab != 0) { CouncilPage(CouncilTab); return; }

        Slider("Council tax", co.TaxRate, v => co.TaxRate = v, 0.5, 1.5, 0.05,
               $"Band D £{1950 * co.TaxRate:N0}/yr · higher tax brings money in but makes people less happy");
        UiKit.Button(_budget, co.AutoBalance ? "Finance officer balances the books ✓" : "Let the finance officer balance the books", () => { co.AutoBalance = !co.AutoBalance; RebuildBudget(); }, co.AutoBalance, 0);
        var up = c.Services.MonthlyUpkeep();
        for (int i = 0; i < Millbrook.Economy.Council.Categories; i++)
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
        Row("Bus and tram fares", m.Fares, "Bus and tram running", m.FleetCosts);
        Row("Parking charges", m.ParkingFees, "Bus passes (pensioners)", m.Concessions);
        Row("Taxi licences", m.TaxiLicences, "Benefits", m.Benefits);
        Row("Welfare grant", m.WelfareGrant, "Policies", m.PolicyCosts);
        Row("Late licences", m.PolicyIncome, "Loan repayments", m.LoanRepayments);
        Row("Leisure fees", m.LeisureIncome, "Social care and admin", m.CentralCosts);
        Row("Events", m.EventIncome, "Events", m.EventCosts);
        Row("Tourism", m.TourismIncome, "", 0);
        Row("Lot sales", m.LotSales, "", 0);
        Row("Borrowed", m.LoanIn, "", 0);
        UiKit.Label(_budget, $"Balance {(m.Income - m.Spending >= 0 ? "+" : "-")}£{Math.Abs(m.Income - m.Spending):N0}   ·   funds £{co.Funds:N0}", 15,
                    m.Income >= m.Spending ? UiKit.Mint : UiKit.Red);
        if (m.CtReduction > 0) UiKit.Small(_budget, $"Council tax reduction for low-income households: £{m.CtReduction:N0} · unpaid council tax £{c.Welfare.CouncilTaxUnpaid:N0}");
        var loans = new HBoxContainer(); _budget.AddChild(loans);
        UiKit.Label(loans, "BORROWING", 12, UiKit.Amber);
        UiKit.Button(loans, "Borrow £1m", () => { co.TakeLoan(1_000_000); RebuildBudget(); }, false, 0);
        UiKit.Button(loans, "Borrow £5m", () => { co.TakeLoan(5_000_000); RebuildBudget(); }, false, 0);
        UiKit.Small(_budget, co.Loans.Count == 0 ? $"No loans. Loans run 10 years at {Millbrook.Economy.Council.LoanRate:P1}." :
            $"{co.Loans.Count} loans · £{co.Loans.Sum(l => l.Payment):N0}/month · £{co.LoanBalance:N0} still to repay");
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
        _statsTimer -= delta;
        if (_statsTimer <= 0)
        {
            _statsTimer = 0.5;
            int jobs = c.Zones.Buildings.Where(b => b.Alive && b.State == BuildState.Built).Sum(b => b.Jobs);
            _jobs.Text = $"{c.Pop.Employed:N0} / {jobs:N0}";
        }
        _councilTimer -= delta;
        if (_budgetPanel.Visible && _councilTimer <= 0 && CouncilTab is 1 or 2 or 3) { _councilTimer = 5; RebuildBudget(); }
        _linesTimer -= delta;
        if (_linesPanel.Visible && _linesTimer <= 0) { _linesTimer = 2; RebuildLines(); }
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

        UpdateLife(delta);
        _infoTimer -= delta;
        if (_infoTimer <= 0) { _infoTimer = 0.25; UpdateInfo(); }
        Wrap(_info, 310);
        if (_budgetPanel.Visible) Wrap(_budget, 650);
    }

    /// <summary>Long lines in the side panels wrap instead of running off the edge.</summary>
    static void Wrap(Container box, float width)
    {
        foreach (var ch in box.GetChildren())
            if (ch is Label l && l.AutowrapMode == TextServer.AutowrapMode.Off)
            {
                l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                l.CustomMinimumSize = new Vector2(width, 0);
            }
    }

    static void Set(Control bar, float v) { float h = 4 + 18 * Mathf.Clamp(v, 0, 1); bar.Size = new Vector2(14, h); bar.Position = new Vector2(0, 22 - h); }

    void UpdateInfo()
    {
        foreach (var ch in _info.GetChildren()) ch.QueueFree();
        var insp = _game.CurrentTool as InspectTool;
        var c = _game.City;
        if (insp == null || (insp.Vehicle < 0 && insp.Building < 0 && insp.Stop < 0 && insp.Walker < 0)) { _infoPanel.Visible = false; return; }
        _infoPanel.Visible = true;
        if (insp.Stop >= 0) { StopCard(c.Transit.Stops[insp.Stop]); return; }
        if (insp.Walker >= 0)
        {
            var w = c.Travel.Peds.All[insp.Walker];
            if (!w.Alive) { UiKit.Small(_info, "They've arrived."); return; }
            var p = c.Pop.Persons[w.Person];
            PersonCard(p);
            return;
        }
        if (insp.Vehicle >= 0)
        {
            var v = c.Traffic.Vehicles[insp.Vehicle];
            if (v.Alive && c.Transit.VehicleOf(v.Id) is { } tv) { TransitVehicleCard(v, tv); return; }
            if (v.Alive && c.Taxis.CabOf(v.Id) is { } cab) { CabCard(v, cab); return; }
            if (v.Alive && c.Freight.OfVehicle(v.TripId) is { } ship) { FreightCard(v, ship); return; }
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
            if (c.Market.Of(b) is { } firm) { BusinessCard(b, firm); if (b.Homes == 0) return; }
            UiKit.Title(_info, c.Describe(b));
            UiKit.Small(_info, $"{StyleInfo.Get(b.Style).Name} · {b.Tenure} · {b.State}");
            if (b.Homes > 0)
            {
                UiKit.Label(_info, $"Homes {b.Households.Count}/{b.Homes}", 13);
                float price = c.Housing.PriceOf(b);
                UiKit.Small(_info, b.Tenure == Tenure.Social ? $"Council homes · rent £{c.Council.SocialRent:N0}/month · land value {b.LandValue * 100:F0}%" :
                    $"Worth about £{price:N0} · rent £{c.Housing.RentOf(b):N0}/month · council tax band {Millbrook.Economy.Housing.Band(price)} · land value {b.LandValue * 100:F0}%");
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
            if (b.Jobs > 0 && c.Market.Of(b) == null)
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
        string job = p.Dead ? "Died" : !p.Alive ? "Left Millbrook" : p.InPrison ? "In prison" : p.Job >= 0 ? $"{(c.Zones.Buildings[p.Job].IsService ? ServiceInfo.Get(c.Zones.Buildings[p.Job].Service).Name : c.Market.OfId(p.Job)?.Name ?? StyleInfo.Get(c.Zones.Buildings[p.Job].Style).Name)} ({Millbrook.Economy.BusinessInfo.OccupationNames[(int)Millbrook.Economy.Labour.OccupationOf(c.Zones.Buildings[p.Job], c.Market)].ToLower()}{(p.Grade > 0 ? $", grade {p.Grade}" : "")}), shift {p.ShiftStart / 60:00}:{p.ShiftStart % 60:00}" :
            p.WorksOutside ? "Works outside Millbrook" :
            p.School >= 0 ? $"Pupil at {c.Describe(c.Zones.Buildings[p.School])}" :
            p.AwayUntil >= 0 ? "Away at university" : p.RetrainUntil >= 0 ? "On a retraining course" :
            p.Retired ? "Retired" : p.Age < 4 ? "Too young for school" : p.Age < 16 ? "Child (no school place!)" : $"Looking for work for {p.DaysUnemployed} days ({Why(p.LostJob)})";
        UiKit.Small(_info, job);
        string[] edu = { "No qualifications", "GCSEs", "A-levels", "Apprenticeship", "Degree" };
        var hh = c.Pop.Households[p.Household];
        if (hh.Home >= 0) UiKit.Label(_info, $"Home: {c.Describe(c.Zones.Buildings[hh.Home])}", 13);
        UiKit.Label(_info, $"Household: {hh.Members.Count} · {(hh.HasCar ? "has a car" : "no car")}", 13);
        UiKit.Label(_info, $"Education: {edu[p.Edu]}", 13);
        if (p.Wage > 0 && p.Employed) UiKit.Label(_info, $"Wage: £{p.Wage:N0}/month", 13);
        MoneyLines(p);
        UiKit.Label(_info, $"Doing: {(p.Trip >= 0 && c.Pop.Trips.TryGetValue(p.Trip, out var tr) ? TripText(tr) : p.Activity.ToString())}", 13);
        Meter("Health", p.Health / 100f, p.Condition == Condition.None ? "" : p.Condition switch
        {
            Condition.Minor => "a cold", Condition.Serious => p.WaitingList ? "seriously ill · on a waiting list" : "seriously ill",
            Condition.Chronic => "long-term condition", _ => "emergency",
        });
        Meter("Happiness", p.Happiness / 100f, p.GriefDays > 0 ? "grieving" : p.CrimeVictimDays > 0 ? "victim of crime" : c.Pop.Households[p.Household].Debt > 2000 ? "worried about money" : "");
        if (p.Gp >= 0) UiKit.Small(_info, $"GP: {c.Describe(c.Zones.Buildings[p.Gp])}");
        if (p.PregnantDue >= 0) UiKit.Small(_info, $"Expecting a baby in {Math.Max(0, p.PregnantDue - c.Clock.Day)} days");
        if (p.Life != null && p.Life.Count > 0)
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

    string TripText(Trip t)
    {
        var c = _game.City;
        string to = c.Describe(c.Zones.Buildings[t.To]);
        if (t.LegIdx >= t.Legs.Count) return $"Travelling to {to}";
        var leg = t.Legs[t.LegIdx];
        var tr = c.Transit;
        return leg.Kind switch
        {
            LegKind.Walk => t.LegIdx + 1 < t.Legs.Count && t.Legs[t.LegIdx + 1].Kind == LegKind.Ride ? $"Walking to {tr.Stops[t.Legs[t.LegIdx + 1].BoardStop].Name}" :
                            t.LegIdx + 1 < t.Legs.Count && t.Legs[t.LegIdx + 1].Kind == LegKind.Drive ? "Walking to the car" : $"Walking to {to}",
            LegKind.Cycle => $"Cycling to {to}",
            LegKind.Drive => $"Driving to {to}",
            LegKind.Ride => tr.IsWaiting(t.Id) ? $"Waiting at {tr.Stops[leg.BoardStop].Name} for the {tr.Lines[leg.Line].Name}" : $"On the {tr.Lines[leg.Line].Name} to {tr.Stops[leg.AlightStop].Name}",
            LegKind.Taxi => $"Taking a taxi to {to}",
            LegKind.Delay => "Looking for a parking space",
            _ => $"Getting a lift to {to}",
        };
    }

    void StopCard(Stop st)
    {
        var c = _game.City; var tr = c.Transit;
        UiKit.Title(_info, st.Name);
        UiKit.Small(_info, st.Kind == StopKind.Station
            ? (st.Portal >= 0 ? "The main line to the rest of the country" : "Railway station" + (st.Seg >= 0 ? $" · {c.StreetName(st.Seg)}" : ""))
            : $"{(st.Kind == StopKind.Bus ? "Bus stop" : st.Kind == StopKind.Tram ? "Tram stop" : "Taxi rank")} · {c.StreetName(st.Seg)}");
        if (st.Portal >= 0)
        {
            UiKit.Label(_info, $"Waiting to come in {c.Rail.WaitingOutside(c.Clock.Seconds):N0} · arrived today {c.Rail.InToday:N0} · left today {c.Rail.OutToday:N0}", 13);
            UiKit.Small(_info, $"Yesterday {c.Rail.InYesterday:N0} in, {c.Rail.OutYesterday:N0} out · since the line opened {c.Rail.InTotal:N0} arrivals");
        }
        if (st.Kind == StopKind.TaxiRank)
        {
            UiKit.Label(_info, $"Cabs waiting {st.Cabs.Count} / {st.RankSpaces}", 13);
            return;
        }
        var lines = tr.Lines.Where(l => l.Alive && l.Stops.Contains(st.Id)).ToList();
        UiKit.Label(_info, lines.Count == 0 ? "No lines call here yet" : "Lines: " + string.Join(", ", lines.Select(l => l.Name)), 13, UiKit.Mint);
        UiKit.Label(_info, $"Waiting now {st.Waiting.Count} · boarded today {st.BoardedToday} · total {st.BoardedTotal:N0}", 13);
        double now = c.Clock.Seconds;
        foreach (var l in lines)
            for (int p = 0; p < l.Pattern.Length; p++)
            {
                int i = Array.IndexOf(l.Pattern[p], st.Id);
                if (i < 0 || i == l.Pattern[p].Length - 1 || l.Starts.Length <= p) continue;
                var next = l.Starts[p].Select(s => s + l.Offset[p][i]).Where(t => t >= now).Take(3).ToList();
                var dest = tr.Stops[l.Pattern[p][^1]].Name;
                UiKit.Small(_info, $"{l.Name} to {dest}: " + (next.Count == 0 ? "no more today" : string.Join(", ", next.Select(t => Millbrook.Core.GameClock.Epoch.AddSeconds(t).ToString("HH:mm")))));
            }
    }

    void TransitVehicleCard(Millbrook.Traffic.Vehicle v, TransitVehicle tv)
    {
        var c = _game.City; var l = c.Transit.Lines[tv.Line];
        UiKit.Title(_info, $"{(l.Mode == TransitMode.Tram ? "Tram" : "Bus")} {l.Name}");
        if (tv.State == VehState.Service && l.Pattern.Length > tv.Pattern)
        {
            var pat = l.Pattern[tv.Pattern];
            UiKit.Small(_info, $"To {c.Transit.Stops[pat[^1]].Name}");
            double late = c.Clock.Seconds - (tv.RunStart + l.Offset[tv.Pattern][Math.Min(tv.Index, pat.Length - 1)]);
            Box("NEXT STOP", c.Transit.Stops[pat[Math.Min(tv.Index, pat.Length - 1)]].Name,
                $"{v.Speed * 2.237f:F0} mph · {(late > 60 ? $"{late / 60:F0} min late" : late < -60 ? $"{-late / 60:F0} min early" : "on time")}");
        }
        else UiKit.Small(_info, tv.State == VehState.Deadhead ? "Not in service: going to the start of the line" : "Not in service: back to the depot");
        Meter("Passengers", tv.Riders.Count / (float)l.Capacity, $"{tv.Riders.Count}/{l.Capacity}");
    }

    void CabCard(Millbrook.Traffic.Vehicle v, Cab cab)
    {
        var c = _game.City;
        UiKit.Title(_info, cab.Kind == Millbrook.Traffic.VehicleKind.BlackCab ? "Black cab" : "Minicab");
        UiKit.Small(_info, c.Describe(c.Zones.Buildings[cab.Firm]));
        string state = cab.State switch
        {
            CabState.ToPickup => "On the way to pick up a fare", CabState.Hired => "Taking a passenger", CabState.ToRank => cab.Rank >= 0 ? $"Heading for {c.Transit.Stops[cab.Rank].Name}" : "Going back to the office",
            _ => "Waiting",
        };
        Box("RIGHT NOW", state, $"{v.Speed * 2.237f:F0} mph · takings £{cab.Takings:N0}");
    }

    public void CloseLines() => _linesPanel.Visible = false;

    public void OpenLines(int select)
    {
        _lineSel = select;
        _linesPanel.Visible = true;
        _budgetPanel.Visible = false;
        RebuildLines();
    }

    void RebuildLines()
    {
        foreach (var ch in _lines.GetChildren()) ch.QueueFree();
        var c = _game.City; var tr = c.Transit; var co = c.Council;
        var head = new HBoxContainer(); _lines.AddChild(head);
        UiKit.Title(head, "Lines and timetables");
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        UiKit.Button(head, "Close", () => _linesPanel.Visible = false, false, 0);
        var t = c.Pop.Today;
        UiKit.Small(_lines, $"Today: {tr.BoardingsToday:N0} boardings · bus {t.BusTrips:N0}, tram {t.TramTrips:N0} and train {t.TrainTrips:N0} journeys{(c.Rail.MainLineOk ? $" · {c.Rail.InToday:N0} in and {c.Rail.OutToday:N0} out by main line" : "")} · taxis {c.Taxis.JobsToday} fares ({c.Taxis.FreeCabs}/{c.Taxis.Licensed} free) · {c.Pop.Today.CarTrips:N0} car trips, {t.WalkTrips:N0} walks, {t.CycleTrips:N0} by bike");
        if (!tr.Lines.Any(l => l.Alive)) UiKit.Label(_lines, "No lines yet. Use the Transport tool (T): build stops, then click them in order to make a line. A line needs a depot (Services → Transport). Trains are in the Railway tool (Y).", 13, UiKit.Amber);
        foreach (var l in tr.Lines.Where(l => l.Alive))
        {
            var row = new HBoxContainer(); _lines.AddChild(row);
            var swatch = new ColorRect { Color = Pal.Lines[l.Color % Pal.Lines.Length], CustomMinimumSize = new Vector2(14, 14), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            row.AddChild(swatch);
            var lid = l.Id;
            UiKit.Button(row, $"{(l.Mode == TransitMode.Train ? "Train" : l.Mode == TransitMode.Tram ? "Tram" : "Bus")} {l.Name}", () => { _lineSel = _lineSel == lid ? -1 : lid; RebuildLines(); }, _lineSel == l.Id, 90);
            UiKit.Label(row, $"{tr.Stops[l.Stops[0]].Name} – {tr.Stops[l.Stops[^1]].Name}{(l.Circular ? " (circular)" : "")}", 13);
            UiKit.Label(_lines, l.Ok ? $"   {l.Allocated} {(l.Mode == TransitMode.Train ? $"trains of {l.Cars} cars" : "vehicles")} · every {l.Headway[0]:F0} min at peak · {l.BoardingsToday} boardings today ({l.BoardingsYesterday} yesterday) · {l.Punctuality:P0} on time · {l.AvgLoad:P0} full"
                                     : $"   Not running: {l.Problem}", 12, l.Ok ? UiKit.Muted : UiKit.Red);
            if (_lineSel != l.Id) continue;
            UiKit.Small(_lines, "   Stops: " + string.Join(" → ", l.Stops.Select(i => tr.Stops[i].Name)));
            UiKit.Small(_lines, $"   Round trip {l.CycleSeconds / 60:F0} min · {l.SuggestedVehicles} vehicles needed for the peak timetable · this month fares £{l.FaresMonth:N0}, costs £{l.CostMonth:N0}");
            Stepper(l.Mode == TransitMode.Train ? "Trains" : "Vehicles", l.Vehicles, v => { l.Vehicles = (int)v; tr.MarkDirty(l); }, 1, 40, 1, "");
            if (l.Mode == TransitMode.Train) Stepper("Carriages", l.Cars, v => c.SetCars(l, (int)v), 3, 8, 1, $" ({l.Capacity} passengers)");
            string[] periods = { "Peak", "Off-peak", "Evening", "Sunday" };
            for (int i = 0; i < 4; i++) { int k = i; Stepper($"{periods[i]} every", l.Headway[i], v => { l.Headway[k] = (float)v; tr.MarkDirty(l); }, 4, 60, l.Headway[k] % 2 == 0 ? 2 : 1, " min"); }
            Stepper("Fare", l.Fare, v => { l.Fare = (float)v; tr.MarkDirty(l); }, 0, 6, 0.1, "", "£");
            var opts = new HBoxContainer(); _lines.AddChild(opts);
            if (l.Mode == TransitMode.Bus) UiKit.Button(opts, l.DoubleDeckers ? "Double-deckers ✓" : "Single-deckers", () => { l.DoubleDeckers = !l.DoubleDeckers; RebuildLines(); }, l.DoubleDeckers, 0);
            UiKit.Button(opts, "Colour", () => { l.Color = (l.Color + 1) % Pal.Lines.Length; tr.MarkDirty(l); RebuildLines(); }, false, 0);
            UiKit.Button(opts, "Delete line", () => { tr.RemoveLine(lid); _lineSel = -1; RebuildLines(); }, false, 0);
        }
        UiKit.Label(_lines, "TAXIS AND PARKING", 12, UiKit.Amber);
        Stepper("Taxi licences", co.TaxiLicences, v => co.TaxiLicences = (int)v, 0, 200, 2, $" (£{co.TaxiLicenceFee:N0}/cab/month)");
        Stepper("Taxi fare cap", co.TaxiFareCap * 100, v => co.TaxiFareCap = v / 100, 60, 160, 10, "% of the standard tariff");
        Stepper("Car park charge", co.ParkingCharge, v => co.ParkingCharge = v, 0, 8, 0.5, " per visit", "£");
        UiKit.Small(_lines, $"Council car parks: {c.Parking.TotalUsedInCarParks} cars now · {c.Parking.OnStreetToday:N0} drivers circled for a space today");
    }

    void Stepper(string name, double value, Action<double> set, double min, double max, double step, string unit, string prefix = "")
    {
        var row = new HBoxContainer(); _lines.AddChild(row);
        UiKit.Label(row, "   " + name, 13).CustomMinimumSize = new Vector2(170, 0);
        UiKit.Button(row, "−", () => { set(Math.Max(min, Math.Round((value - step) * 100) / 100)); RebuildLines(); }, false, 30);
        UiKit.Label(row, $"{prefix}{(step < 1 ? value.ToString("F2") : value.ToString("F0"))}{unit}", 13, UiKit.Amber).CustomMinimumSize = new Vector2(120, 0);
        UiKit.Button(row, "+", () => { set(Math.Min(max, Math.Round((value + step) * 100) / 100)); RebuildLines(); }, false, 30);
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
        if (info.Category is ServiceCategory.Welfare or ServiceCategory.Justice) SocietyCard(b, info);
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
