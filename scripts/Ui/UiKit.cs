using Godot;

namespace MillbrookGame.Ui;

/// <summary>Modern pixel UI style: dark navy panels, hard shadows, mint for actions, amber for time.</summary>
public static class UiKit
{
    public static readonly Color Bg = new("1c2235"), BgDark = new("141a2b"), Border = new("3a4466"), Shadow = new("0b0e18");
    public static readonly Color Text = new("e8ecf4"), Muted = new("9aa3bd"), Mint = new("50e68c"), Amber = new("f4c440"), Blue = new("5aa9f0"), Red = new("e05555");

    public static StyleBoxFlat Box(Color bg, Color border, int shadow = 4, int bw = 2)
    {
        var s = new StyleBoxFlat
        {
            BgColor = bg, BorderColor = border, ShadowColor = Shadow, ShadowSize = 0, ShadowOffset = new Vector2(shadow, shadow),
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8,
        };
        s.SetBorderWidthAll(bw);
        if (shadow > 0) s.ShadowSize = 1;
        return s;
    }

    public static Theme MakeTheme()
    {
        var t = new Theme();
        t.DefaultFontSize = 14;
        t.SetColor("font_color", "Label", Text);
        t.SetColor("font_color", "Button", Text);
        t.SetColor("font_hover_color", "Button", Text);
        t.SetColor("font_pressed_color", "Button", Shadow);
        t.SetStylebox("panel", "PanelContainer", Box(Bg, Border));
        var normal = Box(BgDark, Border, 0); normal.ContentMarginTop = 5; normal.ContentMarginBottom = 5; normal.ContentMarginLeft = 8; normal.ContentMarginRight = 8;
        var hover = (StyleBoxFlat)normal.Duplicate(); hover.BgColor = new Color("2b3550");
        var pressed = (StyleBoxFlat)normal.Duplicate(); pressed.BgColor = Mint; pressed.BorderColor = Shadow;
        t.SetStylebox("normal", "Button", normal);
        t.SetStylebox("hover", "Button", hover);
        t.SetStylebox("pressed", "Button", pressed);
        t.SetStylebox("focus", "Button", new StyleBoxEmpty());
        return t;
    }

    public static Button Button(Control parent, string text, System.Action onClick, bool active, int minWidth)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(minWidth, 30), FocusMode = Control.FocusModeEnum.None };
        if (active)
        {
            var s = Box(Mint, Shadow, 2); s.ContentMarginTop = 5; s.ContentMarginBottom = 5;
            b.AddThemeStyleboxOverride("normal", s);
            b.AddThemeStyleboxOverride("hover", s);
            b.AddThemeColorOverride("font_color", Shadow);
            b.AddThemeColorOverride("font_hover_color", Shadow);
        }
        b.Pressed += () => { Audio.AudioManager.Play("click"); onClick(); };
        parent.AddChild(b);
        return b;
    }

    public static Label Label(Control parent, string text, int size = 14, Color? col = null)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        if (col.HasValue) l.AddThemeColorOverride("font_color", col.Value);
        parent.AddChild(l);
        return l;
    }

    public static Label Title(Control parent, string text) => Label(parent, text, 18);
    public static Label Small(Control parent, string text) => Label(parent, text, 12, Muted);
}
