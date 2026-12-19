using Millbrook.Economy;
using Godot;
using Millbrook;
using Millbrook.Services;
using Millbrook.Traffic;
using Millbrook.Transport;
using Millbrook.Zoning;
using MillbrookGame.Render;
using MillbrookGame.Tools;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame.Testing;

/// <summary>
/// Scripted run used to check the game end to end without a person at the keyboard:
/// builds the demo town, runs to the morning rush, looks at trams, buses, taxis and walkers,
/// drives the transport tool, lines panel and overlays, saves and loads, and writes screenshots and a log.
/// Start with: godot --path game -- --autotest=/some/dir
/// </summary>
public partial class AutoTest : Node
{
    public Main Game;
    public string OutDir;
    int _step, _wait;
    readonly List<string> _log = new();
    double _fpsAcc; int _fpsN;

    public override void _Ready()
    {
        if (OutDir.StartsWith("user://")) OutDir = ProjectSettings.GlobalizePath(OutDir);
        System.IO.Directory.CreateDirectory(OutDir);
        Game.MouseHover = false;
        Game.Speed = 0;
        Log($"start: {Game.City.Pop.Count} people, {Game.City.Transit.Lines.Count} lines, {Game.City.Transit.Stops.Count} stops");
    }

    void Log(string s) { GD.Print("[autotest] " + s); _log.Add(s); }

    void View(float x, float z, int zoom, int yaw)
    {
        Game.Cam.Target = new Vector3(x, Game.City.Terrain.HeightAt(x, z), z);
        Game.Cam.ZoomIndex = zoom + 1; Game.Cam.Yaw = yaw;
    }

    void View(SV2 p, int zoom, int yaw) => View(p.X, p.Y, zoom, yaw);

    void Shot(string name)
    {
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(System.IO.Path.Combine(OutDir, name + ".png"));
        var c = Game.City;
        Log($"shot {name}: {c.Clock.Format()}, cars {c.Traffic.Active}, walkers {c.Travel.Peds.Active}, fps {(_fpsN > 0 ? _fpsAcc / _fpsN : 0):F1}");
        _fpsAcc = 0; _fpsN = 0;
    }

    InspectTool Insp => (InspectTool)Game.ToolList[0];

    void Inspect(int vehicle = -1, int stop = -1, int walker = -1, int building = -1)
    {
        Game.SetTool(Insp);
        Insp.Vehicle = vehicle; Insp.Stop = stop; Insp.Walker = walker; Insp.Building = building; Insp.Follow = false;
    }

    SV2 Pos(Vehicle v) { Game.City.Traffic.Pose(v, out var p, out _, out _); return p; }

    public override void _Process(double delta)
    {
        _fpsAcc += Engine.GetFramesPerSecond(); _fpsN++;
        if (_wait-- > 0) return;
        _wait = 14;
        var c = Game.City;
        switch (_step++)
        {
            case 0: _wait = 30; break;
            case 1:
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                // a month on: the first month-end accounts are done (wages, rents, benefits, council)
                c.RunFor(Millbrook.Core.GameClock.At(31, 9.6) - c.Clock.Seconds);
                var j = c.Justice;
                Log($"ran a month in {sw.Elapsed.TotalSeconds:F0} s: {c.Traffic.Active} vehicles; {c.Freight.DeliveriesToday} deliveries this morning ({c.Freight.OnRoad} on the road); {j.Recorded} crimes, {j.Solved} solved, {j.Convicted} convicted; businesses open {c.Market.Totals().open}; unemployment {c.UnemploymentRate:P1}; funds £{c.Council.Funds:N0}");
                var lorry = c.Traffic.Vehicles.Where(v => v.Alive && v.Kind is VehicleKind.Lorry or VehicleKind.Van)
                                              .OrderByDescending(v => c.Roads.NearestSegment(Pos(v), 6, out _) is int sg && sg >= 0 && c.Roads.Segments[sg].Type >= 2 ? 1 : 0).FirstOrDefault();
                if (lorry != null) { View(Pos(lorry), 1, 0); Inspect(vehicle: lorry.Id); }
                _wait = 40; break;
            }
            case 2:
            {
                Shot("01_lorry");
                var shop = c.Market.All.Where(x => x.Open && x.Sector is Sector.Shop or Sector.Hospitality).OrderByDescending(x => x.Customers).First();
                var b = c.Zones.Buildings[shop.Building];
                View(b.Centre, 1, 1); Inspect(building: b.Id);
                Log($"busiest shop: {shop.Name}, {shop.Customers} customers today, stock {shop.Stock:F1}");
                _wait = 25; break;
            }
            case 3: Shot("02_shop_card"); Inspect(); Game.Hud.OpenCouncil(0); _wait = 25; break;
            case 4: Shot("03_council_budget"); Game.Hud.OpenCouncil(1); _wait = 25; break;
            case 5: Shot("04_council_economy"); Game.Hud.OpenCouncil(2); _wait = 25; break;
            case 6: Shot("05_council_housing"); Game.Hud.OpenCouncil(3); _wait = 25; break;
            case 7: Shot("06_council_welfare"); Game.Hud.OpenCouncil(4); _wait = 25; break;
            case 8: Shot("07_council_justice"); Game.Hud.OpenCouncil(5); _wait = 25; break;
            case 9:
            {
                Shot("08_council_policies");
                Game.Hud.ToggleBudget();
                Game.Data.Mode = OverlayMode.LandValue; Game.Hud.RebuildOverlays();
                View(1300, 1350, 5, 0); _wait = 35; break;
            }
            case 10: Shot("09_overlay_land_value"); Game.Data.Mode = OverlayMode.CrimeRate; Game.Hud.RebuildOverlays(); _wait = 35; break;
            case 11: Shot("10_overlay_crime"); Game.Data.Mode = OverlayMode.Wealth; Game.Hud.RebuildOverlays(); _wait = 35; break;
            case 12:
            {
                Shot("11_overlay_money");
                Game.Data.Mode = OverlayMode.None; Game.Hud.RebuildOverlays();
                var court = c.Services.Built(ServiceType.MagistratesCourt).First();
                View(court.Centre, 1, 0); Inspect(building: court.Id); _wait = 25; break;
            }
            case 13:
            {
                Shot("12_court");
                var jc = c.Services.Built(ServiceType.JobCentre).First();
                View(jc.Centre + new SV2(0, 30), 1, 0); Inspect(building: jc.Id); _wait = 25; break;
            }
            case 14:
            {
                Shot("13_job_centre");
                // someone whose life has had ups and downs: in debt, with a record, or out of work
                var p = c.Pop.Persons.Where(x => x.Alive && x.Available && x.Location >= 0 && x.Life != null && x.IsAdult)
                                     .OrderByDescending(x => (x.Record > 0 ? 3 : 0) + (c.Pop.Households[x.Household].Debt > 0 ? 2 : 0) + (x.Employed ? 0 : 1) + x.Life.Count / 10).First();
                var home = c.Zones.Buildings[c.Pop.Households[p.Household].Home];
                // show their home, with them first in the card
                var hh = c.Pop.Households[p.Household];
                hh.Members.Remove(p.Id); hh.Members.Insert(0, p.Id);
                home.Households.Remove(hh.Id); home.Households.Insert(0, hh.Id);
                View(home.Centre, 1, 2); Inspect(building: home.Id); _wait = 25; break;
            }
            case 15:
            {
                Shot("14_life_with_money_and_record");
                Game.SaveGame();
                int biz = c.Market.All.Count, cases = c.Justice.Cases.Count;
                Game.LoadGame();
                var d = Game.City;
                Log($"after load: {d.Pop.Count} people, {d.Market.All.Count}/{biz} businesses, {d.Justice.Cases.Count}/{cases} cases, policies on: {string.Join(", ", PolicyInfo.All.Where(x => d.Policies.On(x.Id)).Select(x => x.Name))}");
                d.RunFor(Millbrook.Core.GameClock.At(d.Clock.Day + 1, 10.5) - d.Clock.Seconds);
                Log($"next morning: {d.Freight.DeliveriesToday} deliveries, {d.Traffic.Active} vehicles");
                View(1300, 1470, 3, 0); _wait = 35; break;
            }
            case 16:
            {
                Shot("15_high_street_after_load");
                Game.Speed = 2;
                _wait = 90; break;
            }
            case 17:
            {
                Log($"live at ×60: sim {Game.LastSimMs:F1} ms, scene updates {Game.LastViewMs:F1} ms per frame, fps {Engine.GetFramesPerSecond()}");
                System.IO.File.WriteAllLines(System.IO.Path.Combine(OutDir, "autotest.log"), _log);
                GetTree().Quit();
                break;
            }
        }
    }
}
