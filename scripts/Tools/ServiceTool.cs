using Godot;
using Millbrook;
using Millbrook.Services;
using MillbrookGame.Render;
using MillbrookGame.Ui;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Tools;

/// <summary>Places council services: schools, health, emergency, death care and utilities.</summary>
public sealed class ServiceTool : Tool
{
    public override string Name => "Services";
    public ServiceCategory Category = ServiceCategory.Education;
    public ServiceType Type = ServiceType.PrimarySchool;
    public override string Hint => "Click beside a road to build (slides along to fit beside neighbours) · Ctrl+wheel changes building · Tab changes group";

    static readonly Dictionary<ServiceCategory, string> Tabs = new()
    {
        [ServiceCategory.Education] = "Education", [ServiceCategory.Health] = "Health", [ServiceCategory.Emergency] = "Emergency",
        [ServiceCategory.DeathCare] = "Death care", [ServiceCategory.Utilities] = "Utilities", [ServiceCategory.Transport] = "Transport",
        [ServiceCategory.Welfare] = "Welfare", [ServiceCategory.Justice] = "Justice",
        [ServiceCategory.Leisure] = "Leisure", [ServiceCategory.Tourism] = "Tourism",
    };
    static readonly int CategoryCount = Enum.GetValues<ServiceCategory>().Length;

    IEnumerable<ServiceInfo> InCategory => ServiceInfo.All.Where(i => i.Category == Category);

    public override void OnClick(SV2 p, MouseButton button, bool dbl)
    {
        if (button != MouseButton.Left) return;
        City.PlaceService(Type, p, nudge: true);
        Say(City.LastMessage);
    }

    public override bool OnKey(Key key, bool shift)
    {
        if (key == Key.Tab) { SetCategory((ServiceCategory)(((int)Category + (shift ? CategoryCount - 1 : 1)) % CategoryCount)); return true; }
        if (key >= Key.Key1 && key <= Key.Key9)
        {
            var list = InCategory.ToList();
            int i = (int)(key - Key.Key1);
            if (i < list.Count) { Type = list[i].Type; Game.Hud.RefreshOptions(); }
            return true;
        }
        return false;
    }

    public override void OnWheel(int dir)
    {
        var list = InCategory.ToList();
        int i = list.FindIndex(x => x.Type == Type);
        Type = list[(i - dir + list.Count) % list.Count].Type;
        Game.Hud.RefreshOptions();
    }

    public void SetCategory(ServiceCategory c)
    {
        Category = c;
        Type = InCategory.First().Type;
        Game.Hud.RefreshOptions();
    }

    public override void Draw(Overlay o)
    {
        var info = ServiceInfo.Get(Type);
        // coverage of what's already built in this group
        foreach (var b in City.Services.BuiltIn(Category))
        {
            var bi = ServiceInfo.Get(b.Service);
            if (bi.Radius > 0) o.Ring(b.Centre, bi.Radius, 1.2f, new Color(0.35f, 0.66f, 0.94f, 0.55f));
            o.Outline(City.Zones.Lots[b.Lot].Corners, 0.5f, new Color(0.35f, 0.66f, 0.94f, 0.8f));
        }
        var q = City.Services.Preview(Type, Hover, out var err, nudge: true);
        bool moved = q != null && err == null && City.Services.NudgeToFit(Type, Hover) != Hover;
        if (q == null) { o.Marker(Hover, 2, new Color(1, 0.3f, 0.3f, 0.8f)); Game.Hud.SetCursorText(err ?? "Must be next to a road"); return; }
        bool afford = City.Settings.FreeBuilding || City.Council.CanAfford(info.Cost);
        var ok = err == null && afford;
        o.Fill(q, ok ? new Color(0.31f, 0.9f, 0.55f, 0.4f) : new Color(1, 0.3f, 0.3f, 0.4f));
        o.Outline(q, 0.6f, new Color(1, 1, 1, 0.9f));
        var c = (q[0] + q[1] + q[2] + q[3]) * 0.25f;
        if (info.Radius > 0) o.Ring(c, info.Radius, 1.5f, new Color(0.31f, 0.9f, 0.55f, 0.7f));
        Game.Hud.SetCursorText(err ?? (afford ? $"{info.Name} · £{info.Cost:N0} · {info.Jobs} jobs{(moved ? " · moved along to fit" : "")}" : "Not enough money"));
    }

    public override void BuildOptions(VBoxContainer box)
    {
        UiKit.Title(box, "Council services");
        var tabs = new HFlowContainer(); box.AddChild(tabs);
        foreach (var (cat, name) in Tabs)
        {
            var c = cat;
            UiKit.Button(tabs, name, () => SetCategory(c), Category == c, 0);
        }
        var grid = new GridContainer { Columns = 2 }; box.AddChild(grid);
        int k = 1;
        foreach (var info in InCategory)
        {
            var t = info.Type;
            UiKit.Button(grid, $"{k++} {info.Name}", () => { Type = t; Game.Hud.RefreshOptions(); }, Type == t, 160);
        }
        var sel = ServiceInfo.Get(Type);
        UiKit.Label(box, sel.Name, 15, UiKit.Mint);
        UiKit.Small(box, sel.Blurb);
        UiKit.Small(box, $"Build £{sel.Cost:N0} · upkeep £{sel.Upkeep:N0}/month · {sel.Jobs} jobs" + (sel.NearWater ? " · by water" : ""));
        int built = City.Services.Built(Type).Count();
        UiKit.Small(box, built == 0 ? "None built yet" : $"{built} built");
        if (sel.Unique) UiKit.Small(box, "Only one can be built.");
        if (sel.Type == ServiceType.Stadium && City.Football.Active)
            UiKit.Small(box, $"{Millbrook.Leisure.Football.ClubName} play here: {City.Football.DivisionName}, {City.Football.Capacity:N0} seats.");
    }
}
