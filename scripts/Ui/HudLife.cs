using Godot;
using Millbrook;
using Millbrook.Leisure;
using Millbrook.Services;
using MillbrookGame.Render;

namespace MillbrookGame.Ui;

/// <summary>
/// Phase 6 screens: the "Town life" panel (advisers, events calendar, the football club, visitors and the
/// Gazette), the weather in the top bar, and the tutorial card.
/// </summary>
public partial class Hud
{
    PanelContainer _lifePanel, _tutorPanel;
    VBoxContainer _life, _tutor;
    Label _weather;
    Button _lifeBtn;
    public int LifeTab;
    int _evType = (int)EventType.MusicFestival, _evVenue = -1, _evDays = 14;
    byte _evSize = 1;
    bool _evStewards = true, _evPolice;
    int _gazetteShown = -1;
    double _lifeTimer, _tutorTimer;
    int _tutorStep = -2;
    static readonly string[] LifeTabs = { "Advisers", "Events", "Football", "Visitors", "Gazette" };

    void SetupLife(HBoxContainer bar, Control dateNeighbour)
    {
        _weather = UiKit.Label(bar, "", 14, UiKit.Blue);
        bar.MoveChild(_weather, dateNeighbour.GetIndex() + 1);
        _lifeBtn = UiKit.Button(bar, "Town life", () => ToggleLife(-1), false, 0);
        bar.MoveChild(_lifeBtn, bar.GetChildCount() - 5);

        _lifePanel = new PanelContainer { Visible = false };
        _lifePanel.AnchorLeft = 0.5f; _lifePanel.AnchorRight = 0.5f; _lifePanel.OffsetLeft = -340; _lifePanel.OffsetRight = 340; _lifePanel.OffsetTop = 72;
        AddChild(_lifePanel);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(680, 640), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _lifePanel.AddChild(scroll);
        _life = new VBoxContainer { CustomMinimumSize = new Vector2(660, 0) }; _life.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(_life);

        // the tutorial card sits under the top bar, right of the tool rail
        _tutorPanel = new PanelContainer { Visible = false, Position = new Vector2(150, 72) };
        _tutorPanel.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.Bg, UiKit.Mint, 4, 2));
        AddChild(_tutorPanel);
        _tutor = new VBoxContainer { CustomMinimumSize = new Vector2(360, 0) }; _tutor.AddThemeConstantOverride("separation", 6);
        _tutorPanel.AddChild(_tutor);
    }

    public bool LifeOpen => _lifePanel.Visible;

    public void ToggleLife(int tab)
    {
        if (tab >= 0) { LifeTab = tab; _lifePanel.Visible = true; }
        else _lifePanel.Visible = !_lifePanel.Visible;
        if (_lifePanel.Visible) { _budgetPanel.Visible = false; _linesPanel.Visible = false; RebuildLife(); }
    }

    void UpdateLife(double delta)
    {
        var c = _game.City;
        _weather.Text = $"{Weather.Name(c.Weather.Season)} · {c.Weather.Describe()}";
        int urgent = c.Advisers.Current.Count(a => a.Severity >= 3), all = c.Advisers.Current.Count;
        _lifeBtn.Text = all == 0 ? "Town life" : urgent > 0 ? $"Town life ({urgent}!)" : $"Town life ({all})";
        _lifeTimer -= delta;
        if (_lifePanel.Visible && _lifeTimer <= 0) { _lifeTimer = 2; if (LifeTab != 1) RebuildLife(); }
        if (_lifePanel.Visible) Wrap(_life, 650);
        _tutorTimer -= delta;
        if (_tutorTimer <= 0)
        {
            _tutorTimer = 0.5;
            var t = c.Tutorial;
            if (t.Active) t.Check(c);
            int key = t.Active ? t.Step : -1;
            if (key != _tutorStep) { _tutorStep = key; RebuildTutor(); }
        }
        if (_tutorPanel.Visible) Wrap(_tutor, 350);
    }

    // ---------------------------------------------------------------- tutorial

    void RebuildTutor()
    {
        foreach (var ch in _tutor.GetChildren()) ch.QueueFree();
        var c = _game.City; var t = c.Tutorial;
        _tutorPanel.Visible = t.Active;
        if (!t.Active) return;
        var s = t.Current;
        var head = new HBoxContainer(); _tutor.AddChild(head);
        UiKit.Label(head, $"TUTORIAL {t.Step + 1}/{Tutorial.Steps.Length}", 12, UiKit.Mint);
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        UiKit.Button(head, "Skip tutorial", () => { t.Skip(); _tutorStep = -2; }, false, 0);
        UiKit.Title(_tutor, s.Title);
        UiKit.Label(_tutor, s.Text, 13);
        var row = new HBoxContainer(); _tutor.AddChild(row);
        if (!string.IsNullOrEmpty(s.Tool))
        {
            var tool = _game.ToolList.FirstOrDefault(x => x.Name == s.Tool);
            if (tool != null) UiKit.Button(row, $"Open {s.Tool}", () => _game.SetTool(tool), false, 0);
        }
        if (s.Done == null) UiKit.Button(row, t.Step == Tutorial.Steps.Length - 1 ? "Finish" : "Next", () => { t.Next(); _tutorStep = -2; }, true, 0);
        else UiKit.Small(_tutor, "This step finishes by itself when you've done it.");
    }

    // ---------------------------------------------------------------- the panel

    void RebuildLife()
    {
        foreach (var ch in _life.GetChildren()) ch.QueueFree();
        var head = new HBoxContainer(); _life.AddChild(head);
        UiKit.Title(head, "Town life");
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        UiKit.Button(head, "Close", () => _lifePanel.Visible = false, false, 0);
        var tabs = new HBoxContainer(); _life.AddChild(tabs);
        for (int i = 0; i < LifeTabs.Length; i++) { int k = i; UiKit.Button(tabs, LifeTabs[i], () => { LifeTab = k; RebuildLife(); }, LifeTab == i, 0); }
        switch (LifeTab)
        {
            case 0: AdvisersPage(); break;
            case 1: EventsPage(); break;
            case 2: FootballPage(); break;
            case 3: VisitorsPage(); break;
            default: GazettePage(); break;
        }
    }

    void AdvisersPage()
    {
        var c = _game.City;
        var list = c.Advisers.Current.OrderByDescending(a => a.Severity).ThenBy(a => a.Since).ToList();
        if (list.Count == 0) { UiKit.Label(_life, "Your advisers have nothing to worry about. Everything's ticking along.", 14, UiKit.Mint); return; }
        UiKit.Small(_life, "Your officers check the town every morning. The most urgent are at the top.");
        foreach (var a in list)
        {
            var box = new PanelContainer(); _life.AddChild(box);
            var col = a.Severity >= 3 ? UiKit.Red : a.Severity == 2 ? UiKit.Amber : UiKit.Blue;
            box.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.BgDark, col, 0, 2));
            var v = new VBoxContainer(); box.AddChild(v);
            var top = new HBoxContainer(); v.AddChild(top);
            UiKit.Label(top, Advisers.Name(a.Kind).ToUpper(), 12, col);
            UiKit.Small(top, a.Severity >= 3 ? " · urgent" : a.Severity == 2 ? " · warning" : " · note");
            top.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            if (a.At is { } at) UiKit.Button(top, "Show", () => _game.Cam.Target = new Vector3(at.X, c.Terrain.HeightAt(at), at.Y), false, 0);
            UiKit.Label(v, a.Text, 14);
            if (!string.IsNullOrEmpty(a.Fix)) UiKit.Label(v, "→ " + a.Fix, 13, UiKit.Muted);
        }
    }

    void EventsPage()
    {
        var c = _game.City; var ev = c.Events;
        UiKit.Label(_life, "COMING UP", 12, UiKit.Amber);
        var up = ev.Upcoming.Take(12).ToList();
        if (up.Count == 0) UiKit.Small(_life, "Nothing planned. Build a park or a market square and the town will start holding events.");
        foreach (var e in up)
        {
            var row = new HBoxContainer(); _life.AddChild(row);
            var date = Millbrook.Core.GameClock.Epoch.AddDays(e.Day);
            UiKit.Label(row, $"{date:ddd d MMM}", 13, UiKit.Amber).CustomMinimumSize = new Vector2(90, 0);
            UiKit.Label(row, $"{e.Name} · {ev.VenueName(e.Venue)}" + (e.State == EventState.On ? " · ON NOW" : $" · about {e.Expected:N0} expected"), 13);
            row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            int id = e.Id;
            if (e.State == EventState.Planned) UiKit.Button(row, "Cancel", () => { ev.Cancel(id); RebuildLife(); }, false, 0);
        }

        UiKit.Label(_life, "PLAN AN EVENT", 12, UiKit.Amber);
        var types = new HFlowContainer(); _life.AddChild(types);
        foreach (var info in EventInfo.All.Where(i => !i.Automatic || i.Type is EventType.SummerFair or EventType.BonfireNight))
        {
            int t = (int)info.Type;
            UiKit.Button(types, info.Name, () => { _evType = t; _evVenue = -1; RebuildLife(); }, _evType == t, 0);
        }
        var sel = EventInfo.Get((EventType)_evType);
        UiKit.Small(_life, sel.Blurb);
        var venues = ev.VenuesFor(sel.Type);
        if (venues.Count == 0) { UiKit.Label(_life, $"Needs a {string.Join(" or ", sel.Venues.Select(v => ServiceInfo.Get(v).Name.ToLower()))} first.", 13, UiKit.Red); }
        else
        {
            if (!venues.Any(v => v.Id == _evVenue)) _evVenue = venues[0].Id;
            var vrow = new HFlowContainer(); _life.AddChild(vrow);
            UiKit.Label(vrow, "Where:", 13);
            foreach (var v in venues) { int id = v.Id; UiKit.Button(vrow, ev.VenueName(id), () => { _evVenue = id; RebuildLife(); }, _evVenue == id, 0); }
            var orow = new HFlowContainer(); _life.AddChild(orow);
            UiKit.Label(orow, "Size:", 13);
            string[] sizes = { "Small", "Medium", "Large" };
            for (byte i = 0; i < 3; i++) { byte s = i; UiKit.Button(orow, sizes[i], () => { _evSize = s; RebuildLife(); }, _evSize == i, 0); }
            UiKit.Button(orow, _evStewards ? "Stewards ✓" : "No stewards", () => { _evStewards = !_evStewards; RebuildLife(); }, _evStewards, 0);
            UiKit.Button(orow, _evPolice ? "Police ✓" : "No police", () => { _evPolice = !_evPolice; RebuildLife(); }, _evPolice, 0);
            var drow = new HBoxContainer(); _life.AddChild(drow);
            UiKit.Label(drow, "When:", 13);
            UiKit.Button(drow, "−", () => { _evDays = Math.Max(3, _evDays - 1); RebuildLife(); }, false, 30);
            var day = c.Clock.Day + _evDays;
            UiKit.Label(drow, $"{Millbrook.Core.GameClock.Epoch.AddDays(day):ddd d MMM} (in {_evDays} days)", 13, UiKit.Amber);
            UiKit.Button(drow, "+", () => { _evDays = Math.Min(120, _evDays + 1); RebuildLife(); }, false, 30);
            UiKit.Button(drow, "+1 week", () => { _evDays = Math.Min(120, _evDays + 7); RebuildLife(); }, false, 0);
            var venue = c.Zones.Buildings[_evVenue];
            var (cost, crowd) = ev.Estimate(sel.Type, venue, _evSize, _evStewards, _evPolice);
            UiKit.Small(_life, $"About {crowd:N0} people · costs about £{cost:N0} · tickets £{sel.Ticket:F0} · visitors spend about £{sel.SpendPerHead:F0} each in town" + (sel.Outdoor ? " · outdoors, so the weather matters" : ""));
            UiKit.Button(_life, "Book it", () =>
            {
                var e = ev.Schedule(sel.Type, _evVenue, day, _evSize, _evStewards, _evPolice);
                Toast(e != null ? $"{e.Name} booked for {Millbrook.Core.GameClock.Epoch.AddDays(day):dddd d MMMM}" : ev.LastError);
                RebuildLife();
            }, true, 0);
        }

        UiKit.Label(_life, "HOW THEY WENT", 12, UiKit.Amber);
        foreach (var e in ev.Past.Take(8))
            UiKit.Label(_life, e.State == EventState.Cancelled ? $"{Millbrook.Core.GameClock.Epoch.AddDays(e.Day):d MMM} {e.Name}: cancelled" :
                $"{Millbrook.Core.GameClock.Epoch.AddDays(e.Day):d MMM} {e.Name}: {e.Attended:N0} came, rated {e.Rating:F0}/100 · £{e.Income - e.Cost:+#,0;-#,0;0}" + (e.Note.Length > 0 ? $" ({e.Note})" : ""), 13,
                e.Rating >= 70 ? UiKit.Mint : e.Rating >= 45 ? UiKit.Text : UiKit.Red);
    }

    void FootballPage()
    {
        var c = _game.City; var f = c.Football;
        if (!f.Active) { UiKit.Label(_life, $"Build a football ground (Services → Leisure) and {Football.ClubName} will start playing the next August.", 14); return; }
        UiKit.Label(_life, $"{Football.ClubName} · {f.DivisionName}", 16, UiKit.Mint);
        UiKit.Small(_life, f.InSeason ? $"Season {f.SeasonNo + 1} · {Ordinal(f.Position)} · form {(f.Form.Length == 0 ? "–" : f.Form)} · squad strength {f.Squad:F0} · town mood {f.Mood:+0.0;-0.0;0}"
                                       : $"Between seasons · next season starts {Millbrook.Core.GameClock.Epoch.AddDays(f.NextSeasonDay):d MMMM yyyy}");
        if (f.LastReport.Length > 0) UiKit.Label(_life, f.LastReport, 13);
        if (f.NextOurs is { } nx) UiKit.Label(_life, $"Next: {f.Describe(nx)}, {Millbrook.Core.GameClock.Epoch.AddDays(nx.Day):ddd d MMM}, {(int)nx.Hour}:{(int)((nx.Hour % 1) * 60):00}" + (nx.Home == f.Us ? $" · about {f.ExpectedCrowd(nx):N0} expected" : ""), 13, UiKit.Amber);

        var grow = new HBoxContainer(); _life.AddChild(grow);
        UiKit.Label(grow, $"Ground: {f.Capacity:N0} seats", 13);
        if (f.StandLevel < Football.StandCost.Length - 1)
            UiKit.Button(grow, $"Build the {Football.StandNames[f.StandLevel + 1].ToLower()} (£{Football.StandCost[f.StandLevel + 1] / 1e6:F1}m)", () => { var err = f.UpgradeStand(); Toast(err ?? "Work starts on the new stand"); RebuildLife(); }, false, 0);
        int need = Football.GroundNeeded[Math.Min(f.Division + 1, Football.GroundNeeded.Length - 1)];
        if (need > f.Capacity) UiKit.Small(_life, $"Promotion needs a ground of {need:N0}: a club that goes up without one stays down.");
        var trow = new HBoxContainer(); _life.AddChild(trow);
        UiKit.Label(trow, $"Ticket £{f.Ticket:F0}", 13);
        UiKit.Button(trow, "−", () => { f.Ticket = Math.Max(5, f.Ticket - 1); RebuildLife(); }, false, 30);
        UiKit.Button(trow, "+", () => { f.Ticket = Math.Min(40, f.Ticket + 1); RebuildLife(); }, false, 30);
        UiKit.Small(trow, $"   club cash £{f.ClubCash:N0} · biggest crowd {f.HighestCrowd:N0}");

        UiKit.Label(_life, "LEAGUE TABLE", 12, UiKit.Amber);
        var grid = new GridContainer { Columns = 6 }; grid.AddThemeConstantOverride("h_separation", 16); _life.AddChild(grid);
        foreach (var h in new[] { "", "Team", "P", "GD", "Pts", "" }) UiKit.Small(grid, h);
        int pos = 0;
        foreach (var t in f.Standings)
        {
            pos++;
            if (pos > 8 && !t.Us && pos < 22) continue;
            var col = t.Us ? UiKit.Mint : pos <= 2 ? UiKit.Blue : pos >= 22 ? UiKit.Red : UiKit.Text;
            UiKit.Label(grid, pos.ToString(), 13, col); UiKit.Label(grid, t.Name, 13, col); UiKit.Label(grid, t.P.ToString(), 13, col);
            UiKit.Label(grid, t.GD.ToString("+0;-0;0"), 13, col); UiKit.Label(grid, t.Pts.ToString(), 13, col);
            UiKit.Small(grid, pos <= 2 ? "promotion" : pos >= 22 ? "relegation" : "");
        }
        if (f.Honours.Count > 0) { UiKit.Label(_life, "HONOURS", 12, UiKit.Amber); foreach (var h in f.Honours) UiKit.Label(_life, h, 13); }
        var clubs = c.Sport.Clubs;
        if (clubs.Count > 0)
        {
            UiKit.Label(_life, "LOCAL CLUBS", 12, UiKit.Amber);
            UiKit.Small(_life, string.Join(" · ", clubs.Select(k => $"{k.Name} ({k.Members.Count})")));
        }
    }

    static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    void VisitorsPage()
    {
        var c = _game.City; var t = c.Tourism;
        UiKit.Label(_life, $"Attraction score {t.Score:F0}/100 · reviews {t.Rating:F1}★", 16, UiKit.Mint);
        UiKit.Small(_life, "What draws visitors: landmarks (museum, ground, park, market, visitor centre), the hills and the river, heritage, shops and cafés, pubs, events and reviews. Crime and pollution put them off.");
        var grid = new GridContainer { Columns = 2 }; grid.AddThemeConstantOverride("h_separation", 22); _life.AddChild(grid);
        foreach (var (k, v) in t.Parts) { UiKit.Label(grid, k, 13); UiKit.Label(grid, v.ToString("+0;-0;0"), 13, v >= 0 ? UiKit.Mint : UiKit.Red); }
        UiKit.Label(_life, "YESTERDAY", 12, UiKit.Amber);
        UiKit.Label(_life, $"{t.ArrivalsToday:N0} visitors ({t.DayTrippersToday:N0} day-trippers, {t.NewStayersToday:N0} staying over, {t.EventVisitorsToday:N0} for events) · {t.GuestsTonight:N0} guests in {t.RoomsTotal:N0} hotel rooms", 13);
        UiKit.Label(_life, "LAST MONTH", 12, UiKit.Amber);
        UiKit.Label(_life, $"{t.VisitorsLastMonth:N0} visitors · {t.NightsLastMonth:N0} nights in hotels · £{t.SpendLastMonth:N0} spent in town", 13);
        if (t.RoomsTotal == 0) UiKit.Small(_life, "No hotels yet: build one (Services → Tourism) and visitors will stay the night and spend more.");
        if (c.Policies.On(Millbrook.Economy.PolicyId.TouristTax)) UiKit.Small(_life, $"Tourist tax £{Tourism.TouristTaxPerNight:F0} a night is on.");
    }

    void GazettePage()
    {
        var c = _game.City; var g = c.Gazette;
        var eds = g.Editions;
        if (eds.Count == 0) { UiKit.Label(_life, "The Millbrook Gazette comes out every Monday morning.", 14); return; }
        if (_gazetteShown < 0 || _gazetteShown >= eds.Count) _gazetteShown = eds.Count - 1;
        var ed = eds[_gazetteShown];
        var nav = new HBoxContainer(); _life.AddChild(nav);
        UiKit.Button(nav, "◀ Older", () => { _gazetteShown = Math.Max(0, _gazetteShown - 1); RebuildLife(); }, false, 0);
        UiKit.Label(nav, $"  THE MILLBROOK GAZETTE · No. {ed.No} · {Millbrook.Core.GameClock.Epoch.AddDays(ed.Day):dddd d MMMM yyyy}  ", 13, UiKit.Amber);
        UiKit.Button(nav, "Newer ▶", () => { _gazetteShown = Math.Min(eds.Count - 1, _gazetteShown + 1); RebuildLife(); }, false, 0);
        UiKit.Label(_life, ed.Headline, 22);
        string section = null;
        foreach (var s in ed.Stories)
        {
            if (s.Section != section) { section = s.Section; UiKit.Label(_life, section.ToUpper(), 12, UiKit.Red); }
            if (s.Head != ed.Headline || s.Section != "News") UiKit.Label(_life, s.Head, 15);
            UiKit.Label(_life, s.Body, 13, UiKit.Muted);
        }
    }
}
