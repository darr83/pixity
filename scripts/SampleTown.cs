using Millbrook;
using Millbrook.Roads;
using Millbrook.Services;
using Millbrook.Zoning;
using SV2 = System.Numerics.Vector2;

namespace MillbrookGame;

/// <summary>
/// A small market town of about 2,700 people, built on the empty valley with the same commands the player's
/// tools use. It is the view behind the title screen and the subject of the showcase screenshots.
/// </summary>
public static class SampleTown
{
    static readonly SV2 O = StartingMap.ValleyEnd;
    static SV2 P(float x, float y) => O + new SV2(x, y);

    public static void Build(City c)
    {
        void Road(SV2 a, SV2? bend, SV2 b, RoadSpec spec) => c.BuildRoad(a, bend, b, spec, true);
        void Zone(Style style, Tenure tenure, ZoneLayout layout, params SV2[] poly) => c.CreateZone(poly, StyleInfo.Get(style).Zone, style, tenure, layout);
        void Service(ServiceType t, SV2 p) => c.PlaceService(t, p, nudge: true);

        c.Settings.FastGrowth = true; c.Settings.FreeBuilding = true;
        var street = new RoadSpec(RoadType.Street, Kerbside.Unmarked, BikeLane.None);
        var high = new RoadSpec(RoadType.HighStreet, Kerbside.Bays, BikeLane.None);
        Road(O, null, P(-430, 30), street);
        Road(O, null, P(430, -20), street);
        Road(O, null, P(10, -290), high);
        Road(P(10, -290), null, P(-430, -270), street);
        Road(P(10, -290), null, P(430, -300), street);
        Road(P(-430, 30), null, P(-430, -270), street);
        Road(P(430, -20), null, P(430, -300), street);
        Zone(Style.Shops, Tenure.Private, ZoneLayout.None, P(-32, -280), P(42, -280), P(32, -20), P(-32, -20));
        // services first, so homes fill in round them
        Service(ServiceType.CommunitySchool, P(120, 40)); Service(ServiceType.GpSurgery, P(215, 30)); Service(ServiceType.FireStation, P(270, 30));
        Service(ServiceType.Park, P(340, 60)); Service(ServiceType.PrimarySchool, P(150, -330)); Service(ServiceType.PoliceStation, P(60, 25));
        Service(ServiceType.SolarFarm, P(-390, 80)); Service(ServiceType.GridConnection, P(-300, 60)); Service(ServiceType.SmallSewage, P(-230, 60)); Service(ServiceType.WindTurbine, P(-170, 50));
        Zone(Style.Terrace, Tenure.Private, ZoneLayout.Streets, P(-415, 25), P(-415, -262), P(-40, -278), P(-40, 0));
        Zone(Style.Semi, Tenure.Private, ZoneLayout.Streets, P(48, -4), P(48, -285), P(240, -292), P(240, -10));
        Zone(Style.Detached, Tenure.Private, ZoneLayout.Closes, P(245, -10), P(245, -292), P(425, -298), P(425, -22));
        Zone(Style.Detached, Tenure.Private, ZoneLayout.Closes, P(-425, -272), P(-425, -420), P(-20, -430), P(-20, -290));
        Zone(Style.Flats, Tenure.Social, ZoneLayout.None, P(200, -298), P(425, -300), P(425, -350), P(200, -350));
        Zone(Style.Offices, Tenure.Private, ZoneLayout.None, P(-160, 10), P(-20, 5), P(-20, 60), P(-160, 60));
        c.Settings.FastGrowth = false; c.Settings.FreeBuilding = false;
        c.StartDay();
    }
}
