using System.IO.Compression;
using System.Numerics;
using Millbrook.Core;
using Millbrook.People;
using Millbrook.Roads;
using Millbrook.World;
using Millbrook.Zoning;

namespace Millbrook.Save;

/// <summary>
/// Binary save files, Brotli-compressed, with a version number so older saves can be upgraded.
/// Derived data (lanes, routes) is rebuilt on load. Cars on the road at save time arrive instantly.
/// </summary>
public static class SaveGame
{
    const int Magic = 0x4D424B31; // "MBK1"
    public const int Version = 9;

    public static void Save(City city, string path)
    {
        using var fs = File.Create(path);
        Save(city, fs);
    }

    public static void Save(City city, Stream stream) => Save(city, stream, Version);

    /// <summary>Writes the file as version 6 would have, leaving out what came later. For testing that old saves still load.</summary>
    public static void Save(City city, Stream stream, int asVersion)
    {
        if (asVersion < 6 || asVersion > Version) throw new ArgumentOutOfRangeException(nameof(asVersion));
        using var br = new BrotliStream(stream, CompressionLevel.Fastest, leaveOpen: true);
        using var w = new BinaryWriter(br);
        w.Write(Magic); w.Write(asVersion);
        var s = city.Settings;
        w.Write(s.Seed); w.Write(s.MapCells); w.Write(s.CellSize); w.Write(s.FastGrowth); w.Write(s.FreeBuilding);
        w.Write(city.Clock.Seconds); w.Write(city.Rng.State); w.Write(city.Demand);

        // terrain
        var t = city.Terrain;
        w.Write(t.WaterLevel);
        w.Write(t.H.Length);
        foreach (var h in t.H) w.Write(h);

        // roads
        var net = city.Roads;
        w.Write(net.Nodes.Count);
        foreach (var n in net.Nodes)
        {
            W(w, n.Pos); w.Write(n.Height); w.Write(n.Alive); w.Write((byte)n.Control); w.Write(n.ControlLocked); w.Write(n.RoundaboutId);
        }
        w.Write(net.Segments.Count);
        foreach (var sg in net.Segments)
        {
            w.Write(sg.A); w.Write(sg.B); w.Write(sg.Type); w.Write(sg.Alive);
            W(w, sg.Curve.P0); W(w, sg.Curve.P1); W(w, sg.Curve.P2); W(w, sg.Curve.P3);
            w.Write(sg.Heights?.Length ?? 0);
            if (sg.Heights != null) { foreach (var h in sg.Heights) w.Write(h); foreach (var b in sg.Bridge) w.Write(b); }
        }
        w.Write(net.Roundabouts.Count);
        foreach (var r in net.Roundabouts)
        {
            W(w, r.Centre); w.Write(r.Radius); w.Write(r.Alive);
            w.Write(r.Nodes.Count); foreach (var id in r.Nodes) w.Write(id);
        }

        // zones, lots, buildings
        var zm = city.Zones;
        w.Write(zm.Zones.Count);
        foreach (var z in zm.Zones)
        {
            w.Write(z.Alive); w.Write((byte)z.Type); w.Write((byte)z.Tenure); w.Write((byte)z.Style); w.Write(z.SaleIncome); w.Write(z.CreatedDay);
            w.Write(z.Polygon.Length); foreach (var p in z.Polygon) W(w, p);
            WList(w, z.Lots);
        }
        w.Write(zm.Lots.Count);
        foreach (var l in zm.Lots)
        {
            w.Write(l.Alive); w.Write(l.Zone); w.Write(l.Seg); w.Write(l.CentreS); w.Write(l.Building); w.Write(l.Ground); w.Write(l.Index);
            foreach (var p in l.Corners) W(w, p);
        }
        w.Write(zm.Buildings.Count);
        foreach (var b in zm.Buildings)
        {
            w.Write(b.Alive); w.Write(b.Lot); w.Write(b.Zone); w.Write((byte)b.Style); w.Write((byte)b.Tenure); w.Write((byte)b.State);
            w.Write(b.Progress); w.Write(b.Ground); w.Write(b.Floors); w.Write(b.Homes); w.Write(b.Jobs); w.Write(b.MinEdu);
            w.Write(b.Seed); w.Write(b.Seg); w.Write(b.CentreS);
            foreach (var p in b.Footprint) W(w, p);
            WList(w, b.Households); WList(w, b.Workers);
        }

        // people
        var pop = city.Pop;
        w.Write(pop.Households.Count);
        foreach (var h in pop.Households)
        {
            w.Write(h.Alive); w.Write(h.Home); w.Write(h.HasCar); w.Write(h.CarAt); w.Write(h.Savings); w.Write(h.MovedInDay);
            WList(w, h.Members);
        }
        w.Write(pop.Persons.Count);
        foreach (var p in pop.Persons)
        {
            w.Write(p.Alive); w.Write(p.First); w.Write(p.Last); w.Write(p.Age); w.Write(p.Female); w.Write(p.Household);
            w.Write(p.Edu); w.Write(p.Job); w.Write(p.ShiftStart); w.Write(p.ShiftLen); w.Write(p.DaysOff); w.Write(p.Wage);
            w.Write(p.Location); w.Write((byte)p.Activity); w.Write(p.CommuteEst); w.Write(p.DaysUnemployed); w.Write(p.Traits);
        }
        w.Write(pop.NextTrip);

        // council
        var c = city.Council;
        w.Write(c.Funds); w.Write(c.Current.Index); w.Write(c.Current.LotSales); w.Write(c.Current.RoadBuilding);
        w.Write(c.History.Count);
        foreach (var m in c.History)
        {
            w.Write(m.Index); w.Write(m.CouncilTax); w.Write(m.SocialRents); w.Write(m.BusinessRates); w.Write(m.LotSales);
            w.Write(m.RoadBuilding); w.Write(m.SocialUpkeep); w.Write(m.RoadUpkeep);
        }

        // ---- version 2: services, life and health
        w.Write(c.TaxRate);
        w.Write(c.Budget.Length); foreach (var b in c.Budget) w.Write(b);
        foreach (var b in zm.Buildings) { w.Write((byte)b.Service); w.Write(b.Waste); w.Write(b.Damage); }
        foreach (var p in pop.Persons)
        {
            w.Write(p.Dead); w.Write(p.DeathDay); w.Write(p.BirthDay); w.Write(p.School); w.Write(p.Attainment); w.Write(p.Health);
            w.Write((byte)p.Condition); w.Write(p.ConditionDays); w.Write(p.Gp); w.Write(p.Hospital); w.Write(p.DischargeDay);
            w.Write(p.PregnantDue); w.Write(p.ArrivedDay); w.Write(p.AwayUntil); w.Write(p.Happiness); w.Write(p.GriefDays); w.Write(p.CrimeVictimDays);
            int n = p.Life?.Count ?? 0; w.Write(n);
            for (int i = 0; i < n; i++) { w.Write(p.Life[i].Day); w.Write(p.Life[i].Text); }
        }
        var states = city.Services.States.Values.ToList();
        w.Write(states.Count);
        foreach (var st in states)
        {
            w.Write(st.Building); w.Write(st.Plots); w.Write(st.Rating); w.Write(st.Score); w.Write(st.NextInspection);
            w.Write(st.Served); w.Write(st.Births); w.Write(st.Incidents); w.Write(st.ResponseTotal); w.Write(st.ResponseCount);
        }
        w.Write(city.NewsLog.Count);
        foreach (var (nt, text) in city.NewsLog) { w.Write(nt); w.Write(text); }
        var counters = city.Counters; w.Write(counters.Length); foreach (var v in counters) w.Write(v);
        foreach (var v in city.Emergency.ResponseTotals) w.Write(v);
        w.Write(city.DeathCare.Records.Count(r => r.Stage != Services.DeathStage.Done));
        foreach (var r in city.DeathCare.Records.Where(r => r.Stage != Services.DeathStage.Done)) w.Write(r.Person);

        // ---- version 3: getting around
        w.Write(c.TaxiLicenceFee); w.Write(c.TaxiLicences); w.Write(c.TaxiFareCap); w.Write(c.ParkingCharge); w.Write(c.ConcessionRate);
        foreach (var m in c.History.Append(c.Current))
        {
            w.Write(m.Grants); w.Write(m.UtilityBills); w.Write(m.ServiceBuilding); w.Write(m.Funerals);
            w.Write(m.Fares); w.Write(m.ParkingFees); w.Write(m.TaxiLicences); w.Write(m.Concessions); w.Write(m.FleetCosts);
            w.Write(m.ServiceUpkeep.Length); foreach (var u in m.ServiceUpkeep) w.Write(u);
        }
        var tram = net.Segments.Where(x => x.Alive && x.Tram).Select(x => x.Id).ToList();
        WList(w, tram);
        var walk = city.Walk;
        w.Write(walk.Paths.Count);
        foreach (var f in walk.Paths) { w.Write(f.Alive); W(w, f.Curve.P0); W(w, f.Curve.P1); W(w, f.Curve.P2); W(w, f.Curve.P3); }
        var tr = city.Transit;
        w.Write(tr.Stops.Count);
        foreach (var st in tr.Stops)
        {
            w.Write(st.Alive); w.Write((byte)st.Kind); w.Write(st.Seg); w.Write(st.S); W(w, st.Pos); w.Write(st.Name); w.Write(st.BoardedTotal); w.Write(st.RankSpaces);
        }
        w.Write(tr.Lines.Count);
        foreach (var l in tr.Lines)
        {
            w.Write(l.Alive); w.Write(l.Name); w.Write((byte)l.Mode); w.Write(l.Color); WList(w, l.Stops); w.Write(l.Circular);
            foreach (var h in l.Headway) w.Write(h);
            w.Write(l.Vehicles); w.Write(l.Fare); w.Write(l.DoubleDeckers);
            w.Write(l.LegTime.Length);
            foreach (var arr in l.LegTime) { w.Write(arr.Length); foreach (var x in arr) w.Write(x); }
        }

        // ---- version 4: economy and society
        SaveV4.Write(city, w);
        SaveV5.Write(city, w);
        if (asVersion >= 6) SaveV6.Write(city, w);
        if (asVersion >= 7) SaveV7.Write(city, w);
        if (asVersion >= 8) SaveV8.Write(city, w);
        if (asVersion >= 9) SaveV9.Write(city, w);
    }

    public static City Load(string path)
    {
        using var fs = File.OpenRead(path);
        return Load(fs);
    }

    public static City Load(Stream stream)
    {
        using var br = new BrotliStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var r = new BinaryReader(br);
        if (r.ReadInt32() != Magic) throw new InvalidDataException("Not a Millbrook save");
        int ver = r.ReadInt32();
        if (ver > Version) throw new InvalidDataException($"Save is from a newer version ({ver})");
        var pendingFunerals = new List<int>();
        var s = new CitySettings { Seed = r.ReadUInt64(), MapCells = r.ReadInt32(), CellSize = r.ReadSingle(), FastGrowth = r.ReadBoolean(), FreeBuilding = r.ReadBoolean() };
        var city = new City(s, generateTerrain: false);
        city.Clock.Seconds = r.ReadDouble();
        city.Rng.State = r.ReadUInt64();
        city.Demand = r.ReadDouble();

        var t = new Terrain(s.MapCells, s.CellSize) { WaterLevel = r.ReadSingle() };
        int hn = r.ReadInt32();
        for (int i = 0; i < hn; i++) t.H[i] = r.ReadSingle();
        Array.Fill(t.DirtyChunks, true);
        city.Init(t);

        var net = city.Roads;
        int nn = r.ReadInt32();
        for (int i = 0; i < nn; i++)
        {
            var n = new RoadNode { Id = i, Pos = RV(r), Height = r.ReadSingle(), Alive = r.ReadBoolean(), Control = (JunctionControl)r.ReadByte(), ControlLocked = r.ReadBoolean(), RoundaboutId = r.ReadInt32() };
            net.Nodes.Add(n);
        }
        int sn = r.ReadInt32();
        for (int i = 0; i < sn; i++)
        {
            var sg = new RoadSegment { Id = i, A = r.ReadInt32(), B = r.ReadInt32(), Type = r.ReadInt32(), Alive = r.ReadBoolean() };
            sg.Curve = new CubicBezier(RV(r), RV(r), RV(r), RV(r));
            sg.Center = sg.Curve.Flatten(2f);
            int hc = r.ReadInt32();
            if (hc > 0)
            {
                sg.Heights = new float[hc]; sg.Bridge = new bool[hc];
                for (int k = 0; k < hc; k++) sg.Heights[k] = r.ReadSingle();
                for (int k = 0; k < hc; k++) sg.Bridge[k] = r.ReadBoolean();
            }
            net.Segments.Add(sg);
            if (sg.Alive) { net.Nodes[sg.A].Segs.Add(i); net.Nodes[sg.B].Segs.Add(i); }
        }
        int rn = r.ReadInt32();
        for (int i = 0; i < rn; i++)
        {
            var ra = new Roundabout { Id = i, Centre = RV(r), Radius = r.ReadSingle(), Alive = r.ReadBoolean() };
            ra.Nodes.AddRange(RList(r));
            net.Roundabouts.Add(ra);
        }
        net.Finish();

        var zm = city.Zones;
        int zn = r.ReadInt32();
        for (int i = 0; i < zn; i++)
        {
            var z = new Zone { Id = i, Alive = r.ReadBoolean(), Type = (ZoneType)r.ReadByte(), Tenure = (Tenure)r.ReadByte(), Style = (Style)r.ReadByte(), SaleIncome = r.ReadSingle(), CreatedDay = r.ReadInt32() };
            int pc = r.ReadInt32(); z.Polygon = new Vector2[pc];
            for (int k = 0; k < pc; k++) z.Polygon[k] = RV(r);
            z.Lots.AddRange(RList(r));
            zm.Zones.Add(z);
        }
        int ln = r.ReadInt32();
        for (int i = 0; i < ln; i++)
        {
            var l = new Lot { Id = i, Alive = r.ReadBoolean(), Zone = r.ReadInt32(), Seg = r.ReadInt32(), CentreS = r.ReadSingle(), Building = r.ReadInt32(), Ground = r.ReadSingle(), Index = r.ReadInt32() };
            l.Corners = new[] { RV(r), RV(r), RV(r), RV(r) };
            zm.Lots.Add(l);
        }
        int bn = r.ReadInt32();
        for (int i = 0; i < bn; i++)
        {
            var b = new Building
            {
                Id = i, Alive = r.ReadBoolean(), Lot = r.ReadInt32(), Zone = r.ReadInt32(), Style = (Style)r.ReadByte(), Tenure = (Tenure)r.ReadByte(),
                State = (BuildState)r.ReadByte(), Progress = r.ReadSingle(), Ground = r.ReadSingle(), Floors = r.ReadInt32(), Homes = r.ReadInt32(),
                Jobs = r.ReadInt32(), MinEdu = r.ReadInt32(), Seed = r.ReadUInt32(), Seg = r.ReadInt32(), CentreS = r.ReadSingle(),
            };
            b.Footprint = new[] { RV(r), RV(r), RV(r), RV(r) };
            b.Households.AddRange(RList(r)); b.Workers.AddRange(RList(r));
            zm.Buildings.Add(b);
        }
        zm.RebuildIndex();

        var pop = city.Pop;
        int hhn = r.ReadInt32();
        for (int i = 0; i < hhn; i++)
        {
            var h = new Household { Id = i, Alive = r.ReadBoolean(), Home = r.ReadInt32(), HasCar = r.ReadBoolean(), CarAt = r.ReadInt32(), Savings = r.ReadSingle(), MovedInDay = r.ReadInt32() };
            h.Members.AddRange(RList(r));
            pop.Households.Add(h);
        }
        int pn = r.ReadInt32();
        for (int i = 0; i < pn; i++)
        {
            var p = new Person
            {
                Id = i, Alive = r.ReadBoolean(), First = r.ReadUInt16(), Last = r.ReadUInt16(), Age = r.ReadByte(), Female = r.ReadBoolean(),
                Household = r.ReadInt32(), Edu = r.ReadByte(), Job = r.ReadInt32(), ShiftStart = r.ReadInt16(), ShiftLen = r.ReadInt16(),
                DaysOff = r.ReadByte(), Wage = r.ReadSingle(), Location = r.ReadInt32(), Activity = (Activity)r.ReadByte(),
                CommuteEst = r.ReadSingle(), DaysUnemployed = r.ReadInt32(), Traits = r.ReadByte(),
            };
            pop.Persons.Add(p);
        }
        pop.SetNextTrip(r.ReadInt32());

        var c = city.Council;
        c.Funds = r.ReadDouble(); c.Current.Index = r.ReadInt32(); c.Current.LotSales = r.ReadDouble(); c.Current.RoadBuilding = r.ReadDouble();
        int mh = r.ReadInt32();
        for (int i = 0; i < mh; i++)
            c.History.Add(new Economy.Council.Month
            {
                Index = r.ReadInt32(), CouncilTax = r.ReadDouble(), SocialRents = r.ReadDouble(), BusinessRates = r.ReadDouble(), LotSales = r.ReadDouble(),
                RoadBuilding = r.ReadDouble(), SocialUpkeep = r.ReadDouble(), RoadUpkeep = r.ReadDouble(),
            });

        if (ver >= 2)
        {
            c.TaxRate = r.ReadDouble();
            int nb = ver >= 6 ? r.ReadInt32() : ver >= 4 ? 8 : ver >= 3 ? 6 : 5;
            for (int i = 0; i < nb; i++) { double v = r.ReadDouble(); if (i < c.Budget.Length) c.Budget[i] = v; }
            foreach (var b in zm.Buildings) { b.Service = (Services.ServiceType)r.ReadByte(); b.Waste = r.ReadSingle(); b.Damage = r.ReadSingle(); }
            foreach (var p in pop.Persons)
            {
                p.Dead = r.ReadBoolean(); p.DeathDay = r.ReadInt32(); p.BirthDay = r.ReadInt32(); p.School = r.ReadInt32(); p.Attainment = r.ReadSingle(); p.Health = r.ReadSingle();
                p.Condition = (Services.Condition)r.ReadByte(); p.ConditionDays = r.ReadInt32(); p.Gp = r.ReadInt32(); p.Hospital = r.ReadInt32(); p.DischargeDay = r.ReadInt32();
                p.PregnantDue = r.ReadInt32(); p.ArrivedDay = r.ReadInt32(); p.AwayUntil = r.ReadInt32(); p.Happiness = r.ReadSingle(); p.GriefDays = r.ReadInt32(); p.CrimeVictimDays = r.ReadInt32();
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++) p.Log(r.ReadInt32(), r.ReadString());
            }
            int sc = r.ReadInt32();
            for (int i = 0; i < sc; i++)
            {
                var st = city.Services.State(zm.Buildings[r.ReadInt32()]);
                st.Plots = r.ReadInt32(); st.Rating = r.ReadString(); st.Score = r.ReadSingle(); st.NextInspection = r.ReadInt32();
                st.Served = r.ReadInt32(); st.Births = r.ReadInt32(); st.Incidents = r.ReadInt32(); st.ResponseTotal = r.ReadDouble(); st.ResponseCount = r.ReadInt32();
            }
            int newsCount = r.ReadInt32();
            for (int i = 0; i < newsCount; i++) city.NewsLog.Add((r.ReadDouble(), r.ReadString()));
            var counters = new int[r.ReadInt32()]; for (int i = 0; i < counters.Length; i++) counters[i] = r.ReadInt32();
            city.Counters = counters;
            var resp = new double[6]; for (int i = 0; i < 6; i++) resp[i] = r.ReadDouble();
            city.Emergency.ResponseTotals = resp;
            int waiting = r.ReadInt32();
            for (int i = 0; i < waiting; i++) pendingFunerals.Add(r.ReadInt32());
        }
        if (ver >= 3)
        {
            c.TaxiLicenceFee = r.ReadDouble(); c.TaxiLicences = r.ReadInt32(); c.TaxiFareCap = r.ReadDouble(); c.ParkingCharge = r.ReadDouble(); c.ConcessionRate = r.ReadDouble();
            foreach (var m in c.History.Append(c.Current))
            {
                m.Grants = r.ReadDouble(); m.UtilityBills = r.ReadDouble(); m.ServiceBuilding = r.ReadDouble(); m.Funerals = r.ReadDouble();
                m.Fares = r.ReadDouble(); m.ParkingFees = r.ReadDouble(); m.TaxiLicences = r.ReadDouble(); m.Concessions = r.ReadDouble(); m.FleetCosts = r.ReadDouble();
                int nu = r.ReadInt32();
                for (int i = 0; i < nu; i++) { double u = r.ReadDouble(); if (i < m.ServiceUpkeep.Length) m.ServiceUpkeep[i] = u; }
            }
            foreach (var id in RList(r)) net.Segments[id].Tram = true;
            int fp = r.ReadInt32();
            for (int i = 0; i < fp; i++)
            {
                bool alive = r.ReadBoolean();
                var curve = new CubicBezier(RV(r), RV(r), RV(r), RV(r));
                city.Walk.Paths.Add(new Transport.Footpath { Id = i, Alive = alive, Curve = curve, Line = Polyline.FromCurve(curve, 2f) });
            }
            city.Walk.Version++;
            var tr = city.Transit;
            int nst = r.ReadInt32();
            for (int i = 0; i < nst; i++)
            {
                var st = new Transport.Stop { Id = i, Alive = r.ReadBoolean(), Kind = (Transport.StopKind)r.ReadByte(), Seg = r.ReadInt32(), S = r.ReadSingle(), Pos = RV(r), Name = r.ReadString(), BoardedTotal = r.ReadInt32(), RankSpaces = r.ReadInt32() };
                tr.Stops.Add(st);
            }
            int nl = r.ReadInt32();
            for (int i = 0; i < nl; i++)
            {
                var l = new Transport.Line { Id = i, Alive = r.ReadBoolean(), Name = r.ReadString(), Mode = (Transport.TransitMode)r.ReadByte(), Color = r.ReadInt32() };
                l.Stops.AddRange(RList(r));
                l.Circular = r.ReadBoolean();
                for (int k = 0; k < 4; k++) l.Headway[k] = r.ReadSingle();
                l.Vehicles = r.ReadInt32(); l.Fare = r.ReadSingle(); l.DoubleDeckers = r.ReadBoolean();
                int np = r.ReadInt32();
                l.LegTime = new float[np][];
                for (int k = 0; k < np; k++) { l.LegTime[k] = new float[r.ReadInt32()]; for (int q = 0; q < l.LegTime[k].Length; q++) l.LegTime[k][q] = r.ReadSingle(); }
                tr.Lines.Add(l);
            }
            tr.Version++;
        }
        if (ver >= 4) SaveV4.Read(city, r);
        if (ver >= 5) SaveV5.Read(city, r); else SaveV5.Upgrade(city);
        if (ver >= 6) SaveV6.Read(city, r);
        if (ver >= 7) SaveV7.Read(city, r);
        if (ver >= 8) SaveV8.Read(city, r);
        if (ver >= 9) SaveV9.Read(city, r);

        city.RefreshNetwork();
        city.SyncClockMarkers();
        city.AfterLoad();
        pop.AfterLoad();
        city.Transit.AfterLoad();
        city.Taxis.AfterLoad();
        // people who died but weren't yet laid to rest: the funeral director starts again from collection
        foreach (var pid in pendingFunerals) city.DeathCare.Restart(pop.Persons[pid]);
        if (ver >= 4)
        {
            SaveV4.Finish(city);
            city.Market.AfterLoad(); city.Freight.AfterLoad(); city.Justice.AfterLoad();
            city.Land.Recalculate();
            city.Housing.Recount();
            city.Justice.Stats(city.Clock.Day, false);
            var alive = pop.Persons.Where(q => q.Alive).ToList();
            if (alive.Count > 0) city.Life.AvgHappiness = alive.Average(q => q.Happiness);
        }
        else city.Settle();
        city.UpdateDemand();
        city.RefreshForecast();
        return city;
    }

    static void W(BinaryWriter w, Vector2 v) { w.Write(v.X); w.Write(v.Y); }
    static Vector2 RV(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle());
    static void WList(BinaryWriter w, List<int> l) { w.Write(l.Count); foreach (var x in l) w.Write(x); }
    static List<int> RList(BinaryReader r) { int n = r.ReadInt32(); var l = new List<int>(n); for (int i = 0; i < n; i++) l.Add(r.ReadInt32()); return l; }
}
