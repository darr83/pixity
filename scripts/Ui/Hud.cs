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
    Label _date, _sky, _town, _townSmall, _pop, _funds, _fundsSmall, _jobs, _happy, _cursor, _toast, _hint;
    ProgressBar _townBar;
    readonly ProgressBar[] _wants = new ProgressBar[4];
    readonly Label[] _wantLabels = new Label[4];
    static readonly string[] WantNames = { "Homes", "Shops", "Offices", "Industry" };
    static readonly Color[] WantColours = { UiKit.Mint, UiKit.Blue, new("b79cff"), UiKit.Amber };
    Control _wantsBox, _playUi;
    Button _undoBtn, _pauseBtn;
    VBoxContainer _options, _info, _rail, _budget, _overlayBox;
    ScrollContainer _infoScroll;
    PanelContainer _infoPanel, _budgetPanel, _linesPanel, _toastPanel, _hintPanel, _optPanel;
    VBoxContainer _lines;
    int _lineSel = -1;
    double _statsTimer, _linesTimer;
    public bool LinesOpen => _linesPanel.Visible;
    int _newsSeen;
    City _newsCity;
    HBoxContainer _speeds;
    double _toastTime, _infoTimer;
    bool _layersOpen;
    /// <summary>How much bigger the interface is drawn than its design size.</summary>
    public float UiScale = 1;

    public const int TopHeight = 58, Edge = 12;

    public void Setup(Main game)
    {
        _game = game;
        Theme = UiKit.MakeTheme();
        SetAnchorsPreset(LayoutPreset.TopLeft);
        MouseFilter = MouseFilterEnum.Ignore;

        // everything used while playing sits in one layer, so the menus can put it away
        _playUi = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _playUi.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_playUi);
        TopBar();

        // tool rail
        var railPanel = new PanelContainer { Position = new Vector2(Edge, TopHeight + Edge) };
        var rs = UiKit.Box(UiKit.Bg, new Color(UiKit.Border, 0.7f)); rs.SetContentMarginAll(6);
        railPanel.AddThemeStyleboxOverride("panel", rs);
        _playUi.AddChild(railPanel);
        _rail = new VBoxContainer(); _rail.AddThemeConstantOverride("separation", 3); railPanel.AddChild(_rail);
        RebuildRail();

        // options for the tool in hand
        _optPanel = new PanelContainer { GrowVertical = GrowDirection.Begin };
        _optPanel.AnchorTop = 1; _optPanel.AnchorBottom = 1; _optPanel.OffsetBottom = -Edge; _optPanel.OffsetLeft = 104; _optPanel.OffsetTop = -Edge;
        _playUi.AddChild(_optPanel);
        _options = new VBoxContainer { CustomMinimumSize = new Vector2(330, 0) }; _options.AddThemeConstantOverride("separation", 8);
        _optPanel.AddChild(_options);

        // inspector
        _infoPanel = new PanelContainer { Visible = false };
        _infoPanel.AnchorLeft = 1; _infoPanel.AnchorRight = 1; _infoPanel.OffsetLeft = -346; _infoPanel.OffsetRight = -Edge; _infoPanel.OffsetTop = TopHeight + Edge;
        _playUi.AddChild(_infoPanel);
        _info = new VBoxContainer { CustomMinimumSize = new Vector2(310, 0) }; _info.AddThemeConstantOverride("separation", 6);
        _infoScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(318, 0) };
        _infoPanel.AddChild(_infoScroll); _infoScroll.AddChild(_info);

        (_budgetPanel, _budget) = BigPanel(680);
        (_linesPanel, _lines) = BigPanel(640);

        // map layers, bottom right
        var ov = new PanelContainer { GrowVertical = GrowDirection.Begin, GrowHorizontal = GrowDirection.Begin };
        ov.AnchorLeft = 1; ov.AnchorRight = 1; ov.AnchorTop = 1; ov.AnchorBottom = 1;
        ov.OffsetLeft = -Edge; ov.OffsetRight = -Edge; ov.OffsetBottom = -Edge; ov.OffsetTop = -Edge;
        var os = UiKit.Box(UiKit.Bg, new Color(UiKit.Border, 0.7f)); os.SetContentMarginAll(8); ov.AddThemeStyleboxOverride("panel", os);
        _playUi.AddChild(ov);
        _overlayBox = new VBoxContainer(); ov.AddChild(_overlayBox);
        RebuildOverlays();

        // what the tool in hand does, bottom centre
        _hintPanel = Pill(new Color("0e1621cc"));
        _hintPanel.AnchorLeft = 0.57f; _hintPanel.AnchorRight = 0.57f; _hintPanel.AnchorTop = 1; _hintPanel.AnchorBottom = 1;
        _hintPanel.OffsetTop = -Edge; _hintPanel.OffsetBottom = -Edge; _hintPanel.GrowHorizontal = GrowDirection.Both; _hintPanel.GrowVertical = GrowDirection.Begin;
        _playUi.AddChild(_hintPanel);
        _hint = UiKit.Label(_hintPanel, "", 13, UiKit.Muted);

        // messages and the Gazette's headlines, under the top bar
        _toastPanel = Pill(new Color("0e1621ee"));
        _toastPanel.AnchorLeft = 0.5f; _toastPanel.AnchorRight = 0.5f; _toastPanel.OffsetTop = TopHeight + Edge; _toastPanel.GrowHorizontal = GrowDirection.Both;
        AddChild(_toastPanel);
        var tr = new HBoxContainer(); _toastPanel.AddChild(tr); tr.AddThemeConstantOverride("separation", 9);
        UiKit.Icon(tr, "info", 16, UiKit.Amber);
        _toast = UiKit.Label(tr, "", 14);
        _toastPanel.Visible = false;

        _cursor = new Label { Visible = false, MouseFilter = MouseFilterEnum.Ignore };
        _cursor.AddThemeFontSizeOverride("font_size", 13);
        _cursor.AddThemeColorOverride("font_color", UiKit.Text);
        var cs = UiKit.Box(new Color("0b111aee"), UiKit.Mint, 0, 1); cs.ContentMarginTop = 4; cs.ContentMarginBottom = 4; cs.ContentMarginLeft = 9; cs.ContentMarginRight = 9;
        _cursor.AddThemeStyleboxOverride("normal", cs);
        _playUi.AddChild(_cursor);
        SetupLife();
        SetupMenus();
        RefreshOptions();
    }

    static PanelContainer Pill(Color bg)
    {
        var p = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        var s = UiKit.Box(bg, UiKit.Border, 0, 0); s.SetCornerRadiusAll(15); s.ContentMarginTop = 6; s.ContentMarginBottom = 6; s.ContentMarginLeft = 14; s.ContentMarginRight = 14;
        p.AddThemeStyleboxOverride("panel", s);
        return p;
    }

    /// <summary>A large scrolling panel in the middle of the screen (council, lines, town life).</summary>
    (PanelContainer, VBoxContainer) BigPanel(int width)
    {
        var panel = new PanelContainer { Visible = false };
        panel.AnchorLeft = 0.5f; panel.AnchorRight = 0.5f; panel.OffsetLeft = -width / 2 - 12; panel.OffsetRight = width / 2 + 12; panel.OffsetTop = TopHeight + Edge + 36;   // leaves room for the news line above it
        _playUi.AddChild(panel);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(width, 660), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        panel.AddChild(scroll);
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(width - 20, 0) }; box.AddThemeConstantOverride("separation", 7);
        scroll.AddChild(box);
        return (panel, box);
    }

    // ---------------------------------------------------------------- top bar

    void TopBar()
    {
        var top = new PanelContainer();
        top.SetAnchorsPreset(LayoutPreset.TopWide); top.OffsetBottom = TopHeight;
        var ts = UiKit.Box(UiKit.Bg, UiKit.Border, 0, 0); ts.SetCornerRadiusAll(0); ts.ContentMarginTop = 6; ts.ContentMarginBottom = 6; ts.ContentMarginLeft = 16;
        ts.ShadowColor = new Color(0, 0, 0, 0.3f); ts.ShadowSize = 8;
        top.AddThemeStyleboxOverride("panel", ts);
        _playUi.AddChild(top);
        var bar = new HBoxContainer(); bar.AddThemeConstantOverride("separation", 20);
        top.AddChild(bar);

        VBoxContainer Stack(int width = 0)
        {
            var v = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0), SizeFlagsVertical = SizeFlags.ShrinkCenter }; v.AddThemeConstantOverride("separation", 2);
            bar.AddChild(v); return v;
        }

        var name = Stack(200);
        _town = UiKit.Label(name, "Millbrook", 17); _town.AddThemeFontOverride("font", UiKit.Bold);
        _townBar = UiKit.Bar(name, 0, UiKit.Mint, 200, 4);
        _townSmall = UiKit.Label(name, "", 11, UiKit.Muted);
        name.MouseFilter = MouseFilterEnum.Pass;

        var when = Stack(158);
        _date = UiKit.Label(when, "", 15);
        _sky = UiKit.Label(when, "", 12, UiKit.Muted);

        _speeds = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter }; _speeds.AddThemeConstantOverride("separation", 3); bar.AddChild(_speeds);
        RebuildSpeeds();
        UiKit.Spring(bar);

        (_funds, _fundsSmall) = Stat(bar, "funds", "The council's money, and what a month at today's rates adds or takes away. Click for the budget.", 126, () => OpenCouncil(0));
        (_pop, _) = Stat(bar, "people", "People living here", 76, null, "people");
        (_jobs, _) = Stat(bar, "jobs", "People in work, and jobs in the town. Click for the economy.", 104, () => OpenCouncil(1), "in work / jobs");
        (_happy, _) = Stat(bar, "happy", "How happy residents are. Click to see what the advisers say.", 62, () => ToggleLife(0), "happiness");

        // what the town wants: four bars, each with its reason
        var want = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter }; want.AddThemeConstantOverride("separation", 7); bar.AddChild(want);
        _wantsBox = want;
        for (int i = 0; i < 4; i++)
        {
            var v = new VBoxContainer { MouseFilter = MouseFilterEnum.Pass }; v.AddThemeConstantOverride("separation", 1); want.AddChild(v);
            var b = new ProgressBar { FillMode = (int)ProgressBar.FillModeEnum.BottomToTop, MinValue = 0, MaxValue = 1, Step = 0.01, ShowPercentage = false, CustomMinimumSize = new Vector2(13, 28), SizeFlagsHorizontal = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Pass };
            var bg = new StyleBoxFlat { BgColor = new Color("2a3a50") }; bg.SetCornerRadiusAll(3); var fg = new StyleBoxFlat { BgColor = WantColours[i] }; fg.SetCornerRadiusAll(3);
            b.AddThemeStyleboxOverride("background", bg); b.AddThemeStyleboxOverride("fill", fg);
            v.AddChild(b); _wants[i] = b;
            var l = UiKit.Label(v, WantNames[i][..1], 11, WantColours[i]); l.HorizontalAlignment = HorizontalAlignment.Center; _wantLabels[i] = l;
        }

        var keys = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter }; keys.AddThemeConstantOverride("separation", 4); bar.AddChild(keys);
        _undoBtn = UiKit.IconButton(keys, "undo", "", "Undo the last thing you built (Ctrl+Z)", () => _game.UndoBuild());
        _lifeBtn = UiKit.IconButton(keys, "life", "", "Town life: advisers, events, football, visitors and the Gazette (G)", () => ToggleLife(-1));
        UiKit.IconButton(keys, "lines", "", "Bus, tram and train lines (L)", () => { if (_linesPanel.Visible) _linesPanel.Visible = false; else OpenLines(-1); });
        UiKit.IconButton(keys, "council", "", "The council: budget, economy, housing, welfare, justice and policies (M)", ToggleBudget);
        UiKit.IconButton(keys, "menu", "", "Menu: save, load, settings (Esc)", () => OpenMenu(false));
    }

    (Label big, Label small) Stat(Control parent, string icon, string tip, int width, Action click, string small = "")
    {
        var row = new HBoxContainer { TooltipText = tip, MouseFilter = MouseFilterEnum.Stop, SizeFlagsVertical = SizeFlags.ShrinkCenter }; row.AddThemeConstantOverride("separation", 8);
        parent.AddChild(row);
        UiKit.Icon(row, icon, 20, UiKit.Muted);
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(width, 0), MouseFilter = MouseFilterEnum.Ignore }; v.AddThemeConstantOverride("separation", 0); row.AddChild(v);
        var a = UiKit.Label(v, "", 16); var b = UiKit.Label(v, small, 11, UiKit.Muted);
        if (click != null)
        {
            row.MouseDefaultCursorShape = CursorShape.PointingHand;
            row.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) click(); };
        }
        return (a, b);
    }

    public void RebuildOverlays()
    {
        foreach (var c in _overlayBox.GetChildren()) { _overlayBox.RemoveChild(c); c.QueueFree(); }
        var cur = DataOverlay.Modes.First(x => x.mode == _game.Data.Mode);
        if (_layersOpen)
        {
            UiKit.Heading(_overlayBox, "Map layers");
            var grid = new GridContainer { Columns = 3 }; grid.AddThemeConstantOverride("h_separation", 5); grid.AddThemeConstantOverride("v_separation", 5); _overlayBox.AddChild(grid);
            foreach (var (mode, name, _) in DataOverlay.Modes)
            {
                var m = mode;
                UiKit.Button(grid, name, () => { _game.Data.Mode = m; RebuildOverlays(); }, _game.Data.Mode == m, 104);
            }
        }
        if (cur.legend != "")
        {
            var l = UiKit.Small(_overlayBox, cur.legend);
            l.AutowrapMode = TextServer.AutowrapMode.WordSmart; l.CustomMinimumSize = new Vector2(320, 0);
        }
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End }; _overlayBox.AddChild(row);
        if (_game.Data.Mode != OverlayMode.None) UiKit.IconButton(row, "close", "Turn off", "Back to the normal view", () => { _game.Data.Mode = OverlayMode.None; RebuildOverlays(); }, false, 14);
        UiKit.IconButton(row, "layers", _game.Data.Mode == OverlayMode.None ? "Map layers" : cur.name, "Colour the town by power, water, schools, land value and more", () => { _layersOpen = !_layersOpen; RebuildOverlays(); }, _layersOpen, 16);
    }

    public void ToggleBudget()
    {
        _budgetPanel.Visible = !_budgetPanel.Visible;
        if (_budgetPanel.Visible) { _game.City.Tutorial.CouncilOpened = true; _lifePanel.Visible = false; _linesPanel.Visible = false; RebuildBudget(); }
    }

    /// <summary>Puts away whichever large panel is open. False if none was.</summary>
    public bool ClosePanels()
    {
        bool any = _budgetPanel.Visible || _linesPanel.Visible || _lifePanel.Visible || _milestonePanel.Visible;
        _budgetPanel.Visible = _linesPanel.Visible = _lifePanel.Visible = _milestonePanel.Visible = false;
        return any;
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
        UiKit.Label(_budget, co.History.Count > 0 ? "LAST MONTH" : "THIS MONTH SO FAR (the month's accounts are drawn up on the last day)", 12, UiKit.Amber);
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
        foreach (var c in _speeds.GetChildren()) { _speeds.RemoveChild(c); c.QueueFree(); }
        _pauseBtn = UiKit.IconButton(_speeds, "pause", "", "Pause (Space)", () => { _game.Speed = 0; RebuildSpeeds(); }, _game.Speed == 0, 15, 32);
        if (_game.Speed == 0) UiKit.MakeActive(_pauseBtn, UiKit.Amber);
        string[] tips = { "", "10 seconds a second: watch the streets", "A minute a second", "4 minutes a second: a day in 6 minutes", "16 minutes a second: a day in a minute and a half" };
        for (int i = 1; i < Main.SpeedFactor.Length; i++)
        {
            int s = i;
            var b = UiKit.Button(_speeds, i.ToString(), () => { _game.Speed = s; RebuildSpeeds(); }, _game.Speed == i, 30);
            b.TooltipText = $"{tips[i]} ({i})";
        }
        UiKit.IconButton(_speeds, "skip", "", "Skip ahead: a night, a week or a month in a few seconds", OpenSkip, false, 15, 32);
    }

    static readonly Dictionary<string, string> ToolIcons = new()
    {
        ["Inspect"] = "inspect", ["Roads"] = "roads", ["Roundabout"] = "roundabout", ["Zoning"] = "zoning", ["Services"] = "services", ["Bulldoze"] = "bulldoze",
        ["Transport"] = "transport", ["Junctions"] = "junctions", ["Railway"] = "railway",
    };
    static readonly Dictionary<string, string> ToolKeys = new()
    {
        ["Inspect"] = "I", ["Roads"] = "R", ["Roundabout"] = "O", ["Zoning"] = "Z", ["Services"] = "V", ["Bulldoze"] = "B", ["Transport"] = "T", ["Junctions"] = "J", ["Railway"] = "Y",
    };

    public void RebuildRail()
    {
        foreach (var c in _rail.GetChildren()) { _rail.RemoveChild(c); c.QueueFree(); }
        foreach (var t in _game.ToolList)
        {
            var tool = t;
            bool on = _game.CurrentTool == tool;
            var b = UiKit.IconButton(_rail, ToolIcons.GetValueOrDefault(tool.Name, "info"), tool.Name, $"{tool.Name} ({ToolKeys.GetValueOrDefault(tool.Name, "")})", () => _game.SetTool(tool), on, 22, 72);
            b.CustomMinimumSize = new Vector2(72, 54);
            b.IconAlignment = HorizontalAlignment.Center; b.VerticalIconAlignment = VerticalAlignment.Top; b.AddThemeFontSizeOverride("font_size", 11);
            b.AddThemeConstantOverride("h_separation", 0);
            if (on) continue;
            var flat = UiKit.Box(new Color(0, 0, 0, 0), UiKit.Border, 0, 0); flat.SetContentMarginAll(5);
            b.AddThemeStyleboxOverride("normal", flat);
        }
    }

    public void RefreshOptions()
    {
        foreach (var c in _options.GetChildren()) { _options.RemoveChild(c); c.QueueFree(); }
        _game.CurrentTool?.BuildOptions(_options);
        // let the panel shrink again when the new tool has fewer options
        _optPanel.OffsetTop = _optPanel.OffsetBottom; _optPanel.ResetSize();
        RebuildRail();
    }

    public void Toast(string msg)
    {
        if (string.IsNullOrEmpty(msg)) return;
        _toast.Text = msg;
        _toastPanel.Visible = true; _toastPanel.OffsetLeft = _toastPanel.OffsetRight = 0;
        _toastTime = 3 + msg.Length * 0.05;
    }

    string _cursorText;
    public void SetCursorText(string t) => _cursorText = t;

    public void UpdateHud(double delta)
    {
        var vs = GetViewport().GetVisibleRect().Size / UiScale;
        if (Size != vs) { Position = Vector2.Zero; Size = vs; }
        var c = _game.City;
        _date.Text = c.Clock.Format();
        _sky.Text = $"{Millbrook.Leisure.Weather.Name(c.Weather.Season)}, {c.Weather.Describe()}";
        _statsTimer -= delta;
        if (_statsTimer <= 0)
        {
            _statsTimer = 0.5;
            int people = c.Pop.Count, jobs = 0;
            foreach (var b in c.Zones.Buildings) if (b.Alive && b.State == BuildState.Built) jobs += b.Jobs;
            _pop.Text = people.ToString("N0");
            _jobs.Text = $"{c.Pop.Employed:N0} / {jobs:N0}";
            _happy.Text = people == 0 ? "–" : $"{c.Life.AvgHappiness:F0}%";
            _happy.AddThemeColorOverride("font_color", people == 0 ? UiKit.Muted : c.Life.AvgHappiness >= 60 ? UiKit.Mint : c.Life.AvgHappiness >= 45 ? UiKit.Amber : UiKit.Red);
            c.RefreshForecast();
            double f = c.MonthlyForecast;
            _fundsSmall.Text = $"{(f < 0 ? "−" : "+")}£{Short(Math.Abs(f))} a month";
            _fundsSmall.AddThemeColorOverride("font_color", f < 0 ? UiKit.Red : UiKit.Mint);
            UpdateTown(c, people);
            var w = c.Wants;
            double[] v = { w.Homes, w.Shops, w.Offices, w.Industry }; string[] why = { w.HomesWhy, w.ShopsWhy, w.OfficesWhy, w.IndustryWhy };
            for (int i = 0; i < 4; i++)
            {
                _wants[i].Value = Math.Max(0.04, v[i]);
                var tip = $"{WantNames[i]}: {(v[i] > 0.66 ? "badly needed" : v[i] > 0.33 ? "wanted" : v[i] > 0.05 ? "a few would do" : "none needed")}" + (string.IsNullOrEmpty(why[i]) ? "" : "\n" + why[i]);
                _wants[i].TooltipText = tip; ((Control)_wants[i].GetParent()).TooltipText = tip;
            }
            _undoBtn.Disabled = !c.CanUndo;
            _undoBtn.TooltipText = c.CanUndo ? $"Undo: {c.UndoText} (Ctrl+Z)" : "Nothing to undo (Ctrl+Z)";
        }
        _councilTimer -= delta;
        if (_budgetPanel.Visible && _councilTimer <= 0 && CouncilTab is 1 or 2 or 3) { _councilTimer = 5; RebuildBudget(); }
        _linesTimer -= delta;
        if (_linesPanel.Visible && _linesTimer <= 0) { _linesTimer = 2; RebuildLines(); }
        _funds.Text = $"£{c.Council.Funds:N0}";
        _funds.AddThemeColorOverride("font_color", c.Council.Funds < 0 ? UiKit.Red : UiKit.Text);
        // the Gazette prints the latest town news
        if (_newsCity != c) { _newsCity = c; _newsSeen = c.NewsLog.Count; }
        if (c.NewsLog.Count != _newsSeen)
        {
            if (c.NewsLog.Count > _newsSeen && !_game.Skipping) Toast(c.NewsLog[^1].text);
            _newsSeen = c.NewsLog.Count;
        }
        if (_toastTime > 0)
        {
            _toastTime -= delta;
            _toastPanel.Modulate = new Color(1, 1, 1, Mathf.Clamp((float)_toastTime * 2, 0, 1));
            if (_toastTime <= 0) _toastPanel.Visible = false;
        }
        var hint = _game.CurrentTool?.Hint ?? "";
        if (_hint.Text != hint) { _hint.Text = hint; _hintPanel.ResetSize(); _hintPanel.OffsetLeft = _hintPanel.OffsetRight = 0; }
        _hintPanel.Visible = hint != "" && !MenuOpen;

        if (_cursorText != null && !MenuOpen)
        {
            _cursor.Visible = true; _cursor.Text = _cursorText; _cursor.ResetSize();
            _cursor.Position = (GetViewport().GetMousePosition() / UiScale + new Vector2(18, 14)).Min(Size - _cursor.Size - new Vector2(4, 4));
        }
        else _cursor.Visible = false;
        _cursorText = null;
        UpdateMenus(delta);

        UpdateLife(delta);
        // the inspector is as tall as what it says, up to the map layers button; past that it scrolls
        float tall = Mathf.Min(_info.GetCombinedMinimumSize().Y, Size.Y - TopHeight - 2 * Edge - 96);
        if (Mathf.Abs(_infoScroll.CustomMinimumSize.Y - tall) > 0.5f) { _infoScroll.CustomMinimumSize = new Vector2(318, tall); _infoPanel.ResetSize(); }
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

    static string Short(double v) => v >= 9_950_000 ? $"{v / 1e6:F0}m" : v >= 999_500 ? $"{v / 1e6:F1}m" : v >= 9_950 ? $"{v / 1e3:F0}k" : v >= 1000 ? $"{v / 1e3:F1}k" : $"{v:F0}";

    void UpdateTown(City c, int people)
    {
        var m = c.Milestones;
        _townSmall.Text = m.TitleFor(people) + (m.Next is { } n && m.Active ? $" · {n.Title.ToLower()} at {n.People:N0}" : "");
        float from = m.Reached > 0 && m.Active ? Millbrook.Leisure.Milestones.All[m.Reached - 1].People : 0;
        _townBar.Visible = m.Active && m.Next != null;
        if (_townBar.Visible) _townBar.Value = Mathf.Clamp((people - from) / (m.Next.People - from), 0, 1);
        ((Control)_townBar.GetParent()).TooltipText = m.Active && m.Next is { } x ? $"At {x.People:N0} people Millbrook becomes a {x.Title.ToLower()} and gets a growth grant of £{x.Grant / 1e6:0.#}m." : "";
    }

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
            if (b.State != BuildState.Built)
            {
                UiKit.Title(_info, c.Describe(b));
                UiKit.Small(_info, $"{StyleInfo.Get(b.Style).Name} plot{(b.Homes > 0 ? $" · {b.Homes} home{(b.Homes == 1 ? "" : "s")} · {b.Tenure.ToString().ToLower()}" : $" · {b.Jobs} jobs")}");
                if (b.State == BuildState.Building) Meter("Building", b.Progress, $"{b.Progress * 100:F0}%");
                else UiKit.Label(_info, c.WaitingFor(b), 13, UiKit.Amber);
                return;
            }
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
            p.Retired ? "Retired" : p.Age < 4 ? "Too young for school" : p.Age < 16 ? "Child (no school place)" : $"Looking for work for {p.DaysUnemployed} days ({Why(p.LostJob)})";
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
                    case ServiceType.GasPowerStation or ServiceType.WindTurbine or ServiceType.Substation or ServiceType.GridConnection or ServiceType.SolarFarm:
                        Meter("Grid load", (float)(u.PowerDemandKw / Math.Max(1, u.PowerSupplyKw)), $"{u.PowerDemandKw / 1000:F1} of {u.PowerSupplyKw / 1000:F1} MW");
                        if (b.Service == ServiceType.WindTurbine) UiKit.Small(_info, $"Wind {u.Wind * 100:F0}% · makes up to {info.Capacity / 1000.0:F1} MW");
                        if (b.Service == ServiceType.SolarFarm) UiKit.Small(_info, $"Sun {u.Sun * 100:F0}% · makes up to {info.Capacity / 1000.0:F1} MW");
                        if (b.Service == ServiceType.GridConnection) UiKit.Small(_info, $"Brings in up to {info.Capacity / 1000.0:F1} MW from the national grid");
                        if (u.Unpowered > 0) UiKit.Label(_info, $"{u.Unpowered} buildings without power", 13, UiKit.Red);
                        break;
                    case ServiceType.WasteDepot:
                        UiKit.Label(_info, $"Lorries out {st.UnitsOut} / {info.Units}", 13);
                        UiKit.Small(_info, $"{u.BinRounds:N0} rounds · {u.BagsCollected:N0} bags collected");
                        break;
                    case ServiceType.SewageWorks or ServiceType.SmallSewage:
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
