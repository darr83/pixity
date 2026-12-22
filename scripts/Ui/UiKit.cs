using Godot;

namespace MillbrookGame.Ui;

/// <summary>The interface style: dark slate panels with rounded corners and soft shadows, Inter type, mint for actions, amber for headings.</summary>
public static class UiKit
{
    public static readonly Color Bg = new("16202df2"), BgDark = new("0e1621e6"), Raised = new("243245"), Border = new("33445b"), Shadow = new("0a0f17");
    public static readonly Color Text = new("eef3f8"), Muted = new("9db0c5"), Mint = new("4fdf9c"), Amber = new("ffc252"), Blue = new("6bb5ff"), Red = new("ff7070");

    static FontFile _regular, _medium, _semi, _bold;
    static FontFile Load(string weight)
    {
        var path = $"res://assets/fonts/Inter-{weight}.otf";
        if (ResourceLoader.Exists(path) && GD.Load(path) is FontFile f) return f;
        var raw = new FontFile();
        raw.LoadDynamicFont(path);
        return raw;
    }
    public static FontFile Regular => _regular ??= Load("Regular");
    public static FontFile Medium => _medium ??= Load("Medium");
    public static FontFile Semi => _semi ??= Load("SemiBold");
    public static FontFile Bold => _bold ??= Load("Bold");

    /// <summary>A panel or chip background. A shadow makes it a floating panel; none makes it a flat inset.</summary>
    public static StyleBoxFlat Box(Color bg, Color border, int shadow = 4, int bw = 1)
    {
        var s = new StyleBoxFlat
        {
            BgColor = bg, BorderColor = border, AntiAliasing = true,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10,
        };
        s.SetBorderWidthAll(bw);
        s.SetCornerRadiusAll(shadow > 0 ? 12 : 7);
        if (shadow > 0) { s.ShadowColor = new Color(0, 0, 0, 0.22f); s.ShadowSize = 12; s.ShadowOffset = new Vector2(0, 4); }
        return s;
    }

    static StyleBoxFlat Pad(StyleBoxFlat s, float x, float y)
    {
        s.ContentMarginLeft = s.ContentMarginRight = x; s.ContentMarginTop = s.ContentMarginBottom = y;
        return s;
    }

    public static Theme MakeTheme()
    {
        var t = new Theme { DefaultFont = Medium, DefaultFontSize = 14 };
        t.SetColor("font_color", "Label", Text);
        foreach (var n in new[] { "font_color", "font_hover_color", "font_focus_color", "icon_normal_color", "icon_hover_color" }) t.SetColor(n, "Button", Text);
        foreach (var n in new[] { "font_pressed_color", "font_hover_pressed_color", "icon_pressed_color", "icon_hover_pressed_color" }) t.SetColor(n, "Button", Shadow);
        t.SetColor("font_disabled_color", "Button", new Color(Muted, 0.5f)); t.SetColor("icon_disabled_color", "Button", new Color(Muted, 0.5f));
        t.SetConstant("h_separation", "Button", 7);
        t.SetStylebox("panel", "PanelContainer", Box(Bg, new Color(Border, 0.7f)));
        t.SetStylebox("normal", "Button", Pad(Box(Raised, Border, 0, 0), 11, 5));
        t.SetStylebox("hover", "Button", Pad(Box(new Color("33465f"), Border, 0, 0), 11, 5));
        t.SetStylebox("pressed", "Button", Pad(Box(Mint, Mint, 0, 0), 11, 5));
        t.SetStylebox("disabled", "Button", Pad(Box(new Color(Raised, 0.4f), Border, 0, 0), 11, 5));
        t.SetStylebox("focus", "Button", new StyleBoxEmpty());

        // thin scroll bars, text boxes, tooltips and sliders
        var grab = new StyleBoxFlat { BgColor = new Color("4a5f7c"), ContentMarginLeft = 3, ContentMarginRight = 3 }; grab.SetCornerRadiusAll(3);
        var track = new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0.15f), ContentMarginLeft = 3, ContentMarginRight = 3 }; track.SetCornerRadiusAll(3);
        foreach (var bar in new[] { "VScrollBar", "HScrollBar" })
        {
            t.SetStylebox("grabber", bar, grab); t.SetStylebox("grabber_highlight", bar, grab); t.SetStylebox("grabber_pressed", bar, grab);
            t.SetStylebox("scroll", bar, track);
        }
        var edit = Pad(Box(BgDark, Border, 0, 1), 10, 7);
        t.SetStylebox("normal", "LineEdit", edit);
        var editFocus = (StyleBoxFlat)edit.Duplicate(); editFocus.BorderColor = Mint; t.SetStylebox("focus", "LineEdit", editFocus);
        t.SetColor("font_color", "LineEdit", Text); t.SetColor("caret_color", "LineEdit", Mint);
        var tip = Pad(Box(new Color("0b111a"), Border, 0, 1), 10, 7);
        t.SetStylebox("panel", "TooltipPanel", tip);
        t.SetColor("font_color", "TooltipLabel", Text); t.SetFontSize("font_size", "TooltipLabel", 13);
        t.SetStylebox("separator", "HSeparator", new StyleBoxLine { Color = new Color(Border, 0.7f), Thickness = 1 });
        return t;
    }

    public static Button Button(Control parent, string text, System.Action onClick, bool active, int minWidth)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(minWidth, 30), FocusMode = Control.FocusModeEnum.None, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        if (active) MakeActive(b);
        b.Pressed += () => { Audio.AudioManager.Play("click"); onClick(); };
        parent.AddChild(b);
        return b;
    }

    public static void MakeActive(Button b, Color? color = null)
    {
        var s = Pad(Box(color ?? Mint, color ?? Mint, 0, 0), 11, 5);
        foreach (var n in new[] { "normal", "hover" }) b.AddThemeStyleboxOverride(n, s);
        foreach (var n in new[] { "font_color", "font_hover_color", "icon_normal_color", "icon_hover_color" }) b.AddThemeColorOverride(n, Shadow);
    }

    /// <summary>A button with an icon, with or without words. The tip shows when the mouse rests on it.</summary>
    public static Button IconButton(Control parent, string icon, string text, string tip, System.Action onClick, bool active = false, int size = 18, int minWidth = 34)
    {
        var b = Button(parent, text, onClick, active, minWidth);
        b.Icon = Icons.Get(icon, size); b.TooltipText = tip;
        b.ExpandIcon = false;
        b.AddThemeConstantOverride("icon_max_width", size);
        if (string.IsNullOrEmpty(text)) { b.IconAlignment = HorizontalAlignment.Center; b.CustomMinimumSize = new Vector2(minWidth, 32); }
        return b;
    }

    public static TextureRect Icon(Control parent, string icon, int size = 18, Color? col = null)
    {
        var r = new TextureRect
        {
            Texture = Icons.Get(icon, size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(size, size), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, Modulate = col ?? Text, MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        };
        parent.AddChild(r);
        return r;
    }

    public static Label Label(Control parent, string text, int size = 14, Color? col = null)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        if (size >= 15 || size <= 12 && col == Amber) l.AddThemeFontOverride("font", Semi);
        if (col.HasValue) l.AddThemeColorOverride("font_color", col.Value);
        parent.AddChild(l);
        return l;
    }

    public static Label Title(Control parent, string text) { var l = Label(parent, text, 18); l.AddThemeFontOverride("font", Bold); return l; }
    public static Label Small(Control parent, string text) => Label(parent, text, 12, Muted);
    /// <summary>A small capitals heading over a group of controls.</summary>
    public static Label Heading(Control parent, string text) => Label(parent, text.ToUpper(), 11, Amber);

    /// <summary>Empty space that pushes what follows to the far side.</summary>
    public static void Spring(Control parent) => parent.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });

    public static ProgressBar Bar(Control parent, float value, Color col, float width, float height)
    {
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, Value = value, ShowPercentage = false, CustomMinimumSize = new Vector2(width, height), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        SetBar(bar, value, col);
        bar.AddThemeStyleboxOverride("background", Slim(new Color("2a3a50"), height));
        parent.AddChild(bar);
        return bar;
    }

    public static void SetBar(ProgressBar bar, float value, Color col)
    {
        bar.Value = value;
        bar.AddThemeStyleboxOverride("fill", Slim(col, bar.CustomMinimumSize.Y));
    }

    static StyleBoxFlat Slim(Color c, float h) { var s = new StyleBoxFlat { BgColor = c }; s.SetCornerRadiusAll((int)(h / 2)); return s; }
}
