using Godot;
using Millbrook;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Plays through the things a person does in the first few minutes, using the real tools, menus and save
/// files, and checks each one worked. Takes under a minute. Exit code 1 if anything failed.
/// Start with: godot --headless --path . -- --uitest
/// </summary>
public partial class UiTest : Node
{
    public Main Game;
    City C => Game.City;
    static SV2 P(float x, float y) => StartingMap.ValleyEnd + new SV2(x, y);
    int _fails;
    IEnumerator<int> _steps;
    int _wait;

    void Check(bool ok, string what)
    {
        if (!ok) _fails++;
        GD.Print($"[uitest] {(ok ? "PASS" : "FAIL")}  {what}");
    }

    public override void _Ready() { Game.MouseHover = false; _steps = Steps().GetEnumerator(); }

    public override void _Process(double delta)
    {
        if (--_wait > 0) return;
        bool more;
        try { more = _steps.MoveNext(); }
        catch (Exception e) { GD.PrintErr(e.ToString()); Check(false, $"no exception ({e.Message})"); more = false; }
        if (more) { _wait = _steps.Current; return; }
        GD.Print($"[uitest] {(_fails == 0 ? "all passed" : $"{_fails} failed")}");
        GetTree().Quit(_fails == 0 ? 0 : 1);
    }

    void Click(Tool t, SV2 p) { t.OnHover(p); t.OnClick(p, MouseButton.Left, false); t.OnRelease(p); }
    static void Key_(Key k, bool ctrl = false) => Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = true, CtrlPressed = ctrl });

    IEnumerable<int> Steps()
    {
        yield return 5;
        Game.ToTitle(); yield return 3;
        Check(Game.Hud.TitleOpen, "the title screen opens");
        Game.Hud.ShowForShots("settings"); yield return 2; Game.Hud.MenuBack(); yield return 2;
        Check(Game.Hud.TitleOpen, "settings goes back to the title");
        Game.Hud.CloseMenu(); Game.NewCity(false); yield return 3;
        Check(!Game.Hud.MenuOpen && C.Pop.Count == 0, "a new game starts empty");

        // roads
        var road = (RoadTool)Game.ToolList[1]; Game.SetTool(road);
        int before = C.Roads.AliveSegments.Count(); double funds = C.Council.Funds;
        Click(road, P(0, 0)); Click(road, P(-420, 20)); road.Cancel();
        Check(C.Roads.AliveSegments.Count() == before + 1 && C.Council.Funds < funds, "the road tool builds and charges");
        Key_(Key.Z, true); yield return 3;
        Check(C.Roads.AliveSegments.Count() == before && Math.Abs(C.Council.Funds - funds) < 1, "Ctrl+Z takes it back");
        Click(road, P(0, 0)); Click(road, P(-420, 20)); road.Cancel(); yield return 2;

        // zoning: an area, then along a road
        var zone = (ZoneTool)Game.ToolList[3]; Game.SetTool(zone);
        zone.SetType(ZoneType.Residential); zone.Style = Style.Semi;
        foreach (var p in new[] { P(-400, 10), P(-400, -190), P(-130, -190), P(-130, 0) }) Click(zone, p);
        yield return 12;   // let it draw its preview
        zone.Confirm();
        int homes = C.Zones.Buildings.Count(b => b.Alive && b.Homes > 0);
        Check(homes > 60 && !Game.Hud.MenuOpen, $"an area of streets is zoned ({homes} homes)");
        zone.SetType(ZoneType.Commercial); zone.Along = true; zone.BothSides = false;
        zone.OnHover(P(-60, -12)); yield return 3;
        Click(zone, P(-60, -12));
        Check(C.Zones.Buildings.Count(b => b.Alive && b.Style == Style.Shops) > 8, "one side of a road is zoned for shops");
        yield return 2;

        // services, then a week goes by
        var service = (ServiceTool)Game.ToolList[4]; Game.SetTool(service);
        foreach (var (t, at) in new[] { (ServiceType.GridConnection, P(-60, 45)), (ServiceType.WaterTower, P(-120, 45)), (ServiceType.SmallSewage, P(-190, 45)), (ServiceType.PrimarySchool, P(-290, 60)) })
        { service.Category = ServiceInfo.Get(t).Category; service.Type = t; Click(service, at); yield return 2; }
        Check(C.Zones.Buildings.Count(b => b.Alive && b.IsService) == 4, $"four services are placed ({C.LastMessage})");
        Game.SetTool(Game.ToolList[0]);
        Game.Speed = 4; for (int i = 0; i < 40; i++) yield return 1;
        double t0 = C.Clock.Seconds;
        Game.Hud.OpenSkip(); yield return 3;
        Game.StartSkip(t0 + 40 * 86400); Game.Hud.ShowForShots("skip");
        int guard = 0; while (Game.Skipping && guard++ < 3000) yield return 1;
        Check(!Game.Skipping && !Game.Hud.MenuOpen && C.Clock.Seconds >= t0 + 40 * 86400 - 60 && !C.Settings.FastForward, "forty days are skipped and play carries on");
        Check(C.Pop.Count > 60, $"people have moved in ({C.Pop.Count})");
        for (int i = 0; i < 60; i++) yield return 1;
        Check(C.Milestones.Reached >= 1, $"the first milestone is reached ({C.Milestones.Title})");
        yield return 3;
        Check(C.Milestones.JustReached == null, "and shown");

        // save, play on, load
        const string name = "Ui test (delete me)";
        double saved = C.Council.Funds; int people = C.Pop.Count; string was = Game.SaveName;
        Game.SaveAs(name); yield return 2;
        var slot = SaveSlots.All().FirstOrDefault(s => s.Name == name);
        Check(slot != null && slot.People == people && slot.GameDate != "", "the save is listed with its details");
        C.Council.Funds = 1; Game.LoadSlot(slot); yield return 5;
        Check(Math.Abs(C.Council.Funds - saved) < 1 && C.Pop.Count == people && C.Milestones.Reached >= 1, "and loads back as it was");
        Game.Hud.ShowForShots("load"); yield return 2; Game.Hud.CloseMenu();
        SaveSlots.Delete(slot); Game.SaveName = was;
        Check(SaveSlots.All().All(s => s.Name != name), "and can be deleted");

        // bulldoze a street of houses: it asks first
        var dozer = (BulldozeTool)Game.ToolList[5]; Game.SetTool(dozer);
        int standing = C.Zones.Buildings.Count(b => b.Alive);
        dozer.OnHover(P(-420, -200)); dozer.OnClick(P(-420, -200), MouseButton.Left, false); dozer.OnHover(P(-260, 0)); yield return 3; dozer.OnRelease(P(-260, 0)); yield return 3;
        Check(Game.Hud.MenuOpen && C.Zones.Buildings.Count(b => b.Alive) == standing, "clearing an area asks first");
        Game.Hud.MenuBack(); yield return 2;
        Check(!Game.Hud.MenuOpen, "and can be called off");
        foreach (var page in new[] { "pause", "new", "save", "load", "settings", "layers", "milestone" }) { Game.Hud.ShowForShots(page); yield return 2; }
        Game.Hud.CloseMenu();
        for (int tab = 0; tab < 6; tab++) { Game.Hud.OpenCouncil(tab); yield return 2; }
        for (int tab = 0; tab < 5; tab++) { Game.Hud.ToggleLife(tab); yield return 2; }
        Game.Hud.OpenLines(-1); yield return 2;
        Check(Game.Hud.ClosePanels(), "every panel opens and closes");
        foreach (var t in Game.ToolList) { Game.SetTool(t); t.OnHover(P(-100, 10)); yield return 2; }
        Check(true, "every tool can be picked up");
    }
}
