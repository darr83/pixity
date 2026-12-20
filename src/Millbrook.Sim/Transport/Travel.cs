using System.Numerics;
using Millbrook.Core;
using Millbrook.People;
using Millbrook.Zoning;

namespace Millbrook.Transport;

public enum LegKind : byte { Walk, Drive, Cycle, Lift, Ride, Taxi, Delay }

/// <summary>One step of a trip: walk to the stop, ride the 7 to Market Place, drive to the car park…</summary>
public sealed class Leg
{
    public LegKind Kind;
    public Spot From, To;
    public int FromBuilding = -1, ToBuilding = -1;
    public int Line = -1, Pattern, BoardStop = -1, AlightStop = -1;
    public double Seconds;        // abstract legs
    public double Fee;            // parking
    public bool OnStreet;
    public int BaySeg = -1;       // parked in a marked bay on this road
}

/// <summary>
/// How sims get about. For each trip it prices every way they could go (time × value of time +
/// money + discomfort), picks one with a logit model so choices vary like real people, then runs
/// the trip leg by leg: walkers on the pavements, cars in traffic, riders at stops, cabs on call.
/// </summary>
public sealed class Travel
{
    readonly City _c;
    public readonly Pedestrians Peds = new();
    readonly PriorityQueue<(int trip, byte kind), double> _events = new();
    const byte EvLegDone = 0, EvRetrySpawn = 1;

    public const float Mu = 0.9f;         // logit scale (£): smaller = everyone picks the cheapest
    public const float CycleSpeed = 4.3f;
    public const float BikeLaneBoost = 1.2f;
    public double BikeLaneMetresToday;
    public long Choices, WalkRoutes;
    public Action<string> Debug;
    public readonly int[] ModeToday = new int[8];

    public Travel(City c)
    {
        _c = c;
    }

    /// <summary>Hooks up to the transit and taxi systems (call after they exist).</summary>
    public void Attach()
    {
        _c.Transit.Alighted += t => LegDone(t);
        _c.Transit.GaveUp += t => Replan(t, "gave up waiting");
        _c.Taxis.Dropped += (t, fare) => { if (_c.Pop.Trips.TryGetValue(t, out var trip)) trip.Fare += fare; LegDone(t); };
        _c.Taxis.Failed += t => Replan(t, "taxi didn't come");
    }

    // ---------------------------------------------------------------- choosing

    record struct Option(TravelMode Mode, double Cost, double Seconds, Journey Journey);

    /// <summary>
    /// The discomfort (£) of cycling this trip, or null if the person won't cycle. Keen cyclists
    /// (about one in eight) always consider it and like bike lanes; as many again will cycle only
    /// where bike lanes cover a good share of the roads at both ends.
    /// </summary>
    public double? CycleDiscomfort(Person p, Building from, Building to)
    {
        if (p.Age < 11 || p.Age > 70) return null;
        int keen = p.Traits & 0x0F;
        if (keen >= 4) return null;
        float cover = _c.Roads.BikeLaneMetres > 0 ? (_c.Roads.BikeCover(from.Centre) + _c.Roads.BikeCover(to.Centre)) * 0.5f : 0;
        if (keen < 2) return 0.8 - 0.4 * cover;
        if (cover < 0.25f) return null;
        return 0.8 + 1.2 * (1 - cover);
    }

    static double ValueOfTime(Person p) => p.Age < 17 ? 0.08 : p.Retired ? 0.10 : 0.17; // £ per minute

    /// <summary>Plans and starts a trip. The person has already left 'from'.</summary>
    public void Begin(Trip trip, Person p, Household hh, Building from, Building to, double now)
    {
        Choices++;
        if (_c.Settings.FastForward) { Abstract(trip, p, hh, from, to, now); return; }
        var walk = _c.Walk;
        var fromDoor = walk.Door(from); var toDoor = walk.Door(to);
        float d = Vector2.Distance(from.Centre, to.Centre);
        float walkM = d * 1.3f;
        double vot = ValueOfTime(p);
        var opts = new List<Option>(6);

        // young children are taken to school by car if a parent can
        bool carNear = hh.HasCar && hh.CarAt >= 0 && (hh.CarAt == from.Id || Vector2.Distance(_c.Zones.Buildings[hh.CarAt].Centre, from.Centre) < 600);
        if (!p.IsAdult && p.Age < 11 && trip.Purpose == Purpose.School && hh.HasCar && hh.CarAt == from.Id && d > 500 && _c.Rng.Chance(0.6))
        {
            trip.Escort = true;
            _c.Pop.Today.SchoolRuns++;
            BuildCar(trip, hh, from, to, fromDoor, toDoor);
            Go(trip, TravelMode.Car, now, d * 1.35 / 8.5);
            return;
        }

        // walking: fine for short hops, tiring beyond a mile or so
        double walkT = walkM / WalkNetwork.Speed;
        double walkCost = (walkT / 60 * vot * 1.2 + Math.Max(0, walkM - 1200) / 1000 * 2.0) * _c.Weather.WalkFactor;
        if (p.Age < 8 && walkM > 1200) walkCost += 3;
        opts.Add(new Option(TravelMode.Walk, walkCost, walkT, null));

        if (d < 8000 && d > 300 && CycleDiscomfort(p, from, to) is double bikeCost)
        {
            double t = d * 1.25 / CycleSpeed + 90;
            opts.Add(new Option(TravelMode.Cycle, (t / 60 * vot + bikeCost) * _c.Weather.CycleFactor, t, null));
        }

        bool canDrive = p.IsAdult && carNear && d > 300;
        if (canDrive)
        {
            var car = _c.Zones.Buildings[hh.CarAt];
            double t = d * 1.35 / 8.5 + 30;
            if (car.Id != from.Id) t += Vector2.Distance(car.Centre, from.Centre) * 1.3 / WalkNetwork.Speed;
            var (ps, money) = _c.Parking.Expect(to, hh.Id);
            t += ps;
            money += d * 1.35 / 1000 * 0.18; // fuel and wear
            opts.Add(new Option(TravelMode.Car, t / 60 * vot + money, t, null));
        }

        if (walkM > 500 && _c.Transit.Planner.HasService)
        {
            var j = _c.Transit.Planner.Plan(fromDoor.Pos, toDoor.Pos, now);
            if (j != null && j.Duration < walkT * 1.1)
            {
                double fare = 0;
                foreach (var lg in j.Legs) if (lg.Ride) fare += FareFor(_c.Transit.Lines[lg.Line].Fare, p);
                double weighted = j.Duration + j.WaitSeconds * 0.5 + j.WalkMetres / WalkNetwork.Speed * 0.5;
                double cost = weighted / 60 * vot + fare + (j.Rides - 1) * 0.6 + 0.4 - p.TransitTaste * 0.4;
                var mode = j.Legs.Any(l => l.Ride && _c.Transit.Lines[l.Line].Mode == TransitMode.Train) ? TravelMode.Train
                    : j.Legs.First(l => l.Ride).Line is int li && _c.Transit.Lines[li].Mode == TransitMode.Tram ? TravelMode.Tram : TravelMode.Bus;
                opts.Add(new Option(mode, cost, j.Duration, j));
            }
        }

        if (d > 600 && p.Age >= 12)
        {
            double wait = _c.Taxis.EstimateWait(from.Centre);
            if (wait >= 0 && wait < 900)
            {
                double ride = d * 1.35 / 8.5 + 30;
                double fare = _c.Taxis.Fare(d * 1.35f, ride, now);
                double cost = (wait + ride) / 60 * vot + fare + 0.5;
                opts.Add(new Option(TravelMode.Taxi, cost, wait + ride, null));
            }
        }

        // a lift: parents ferry children; adults without a car sometimes get one from family or friends
        if (d > 1000 && !canDrive)
        {
            bool kid = !p.IsAdult && hh.HasCar && hh.CarAt == from.Id;
            if (kid || _c.Rng.Chance(hh.HasCar ? 0.5 : 0.25))
            {
                double t = d * 1.35 / 8.5 + (kid ? 120 : 300);
                opts.Add(new Option(TravelMode.Lift, t / 60 * vot + (kid ? 1.5 : 4.0), t, null));
            }
        }

        if (Debug != null && trip.Purpose == Purpose.Work) Debug($"{p.Age} car={hh.HasCar} near={carNear} d={d:F0} | " + string.Join(" ", opts.Select(o => $"{o.Mode}:{o.Cost:F1}/{o.Seconds / 60:F0}m")));
        // logit choice
        double minCost = opts.Min(o => o.Cost);
        double sum = 0;
        var w = new double[opts.Count];
        for (int i = 0; i < opts.Count; i++) { w[i] = Math.Exp(-(opts[i].Cost - minCost) / Mu); sum += w[i]; }
        double r = _c.Rng.NextDouble() * sum;
        int pick = 0;
        for (; pick < opts.Count - 1; pick++) { r -= w[pick]; if (r <= 0) break; }
        var o = opts[pick];

        switch (o.Mode)
        {
            case TravelMode.Walk: trip.Legs.Add(new Leg { Kind = LegKind.Walk, From = fromDoor, To = toDoor }); break;
            case TravelMode.Cycle: trip.Legs.Add(new Leg { Kind = LegKind.Cycle, From = fromDoor, To = toDoor }); break;
            case TravelMode.Car: BuildCar(trip, hh, from, to, fromDoor, toDoor); break;
            case TravelMode.Taxi: trip.Legs.Add(new Leg { Kind = LegKind.Taxi, From = fromDoor, To = toDoor }); break;
            case TravelMode.Lift: trip.Legs.Add(new Leg { Kind = LegKind.Lift, Seconds = o.Seconds }); break;
            default: BuildTransit(trip, o.Journey, fromDoor, toDoor); break;
        }
        Go(trip, o.Mode, now, o.Seconds);
    }

    /// <summary>Fast-forward: pick a sensible way to go and time the journey, without vehicles or walkers.</summary>
    void Abstract(Trip trip, Person p, Household hh, Building from, Building to, double now)
    {
        float d = Vector2.Distance(from.Centre, to.Centre);
        var rng = _c.Rng;
        TravelMode mode; double secs;
        bool car = hh.HasCar && p.IsAdult && (hh.CarAt == from.Id || hh.CarAt < 0 || hh.CarAt == hh.Home);
        if (!p.IsAdult && p.Age < 11 && hh.HasCar && d > 500 && trip.Purpose == Purpose.School && rng.Chance(0.6)) { mode = TravelMode.Lift; secs = d * 1.35 / 8.5 + 90; }
        else if (d < 900) { mode = TravelMode.Walk; secs = d * 1.3 / WalkNetwork.Speed; }
        else if (d < 5000 && CycleDiscomfort(p, from, to) != null && rng.Chance(0.45)) { mode = TravelMode.Cycle; secs = d * 1.25 / CycleSpeed + 60; }
        else if (car && rng.Chance(0.85)) { mode = TravelMode.Car; secs = d * 1.35 / 8.5 + 90; _c.Pop.Today.CarTrips++; }
        else if (d > 800 && _c.Transit.Planner.HasService && _c.Transit.Covered(from.Centre) && _c.Transit.Covered(to.Centre))
        {
            mode = TravelMode.Bus; secs = d * 1.3 / 5.5 + 420;
            var line = _c.Transit.Lines.FirstOrDefault(l => l.Alive && l.Ok);
            double fare = FareFor(line?.Fare ?? 2.0, p);
            trip.Fare += fare;
            if (fare > 0) _c.Council.TakeFare(fare); else _c.Council.PayConcession(_c.Council.ConcessionRate);
        }
        else if (d > 2500) { mode = TravelMode.Lift; secs = d * 1.35 / 8.5 + 300; }
        else { mode = TravelMode.Walk; secs = d * 1.3 / WalkNetwork.Speed; }
        trip.Legs.Add(new Leg { Kind = LegKind.Lift, Seconds = secs });
        Go(trip, mode, now, secs);
    }

    static double FareFor(double fare, Person p) => p.Age >= 66 ? 0 : p.Age < 16 ? fare * 0.5 : fare;

    void Go(Trip trip, TravelMode mode, double now, double planned)
    {
        trip.Mode = mode; trip.Planned = planned;
        ModeToday[(int)mode]++;
        var t = _c.Pop.Today;
        switch (mode)
        {
            case TravelMode.Walk: t.WalkTrips++; break;
            case TravelMode.Lift: t.LiftTrips++; break;
            case TravelMode.Bus: t.BusTrips++; break;
            case TravelMode.Tram: t.TramTrips++; break;
            case TravelMode.Train: t.TrainTrips++; break;
            case TravelMode.Taxi: t.TaxiTrips++; break;
            case TravelMode.Cycle: t.CycleTrips++; break;
        }
        trip.LegIdx = 0;
        StartLeg(trip, now);
    }

    void BuildCar(Trip trip, Household hh, Building from, Building to, Spot fromDoor, Spot toDoor)
    {
        var car = _c.Zones.Buildings[hh.CarAt >= 0 ? hh.CarAt : from.Id];
        if (car.Id != from.Id) trip.Legs.Add(new Leg { Kind = LegKind.Walk, From = fromDoor, To = _c.Walk.Door(car) });
        int park = _c.Parking.Choose(to, out bool onStreet, out double fee, out int bay, hh.Id);
        if (!onStreet) _c.Parking.Take(park);
        trip.Legs.Add(new Leg { Kind = LegKind.Drive, FromBuilding = car.Id, ToBuilding = park, OnStreet = onStreet, Fee = fee, BaySeg = bay });
        if (bay >= 0)
        {
            // a marked bay: park, then a short walk
            float walk = _c.Roads.Segments[bay].Center.Closest(to.Centre, out _);
            trip.Legs.Add(new Leg { Kind = LegKind.Delay, Seconds = 30 + walk * 1.3 / WalkNetwork.Speed });
        }
        else if (onStreet) trip.Legs.Add(new Leg { Kind = LegKind.Delay, Seconds = 120 + _c.Rng.Range(0, 300) }); // circling, then a short walk
        else if (park != to.Id) trip.Legs.Add(new Leg { Kind = LegKind.Walk, From = _c.Walk.Door(_c.Zones.Buildings[park]), To = toDoor });
    }

    void BuildTransit(Trip trip, Journey j, Spot fromDoor, Spot toDoor)
    {
        var stops = _c.Transit.Stops;
        foreach (var lg in j.Legs)
        {
            if (lg.Ride)
            {
                trip.Legs.Add(new Leg { Kind = LegKind.Ride, Line = lg.Line, Pattern = lg.Pattern, BoardStop = lg.FromStop, AlightStop = lg.ToStop });
                continue;
            }
            var a = lg.FromStop < 0 ? fromDoor : StopSpot(stops[lg.FromStop]);
            var b = lg.ToStop < 0 ? toDoor : StopSpot(stops[lg.ToStop]);
            trip.Legs.Add(new Leg { Kind = LegKind.Walk, From = a, To = b });
        }
    }

    static Spot StopSpot(Stop s) => new(s.Pos, s.Seg, s.S);

    // ---------------------------------------------------------------- running legs

    void StartLeg(Trip trip, double now)
    {
        if (trip.LegIdx >= trip.Legs.Count) { Finish(trip); return; }
        var leg = trip.Legs[trip.LegIdx];
        trip.LegStart = now;
        var p = trip.Person >= 0 ? _c.Pop.Persons[trip.Person] : null;
        switch (leg.Kind)
        {
            case LegKind.Walk:
            case LegKind.Cycle:
            {
                WalkRoutes++;
                bool bike = leg.Kind == LegKind.Cycle;
                var path = _c.Walk.Route(leg.From, leg.To, out float len, bike, out float bikeM);
                float speed = bike ? CycleSpeed
                            : WalkNetwork.Speed * (p == null ? 1 : p.Age < 12 ? 1.1f : p.Age > 75 ? 0.8f : 0.92f + (p.Traits & 7) * 0.025f);
                // bike lanes are quicker to ride: no weaving round parked cars or waiting behind traffic
                float secs = bike ? (len - bikeM) / CycleSpeed + bikeM / (CycleSpeed * BikeLaneBoost) : len / speed;
                if (bike) BikeLaneMetresToday += bikeM;
                if (p != null)
                {
                    trip.Walker = Peds.Add(path, now, path.Length / Math.Max(1, secs), trip.Person, (byte)(bike ? 255 : p.Traits % 12));
                    secs += Peds.All[trip.Walker].Extra; // waiting for the green man
                }
                Schedule(now + secs, trip.Id, EvLegDone);
                break;
            }
            case LegKind.Drive: SpawnCar(trip, now); break;
            case LegKind.Ride:
            {
                var l = _c.Transit.Lines[leg.Line];
                if (!l.Alive || !l.Ok || !_c.Transit.Stops[leg.BoardStop].Alive) { Replan(trip.Id, "line not running"); return; }
                float headway = TransitSystem.HeadwayAt(l, now % 86400, GameClock.Epoch.AddDays(_c.Clock.Day).DayOfWeek);
                float patience = (float)Math.Max(900, headway * 60 * 2.2);
                _c.Transit.Wait(trip.Id, trip.Person, leg.Line, leg.Pattern, leg.BoardStop, leg.AlightStop, now, patience);
                trip.Fare += p != null ? FareFor(l.Fare, p) : l.Fare;
                break;
            }
            case LegKind.Taxi:
                if (!_c.Taxis.Request(trip.Id, leg.From, leg.To, now)) Replan(trip.Id, "no taxi free");
                break;
            default:
                Schedule(now + Math.Max(1, leg.Seconds), trip.Id, EvLegDone);
                break;
        }
    }

    void SpawnCar(Trip trip, double now)
    {
        var leg = trip.Legs[trip.LegIdx];
        var zm = _c.Zones;
        var from = zm.Buildings[leg.FromBuilding]; var to = zm.Buildings[leg.ToBuilding];
        var hh = _c.Pop.Households[trip.Household];
        var route = _c.Router.Route(from.Seg, from.CentreS, to.Seg, to.CentreS, out double est);
        if (route == null) { CarFallback(trip, hh, from, to, now); return; }
        int vid = _c.Traffic.Spawn(route, from.CentreS, to.Seg, to.CentreS, trip.Id, (int)(Rng.Hash(hh.Id) % 8));
        if (vid < 0)
        {
            if (++trip.SpawnTries > 12) CarFallback(trip, hh, from, to, now);
            else Schedule(now + 8 + _c.Rng.Range(0, 8), trip.Id, EvRetrySpawn);
            return;
        }
        if (hh.CarCounted) { _c.Parking.Release(hh.CarAt); hh.CarCounted = false; }
        if (hh.CarBay >= 0) { _c.Parking.ReleaseBay(hh.CarBay); hh.CarBay = -1; }
        hh.CarAt = -1;
        trip.Vehicle = vid;
        if (!trip.Ghost) _c.Pop.Today.CarTrips++;
    }

    /// <summary>The car can't get out (no route or the road is blocked solid): go some other way.</summary>
    void CarFallback(Trip trip, Household hh, Building from, Building to, double now)
    {
        var leg = trip.Legs[trip.LegIdx];
        if (!leg.OnStreet) _c.Parking.Release(leg.ToBuilding);
        if (leg.BaySeg >= 0) _c.Parking.ReleaseBay(leg.BaySeg);
        if (trip.Ghost) { _c.Pop.Trips.Remove(trip.Id); return; }
        // the car stays put; the person gets there another way
        trip.Legs.RemoveRange(trip.LegIdx, trip.Legs.Count - trip.LegIdx);
        var dest = _c.Zones.Buildings[trip.To];
        trip.Legs.Add(new Leg { Kind = LegKind.Lift, Seconds = Vector2.Distance(from.Centre, dest.Centre) * 1.3 / 8.0 + 480 });
        StartLeg(trip, now);
    }

    /// <summary>Traffic reports a private car (or ghost car) has arrived or given up.</summary>
    public void OnCarEnded(int tripId, bool ok)
    {
        if (!ok) _c.Pop.Today.CarFailed++;
        if (!_c.Pop.Trips.TryGetValue(tripId, out var trip)) return;
        var leg = trip.Legs.Count > trip.LegIdx ? trip.Legs[trip.LegIdx] : null;
        var hh = _c.Pop.Households[trip.Household];
        trip.Vehicle = -1;
        if (leg != null)
        {
            // the car is parked where it stopped (a failed trip leaves it at the destination too)
            hh.CarAt = leg.ToBuilding;
            hh.CarBay = leg.BaySeg;
            hh.CarCounted = !leg.OnStreet && _c.Zones.Buildings[leg.ToBuilding].Homes == 0;
            if (!hh.CarCounted && !leg.OnStreet) _c.Parking.Release(leg.ToBuilding);
            if (leg.Fee > 0) { _c.Council.TakeParking(leg.Fee); trip.Fare += leg.Fee; }
        }
        LegDone(tripId);
    }

    void LegDone(int tripId)
    {
        if (!_c.Pop.Trips.TryGetValue(tripId, out var trip)) return;
        if (trip.Walker >= 0) { Peds.Remove(trip.Walker); trip.Walker = -1; }
        trip.LegIdx++;
        StartLeg(trip, _c.Clock.Seconds);
    }

    void Finish(Trip trip)
    {
        if (trip.Ghost)
        {
            _c.Pop.Trips.Remove(trip.Id);
            return;
        }
        var hh = _c.Pop.Households[trip.Household];
        if (trip.Escort && hh.CarAt == trip.To)
        {
            // the parent drives the car back home
            var ghost = _c.Pop.NewGhostTrip(hh, trip.To, hh.Home, trip.Person);
            ghost.Legs.Add(new Leg { Kind = LegKind.Drive, FromBuilding = trip.To, ToBuilding = hh.Home });
            ghost.LegIdx = 0;
            StartLeg(ghost, _c.Clock.Seconds);
        }
        if (trip.Fare > 0) hh.Fares += (float)trip.Fare;
        _c.Pop.CompleteTrip(trip.Id);
    }

    /// <summary>Something went wrong mid-trip: carry on from wherever they are, on foot, by taxi or a lift.</summary>
    void Replan(int tripId, string why)
    {
        if (!_c.Pop.Trips.TryGetValue(tripId, out var trip)) return;
        if (trip.Walker >= 0) { Peds.Remove(trip.Walker); trip.Walker = -1; }
        _c.Transit.DropRider(tripId, false);
        _c.Pop.Today.TransitGaveUp += trip.Legs.Count > trip.LegIdx && trip.Legs[trip.LegIdx].Kind == LegKind.Ride ? 1 : 0;
        trip.Replanned = true;
        var dest = _c.Zones.Buildings[trip.To];
        var toDoor = _c.Walk.Door(dest);
        Spot here = trip.Legs.Count > trip.LegIdx ? trip.Legs[trip.LegIdx].From : toDoor;
        var leg = trip.Legs.Count > trip.LegIdx ? trip.Legs[trip.LegIdx] : null;
        if (leg != null && leg.Kind == LegKind.Ride) here = StopSpot(_c.Transit.Stops[leg.BoardStop]);
        if (here.Seg < 0) here = toDoor;
        trip.Legs.RemoveRange(trip.LegIdx, trip.Legs.Count - trip.LegIdx);
        float d = Vector2.Distance(here.Pos, toDoor.Pos);
        if (d < 2500) trip.Legs.Add(new Leg { Kind = LegKind.Walk, From = here, To = toDoor });
        else trip.Legs.Add(new Leg { Kind = LegKind.Lift, Seconds = d * 1.3 / 8.0 + 600 });
        StartLeg(trip, _c.Clock.Seconds);
    }

    // ---------------------------------------------------------------- events

    void Schedule(double when, int trip, byte kind) => _events.Enqueue((trip, kind), when);

    public void Process(double now)
    {
        while (_events.TryPeek(out var e, out double t) && t <= now)
        {
            _events.Dequeue();
            if (!_c.Pop.Trips.TryGetValue(e.trip, out var trip)) continue;
            if (e.kind == EvLegDone) LegDone(e.trip);
            else if (e.kind == EvRetrySpawn) SpawnCar(trip, now);
        }
    }

    public void NewDay() { Array.Clear(ModeToday); BikeLaneMetresToday = 0; }

    /// <summary>After loading a save nobody is mid-trip, so walkers and timers are cleared.</summary>
    public void Clear()
    {
        Peds.Clear();
        _events.Clear();
    }
}
