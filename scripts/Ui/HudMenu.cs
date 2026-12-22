using Godot;
using Millbrook.Leisure;

namespace MillbrookGame.Ui;

/// <summary>The title screen, the pause menu, saving and loading, settings, questions, the skip-ahead screen and milestone cards.</summary>
public partial class Hud
{
    enum Page { None, Title, Pause, NewGame, Save, Load, Settings, Ask, Skip }

    ColorRect _dim;
    PanelContainer _menuPanel, _milestonePanel;
    VBoxContainer _menu;
    Page _page = Page.None;
    /// <summary>Set while the title screen (rather than the pause menu) is where "Back" goes.</summary>
    bool _title;
    string _askTitle, _askText, _askYes; Action _askDo; Page _askBack;
    ProgressBar _skipBar; Label _skipText;

    public bool MenuOpen => _page != Page.None;
    public bool TitleOpen => _title && MenuOpen;

    void SetupMenus()
    {
        _milestonePanel = new PanelContainer { Visible = false, GrowHorizontal = GrowDirection.Both };
        _milestonePanel.AnchorLeft = 0.5f; _milestonePanel.AnchorRight = 0.5f; _milestonePanel.OffsetTop = 130;
        _milestonePanel.AddThemeStyleboxOverride("panel", Padded(UiKit.Box(UiKit.Bg, UiKit.Amber, 6, 1), 28, 22));
        _playUi.AddChild(_milestonePanel);

        _dim = new ColorRect { Color = new Color(0.03f, 0.05f, 0.09f, 0.55f), Visible = false, MouseFilter = MouseFilterEnum.Stop };
        _dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_dim);
        _menuPanel = new PanelContainer { Visible = false, GrowHorizontal = GrowDirection.Both, GrowVertical = GrowDirection.Both };
        _menuPanel.AddThemeStyleboxOverride("panel", Padded(UiKit.Box(UiKit.Bg, new Color(UiKit.Border, 0.8f), 6, 1), 30, 26));
        AddChild(_menuPanel);
        _menu = new VBoxContainer(); _menu.AddThemeConstantOverride("separation", 10);
        _menuPanel.AddChild(_menu);
    }

    static StyleBoxFlat Padded(StyleBoxFlat s, float x, float y)
    {
        s.ContentMarginLeft = s.ContentMarginRight = x; s.ContentMarginTop = s.ContentMarginBottom = y; s.SetCornerRadiusAll(16);
        return s;
    }

    // ---------------------------------------------------------------- opening and closing

    public void OpenMenu(bool title) { _title = title; Show(title ? Page.Title : Page.Pause); }

    public void CloseMenu() { _title = false; Show(Page.None); }

    /// <summary>Escape inside a menu: back one page, or out.</summary>
    public void MenuBack()
    {
        switch (_page)
        {
            case Page.Skip: _game.StopSkip(); break;
            case Page.Ask: Show(_askBack); break;
            case Page.Title: break;
            case Page.Pause: CloseMenu(); break;
            default: Show(_title ? Page.Title : Page.Pause); break;
        }
    }

    /// <summary>Asks before something that can't be taken back.</summary>
    public void Ask(string title, string text, string yes, Action act)
    {
        _askTitle = title; _askText = text; _askYes = yes; _askDo = act; _askBack = _page;
        Show(Page.Ask);
    }

    void Show(Page page)
    {
        _page = page;
        bool open = page != Page.None;
        _dim.Visible = open; _menuPanel.Visible = open;
        _dim.Color = new Color(0.03f, 0.05f, 0.09f, page == Page.Title ? 0.25f : 0.55f);
        _playUi.Visible = !_title || !open;
        foreach (var c in _menu.GetChildren()) { _menu.RemoveChild(c); c.QueueFree(); }
        if (!open) return;
        _menu.CustomMinimumSize = new Vector2(page switch { Page.Load or Page.Save => 620, Page.NewGame => 560, Page.Settings => 520, Page.Ask or Page.Skip => 440, _ => 320 }, 0);
        switch (page)
        {
            case Page.Title: TitlePage(); break;
            case Page.Pause: PausePage(); break;
            case Page.NewGame: NewGamePage(); break;
            case Page.Save: SavePage(); break;
            case Page.Load: LoadPage(); break;
            case Page.Settings: SettingsPage(); break;
            case Page.Ask: AskPage(); break;
            case Page.Skip: SkipPage(); break;
        }
        // the title screen sits on the left with the valley beside it; everything else is in the middle
        float at = page == Page.Title ? 0.2f : 0.5f;
        _menuPanel.AnchorLeft = _menuPanel.AnchorRight = at; _menuPanel.AnchorTop = _menuPanel.AnchorBottom = 0.5f;
        _menuPanel.OffsetLeft = _menuPanel.OffsetRight = _menuPanel.OffsetTop = _menuPanel.OffsetBottom = 0;
        _menuPanel.ResetSize();
    }

    Button MenuButton(string icon, string text, Action act, bool main = false, string tip = "")
    {
        var b = UiKit.IconButton(_menu, icon, text, tip, act, main, 20, 0);
        b.CustomMinimumSize = new Vector2(0, 44); b.Alignment = HorizontalAlignment.Left; b.AddThemeFontSizeOverride("font_size", 16); b.AddThemeConstantOverride("h_separation", 12);
        return b;
    }

    void Header(string title, bool back = true)
    {
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 12); _menu.AddChild(row);
        if (back) UiKit.IconButton(row, "back", "", "Back (Esc)", MenuBack, false, 18);
        var l = UiKit.Label(row, title, 22); l.AddThemeFontOverride("font", UiKit.Bold);
    }

    Label Paragraph(Control to, string text, int size = 14, Color? col = null)
    {
        var l = UiKit.Label(to, text, size, col ?? UiKit.Muted);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return l;
    }

    // ---------------------------------------------------------------- pages

    void TitlePage()
    {
        var name = UiKit.Label(_menu, "Millbrook", 46); name.AddThemeFontOverride("font", UiKit.Bold);
        UiKit.Label(_menu, "Build a British town, one street at a time", 14, UiKit.Muted);
        _menu.AddChild(new Control { CustomMinimumSize = new Vector2(0, 8) });
        var last = SaveSlots.All().FirstOrDefault();
        if (last != null)
        {
            var b = MenuButton("play", "Continue", () => _game.LoadSlot(last), true);
            b.TooltipText = Summary(last);
            UiKit.Label(_menu, $"{last.Name} · {Summary(last)}", 12, UiKit.Muted).AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }
        MenuButton("new", "New game", () => Show(Page.NewGame), last == null);
        if (last != null) MenuButton("load", "Load game", () => Show(Page.Load));
        MenuButton("settings", "Settings", () => Show(Page.Settings));
        MenuButton("quit", "Quit", () => _game.QuitGame());
    }

    void PausePage()
    {
        Header("Paused", false);
        MenuButton("play", "Back to the town", CloseMenu, true);
        MenuButton("save", "Save game", () => Show(Page.Save), tip: "F5 saves straight away");
        MenuButton("load", "Load game", () => Show(Page.Load), tip: "F9 loads your last save");
        MenuButton("new", "New game", () => Show(Page.NewGame));
        MenuButton("settings", "Settings", () => Show(Page.Settings));
        MenuButton("home", "Title screen", () => IfSaved("Leave this town?", "Leave", () => _game.ToTitle()));
        MenuButton("quit", "Save and quit", () => _game.QuitGame());
    }

    /// <summary>Goes ahead at once if everything is saved, or asks first.</summary>
    void IfSaved(string title, string yes, Action act)
    {
        if (_title || !_game.Unsaved) { act(); return; }
        Ask(title, "You've played on since the last save. An autosave will be made first, so you can come back to it from Load game.", yes, () => { SaveSlots.Autosave(_game.City); act(); });
    }

    void NewGamePage()
    {
        Header("New game");
        void Choice(string icon, string title, string text, Action act, bool main = false)
        {
            var b = MenuButton(icon, title, () => IfSaved("Start a new town?", "Start", act), main);
            b.CustomMinimumSize = new Vector2(0, 44);
            Paragraph(_menu, text, 13);
            _menu.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        }
        Choice("map", "Empty valley", "One A-road in from the outside world, £12 million and nine milestones from hamlet to city, each with a growth grant.", () => { CloseMenu(); _game.NewCity(false); }, true);
        Choice("help", "Empty valley with the tutorial", "The same start, with a guide who walks you through the first streets, homes, power and water.", () => { CloseMenu(); _game.NewCity(false, tutorial: true); });
        Choice("shop", "Demo town", "Ten thousand people, already built, with buses, trams and a railway. Good for a look round.", () => { CloseMenu(); _game.NewCity(true); });
        Choice("office", "Demo city", "Fifty-four thousand people, tower blocks and an office quarter. Needs a faster computer.", () => { CloseMenu(); _game.NewCity(true, big: true); });
    }

    static string Summary(SaveInfo s) =>
        (s.People > 0 || s.Title != "" ? $"{s.Title}, {s.People:N0} people, £{s.Funds / 1e6:0.0}m, {s.GameDate} · " : "") + $"saved {Ago(s.Saved)}";

    static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 1.5 ? "just now" : d.TotalMinutes < 90 ? $"{d.TotalMinutes:F0} minutes ago" : t.Date == DateTime.Today ? $"today at {t:HH:mm}" :
               t.Date == DateTime.Today.AddDays(-1) ? $"yesterday at {t:HH:mm}" : $"on {t:d MMMM yyyy}";
    }

    VBoxContainer SaveList()
    {
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 380), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _menu.AddChild(scroll);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(list);
        return list;
    }

    HBoxContainer SaveRow(VBoxContainer list, SaveInfo s)
    {
        var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; card.AddThemeStyleboxOverride("panel", UiKit.Box(UiKit.BgDark, UiKit.Border, 0, 1)); list.AddChild(card);
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 8); card.AddChild(row);
        var v = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; v.AddThemeConstantOverride("separation", 2); row.AddChild(v);
        UiKit.Label(v, s.Name, 15, s.Auto ? UiKit.Muted : UiKit.Text);
        Paragraph(v, Summary(s), 12);
        return row;
    }

    void SavePage()
    {
        Header("Save game");
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 8); _menu.AddChild(row);
        var name = new LineEdit { Text = _game.SaveName, PlaceholderText = "Name this save", SizeFlagsHorizontal = SizeFlags.ExpandFill, MaxLength = 40, SelectAllOnFocus = true };
        row.AddChild(name);
        void Go(string n)
        {
            n = string.IsNullOrWhiteSpace(n) ? "Millbrook" : n.Trim();
            void Do() { _game.SaveAs(n); CloseMenu(); }
            if (SaveSlots.Exists(n) && n != _game.SaveName) Ask($"Replace \"{n}\"?", "There's already a save with this name. Its town will be lost.", "Replace it", Do);
            else Do();
        }
        UiKit.IconButton(row, "save", "Save", "", () => Go(name.Text), true, 16, 90);
        name.TextSubmitted += Go;
        var list = SaveList();
        foreach (var s in SaveSlots.All().Where(s => !s.Auto))
        {
            var r = SaveRow(list, s);
            UiKit.Button(r, "Save over", () => Go(s.Name), false, 90).SizeFlagsVertical = SizeFlags.ShrinkCenter;
        }
        if (list.GetChildCount() == 0) Paragraph(list, "No saves yet.");
        name.CallDeferred(Control.MethodName.GrabFocus);
    }

    void LoadPage()
    {
        Header("Load game");
        var list = SaveList();
        foreach (var s in SaveSlots.All())
        {
            var r = SaveRow(list, s);
            var bin = UiKit.IconButton(r, "trash", "", "Delete this save", () => Ask($"Delete \"{s.Name}\"?", "The save will be gone for good.", "Delete it", () => { SaveSlots.Delete(s); Show(Page.Load); }), false, 16);
            bin.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            UiKit.Button(r, "Load", () => IfSaved($"Load \"{s.Name}\"?", "Load", () => _game.LoadSlot(s)), true, 80).SizeFlagsVertical = SizeFlags.ShrinkCenter;
        }
        if (list.GetChildCount() == 0) Paragraph(list, "No saves yet. F5 saves while you play, and the game saves itself every few minutes.");
    }

    void SettingsPage()
    {
        Header("Settings");
        var set = _game.Settings;
        void Row(string name, (string text, bool on, Action act)[] options)
        {
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 6); _menu.AddChild(row);
            UiKit.Label(row, name, 14).CustomMinimumSize = new Vector2(150, 30);
            foreach (var (text, on, act) in options) UiKit.Button(row, text, () => { act(); _game.ApplySettings(); set.Save(); Show(Page.Settings); }, on, 0);
        }
        UiKit.Heading(_menu, "Sound");
        Row("Volume", new[] { ("Off", 0f), ("Quiet", 0.2f), ("Medium", 0.45f), ("Loud", 0.8f) }.Select(o => (o.Item1, Mathf.Abs(set.Volume - o.Item2) < 0.05f, (Action)(() => set.Volume = o.Item2))).ToArray());
        Row("Music", new (string, bool, Action)[] { ("On", set.Music, () => set.Music = true), ("Off", !set.Music, () => set.Music = false) });
        UiKit.Heading(_menu, "Display");
        Row("Window", new (string, bool, Action)[] { ("Window", !set.Fullscreen, () => set.Fullscreen = false), ("Full screen", set.Fullscreen, () => set.Fullscreen = true) });
        Row("Graphics", new[] { "Low", "Medium", "High" }.Select((t, i) => (t, set.Quality == i, (Action)(() => set.Quality = i))).ToArray());
        Row("Interface size", new[] { ("Auto", 0f), ("100%", 1f), ("125%", 1.25f), ("150%", 1.5f), ("200%", 2f) }.Select(o => (o.Item1, Mathf.Abs(set.UiScale - o.Item2) < 0.01f, (Action)(() => set.UiScale = o.Item2))).ToArray());
        UiKit.Heading(_menu, "Game");
        Row("Autosave", new[] { ("Off", 0), ("5 minutes", 5), ("10 minutes", 10), ("20 minutes", 20) }.Select(o => (o.Item1, set.AutosaveMinutes == o.Item2, (Action)(() => set.AutosaveMinutes = o.Item2))).ToArray());
    }

    void AskPage()
    {
        Header(_askTitle, false);
        Paragraph(_menu, _askText);
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 8); _menu.AddChild(row);
        UiKit.Spring(row);
        UiKit.Button(row, "Cancel", () => Show(_askBack), false, 100);
        var act = _askDo; var back = _askBack;
        UiKit.Button(row, _askYes, () => { act(); if (_page == Page.Ask) Show(back); }, true, 120);
    }

    // ---------------------------------------------------------------- skip ahead

    public void OpenSkip()
    {
        if (_game.Skipping) return;
        _title = false; Show(Page.Skip);
    }

    void SkipPage()
    {
        if (_game.Skipping)
        {
            Header("Time flies…", false);
            _skipText = UiKit.Label(_menu, "", 14, UiKit.Muted);
            _skipBar = UiKit.Bar(_menu, 0, UiKit.Mint, 380, 8);
            var r = new HBoxContainer(); _menu.AddChild(r); UiKit.Spring(r);
            UiKit.Button(r, "Stop here", () => _game.StopSkip(), false, 110);
            return;
        }
        Header("Skip ahead", false);
        Paragraph(_menu, "The town carries on without you: builders build, people move in, money comes and goes. The streets themselves aren't acted out. An autosave is made first.");
        var c = _game.City; double now = c.Clock.Seconds, day = 86400;
        double morning = Math.Floor(now / day) * day + 7.5 * 3600; if (morning <= now + 600) morning += day;
        foreach (var (text, to) in new[] { ("To tomorrow morning", morning), ("A week", now + 7 * day), ("A month", now + 30 * day), ("Three months", now + 90 * day) })
            MenuButton("skip", text, () => { _game.StartSkip(to); Show(Page.Skip); });
        MenuButton("close", "Never mind", CloseMenu);
    }

    public void SkipDone(string why) { CloseMenu(); Toast(why); }

    /// <summary>Opens a page by name for the screenshot runs.</summary>
    public void ShowForShots(string page)
    {
        switch (page)
        {
            case "layers": _layersOpen = true; RebuildOverlays(); break;
            case "milestone": ShowMilestone(Milestones.All[2]); break;
            case "skip": OpenSkip(); break;
            default: if (Enum.TryParse<Page>(page == "new" ? "NewGame" : page, true, out var p)) Show(p); break;
        }
    }

    // ---------------------------------------------------------------- each frame

    void UpdateMenus(double delta)
    {
        if (_page == Page.Skip && _game.Skipping && _skipBar != null)
        {
            _skipBar.Value = _game.SkipProgress;
            _skipText.Text = $"{Millbrook.Core.GameClock.Epoch.AddSeconds(_game.City.Clock.Seconds):dddd d MMMM yyyy} · {_game.City.Pop.Count:N0} people · £{_game.City.Council.Funds:N0}";
        }
        if (SaveSlots.Problem is { } bad) { SaveSlots.Problem = null; Toast(bad); }
        if (_game.City.Milestones.JustReached is { } m && !_game.Skipping && !MenuOpen)
        {
            _game.City.Milestones.JustReached = null;
            ShowMilestone(m);
        }
    }

    void ShowMilestone(Milestone m)
    {
        foreach (var ch in _milestonePanel.GetChildren()) { _milestonePanel.RemoveChild(ch); ch.QueueFree(); }
        var v = new VBoxContainer { CustomMinimumSize = new Vector2(400, 0) }; v.AddThemeConstantOverride("separation", 8); _milestonePanel.AddChild(v);
        var star = UiKit.Icon(v, "star", 40, UiKit.Amber); star.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        UiKit.Label(v, $"{m.People:N0} PEOPLE", 12, UiKit.Amber).HorizontalAlignment = HorizontalAlignment.Center;
        var t = UiKit.Label(v, $"Millbrook is a {m.Title.ToLower()}", 24); t.HorizontalAlignment = HorizontalAlignment.Center; t.AddThemeFontOverride("font", UiKit.Bold);
        Paragraph(v, m.Text, 14).HorizontalAlignment = HorizontalAlignment.Center;
        UiKit.Label(v, $"Growth grant: £{m.Grant:N0}", 16, UiKit.Mint).HorizontalAlignment = HorizontalAlignment.Center;
        var b = UiKit.Button(v, "Carry on building", () => _milestonePanel.Visible = false, true, 180); b.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _milestonePanel.Visible = true; _milestonePanel.ResetSize(); _milestonePanel.OffsetLeft = _milestonePanel.OffsetRight = 0;
        Audio.AudioManager.Play("zone");
    }
}
