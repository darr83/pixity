using System.Numerics;
using Millbrook.Core;
using Millbrook.Zoning;

namespace Millbrook.People;

/// <summary>
/// Everyone in the city: households moving in, job matching, daily plans and real trips.
/// A car trip becomes a vehicle in the traffic sim; walking and lifts take a timed abstract trip
/// until the walking network and public transport arrive in Phase 4.
/// </summary>
public sealed class Population
{
    public readonly List<Person> Persons = new();
    public readonly List<Household> Households = new();
    public readonly Dictionary<int, Trip> Trips = new();
    int _nextTrip = 1;

    struct Ev { public int Person; public byte Kind; public int Target; public byte Purpose; public int Trip; }
    const byte EvDepart = 0, EvArrive = 1, EvRetrySpawn = 2;
    readonly PriorityQueue<Ev, double> _events = new();

    readonly City _city;
    Rng Rng => _city.Rng;

    // daily statistics (for the gate tests and the UI)
    public sealed class DayStats
    {
        public int Day;
        public int WorkExpected, WorkArrived, WorkLate;
        public int CarTrips, WalkTrips, LiftTrips, CarFailed, Departures;
        public double CommuteSeconds;
        public int SchoolExpected, SchoolArrived, SchoolRuns, DoctorVisits, Births, Deaths;
    }
    public DayStats Today = new();
    public readonly List<DayStats> History = new();

    public Population(City city) { _city = city; }

    /// <summary>Raised when someone arrives somewhere (services use it for appointments and admissions).</summary>
    public event Action<Person, Trip> Arrived;
    public event Action<Person> Birthday;

    public int Count => _alive;
    int _alive;
    public int Employed => Persons.Count(p => p.Alive && p.Job >= 0);
    public int Unemployed => Persons.Count(p => p.Available && p.Job < 0 && p.IsWorkingAge && !IsStudent(p));
    static bool IsStudent(Person p) => p.School >= 0 || p.AwayUntil >= 0;

    // ---------------------------------------------------------------- moving in

    /// <summary>Creates a household and moves it into a building with a free home.</summary>
    public Household MoveIn(Building home)
    {
        var hh = new Household { Id = Households.Count, Home = home.Id, MovedInDay = _city.Clock.Day };
        Households.Add(hh);
        bool social = home.Tenure == Tenure.Social;
        bool flat = home.Style is Style.Flats or Style.Shops;
        int kind = Rng.Next(100);
        // household shapes: single, couple, family, older couple/single
        int adults, kids; bool older = false;
        if (kind < (flat ? 42 : 26)) { adults = 1; kids = social && Rng.Chance(0.3) ? Rng.Range(1, 3) : 0; }
        else if (kind < (flat ? 75 : 52)) { adults = 2; kids = 0; }
        else if (kind < 90) { adults = 2; kids = Rng.Range(1, flat ? 3 : 4); }
        else { adults = Rng.Range(1, 3); kids = 0; older = true; }

        ushort surname = (ushort)Rng.Next(Names.LastCount);
        int baseAge = older ? Rng.Range(67, 85) : kids > 0 ? Rng.Range(24, 52) : Rng.Range(21, 55);
        for (int i = 0; i < adults; i++)
        {
            bool female = adults == 2 ? i == 1 ^ Rng.Chance(0.1) : Rng.Chance(0.5);
            int age = Math.Clamp(baseAge + Rng.Range(-4, 5), 18, 95);
            if (i == 1 && Rng.Chance(0.15)) surname = (ushort)Rng.Next(Names.LastCount);
            AddPerson(hh, (byte)age, female, surname, RollEdu(social, age), home.Id);
        }
        for (int i = 0; i < kids; i++)
        {
            // children were born when the parents were 20–38, so ages spread evenly up to 17
            int oldest = Math.Clamp(baseAge - 20, 0, 17), youngest = Math.Clamp(baseAge - 38, 0, oldest);
            int age = Rng.Range(youngest, oldest + 1);
            var kid = AddPerson(hh, (byte)age, Rng.Chance(0.5), surname, (byte)(age >= 16 ? 1 : 0), home.Id);
            kid.Attainment = Math.Clamp((age - 4) * Rng.Range(3.2f, 5.6f), 0, 95);
        }
        hh.HasCar = Rng.Chance(social ? 0.5 : 0.82) && hh.Members.Any(m => Persons[m].IsAdult);
        hh.CarAt = home.Id;
        hh.Savings = social ? Rng.Range(200, 3000) : Rng.Range(2000, 30000);
        home.Households.Add(hh.Id);
        return hh;
    }

    byte RollEdu(bool social, int age)
    {
        int r = Rng.Next(100);
        if (social) return (byte)(r < 22 ? 0 : r < 62 ? 1 : r < 80 ? 2 : r < 92 ? 3 : 4);
        return (byte)(r < 6 ? 0 : r < 28 ? 1 : r < 48 ? 2 : r < 62 ? 3 : 4);
    }

    Person AddPerson(Household hh, byte age, bool female, ushort surname, byte edu, int home)
    {
        var p = new Person
        {
            Id = Persons.Count, Age = age, Female = female, Household = hh.Id, Edu = edu,
            First = (ushort)Rng.Next(Names.FirstCount(female)), Last = surname,
            Location = home, Activity = Activity.Home, Traits = (byte)Rng.Next(256),
            BirthDay = _city.Clock.Day - age * 365 - Rng.Next(365), ArrivedDay = _city.Clock.Day,
        };
        p.Health = Math.Clamp(92 - Math.Max(0, age - 35) * 0.5f + Rng.Range(-8, 6), 20, 100);
        Persons.Add(p);
        hh.Members.Add(p.Id);
        _alive++;
        p.Log(_city.Clock.Day, $"Moved to Millbrook aged {age}");
        return p;
    }

    /// <summary>A baby joins a household (born at 'place').</summary>
    public Person AddBaby(Household hh, Person mother, int place)
    {
        var p = new Person
        {
            Id = Persons.Count, Age = 0, Female = Rng.Chance(0.49), Household = hh.Id,
            Last = mother.Last, Location = place, Activity = Activity.Home, Traits = (byte)Rng.Next(256),
            BirthDay = _city.Clock.Day, Health = 95, Happiness = 80,
        };
        p.First = (ushort)Rng.Next(Names.FirstCount(p.Female));
        Persons.Add(p);
        hh.Members.Add(p.Id);
        _alive++;
        Today.Births++;
        return p;
    }

    /// <summary>Marks a person as dead (death care takes it from here).</summary>
    public void MarkDead(Person p)
    {
        if (!p.Alive) return;
        p.Alive = false; p.Dead = true; p.DeathDay = _city.Clock.Day;
        if (p.Job >= 0) Fire(p);
        _alive--;
        Today.Deaths++;
        var hh = Households[p.Household];
        if (hh.Members.All(m => !Persons[m].Alive))
        {
            hh.Alive = false;
            if (hh.Home >= 0) _city.Zones.Buildings[hh.Home].Households.Remove(hh.Id);
        }
    }

    /// <summary>Moves one person into another household (moving in with a partner).</summary>
    public void JoinHousehold(Person p, Household to)
    {
        var from = Households[p.Household];
        from.Members.Remove(p.Id);
        to.Members.Add(p.Id);
        p.Household = to.Id;
        if (from.HasCar && from.Members.All(m => !Persons[m].IsAdult || !Persons[m].Alive)) { to.HasCar = true; from.HasCar = false; }
        if (from.Members.All(m => !Persons[m].Alive))
        {
            from.Alive = false;
            if (from.Home >= 0) _city.Zones.Buildings[from.Home].Households.Remove(from.Id);
        }
        to.Savings += from.Alive ? 0 : from.Savings;
    }

    /// <summary>A grown-up child (or someone splitting up) sets up their own home.</summary>
    public Household NewHomeFor(Person p, Building home)
    {
        var hh = new Household { Id = Households.Count, Home = home.Id, MovedInDay = _city.Clock.Day, Savings = 1500 };
        Households.Add(hh);
        home.Households.Add(hh.Id);
        var old = Households[p.Household];
        old.Members.Remove(p.Id);
        hh.Members.Add(p.Id);
        p.Household = hh.Id;
        hh.HasCar = p.Wage > 1900 && Rng.Chance(0.6);
        hh.CarAt = home.Id;
        return hh;
    }

    /// <summary>Sends someone somewhere at a given time (used by services for appointments).</summary>
    public void GoTo(int pid, int target, Purpose purpose, double when) => Schedule(when, pid, EvDepart, target, purpose);

    public void MoveOut(Household hh)
    {
        if (!hh.Alive) return;
        hh.Alive = false;
        var zm = _city.Zones;
        if (hh.Home >= 0) zm.Buildings[hh.Home].Households.Remove(hh.Id);
        foreach (var m in hh.Members)
        {
            var p = Persons[m];
            if (!p.Alive) continue;
            if (p.Job >= 0) zm.Buildings[p.Job].Workers.Remove(p.Id);
            p.Job = -1;
            _city.OnPersonLeaves(p);
            p.Alive = false;
            _alive--;
        }
    }

    // ---------------------------------------------------------------- jobs

    /// <summary>Matches job seekers to vacancies, preferring nearby jobs that fit their qualifications.</summary>
    public int MatchJobs()
    {
        var zm = _city.Zones;
        var vac = zm.Buildings.Where(b => b.Alive && b.VacantJobs > 0).ToList();
        if (vac.Count == 0) return 0;
        var free = vac.ToDictionary(b => b.Id, b => b.VacantJobs);
        int hired = 0;
        foreach (var p in Persons)
        {
            if (!p.Available || p.Job >= 0 || !p.IsWorkingAge || p.School >= 0) continue;
            if (p.Age < 18 && p.Attainment >= 30) continue; // staying on at sixth form
            if (p.Age >= 64 && Rng.Chance(0.5)) continue;
            var hh = Households[p.Household];
            if (hh.Home < 0) continue;
            var home = zm.Buildings[hh.Home].Centre;
            Building best = null; float bestScore = float.MaxValue;
            foreach (var b in vac)
            {
                if (free[b.Id] <= 0) continue;
                if (p.Edu < b.MinEdu) continue;
                float d = Vector2.Distance(home, b.Centre);
                float score = d + (b.MinEdu < p.Edu - 1 ? 400 : 0) + Rng.Range(0, 300);
                if (score < bestScore) { bestScore = score; best = b; }
            }
            if (best == null) continue;
            Hire(p, best);
            free[best.Id]--;
            hired++;
        }
        hired += PublicSectorMoves(vac, free);
        return hired;
    }

    /// <summary>Public services recruit from people already in work: each day a share of a service's
    /// vacancies is filled by qualified locals who leave a private-sector job (which then gets advertised).</summary>
    int PublicSectorMoves(List<Building> vac, Dictionary<int, int> free)
    {
        var zm = _city.Zones; int moved = 0;
        foreach (var b in vac)
        {
            if (!b.IsService || free[b.Id] <= 0) continue;
            int want = Math.Max(1, (int)Math.Ceiling(free[b.Id] * 0.25));
            var cands = Persons.Where(p => p.Alive && p.Available && p.Job >= 0 && p.Edu >= b.MinEdu && p.Age < 64
                                           && !zm.Buildings[p.Job].IsService && Households[p.Household].Home >= 0)
                               .OrderBy(p => Vector2.Distance(zm.Buildings[Households[p.Household].Home].Centre, b.Centre) + Rng.Range(0, 600))
                               .Take(want).ToList();
            foreach (var p in cands) { Fire(p); Hire(p, b); free[b.Id]--; moved++; }
        }
        return moved;
    }

    void Hire(Person p, Building b)
    {
        p.Job = b.Id;
        b.Workers.Add(p.Id);
        p.DaysUnemployed = 0;
        int start; int len = 480; byte off = (1 << (int)DayOfWeek.Saturday) | (1 << (int)DayOfWeek.Sunday);
        switch (b.Style)
        {
            case Style.Offices: start = 8 * 60 + 15 * Rng.Next(7); len = 510; break;
            case Style.Shops:
                start = Rng.Pick(new[] { 7 * 60, 8 * 60, 9 * 60, 10 * 60, 12 * 60 }); len = 450;
                int d1 = Rng.Next(7), d2 = (d1 + 1 + Rng.Next(5)) % 7; off = (byte)((1 << d1) | (1 << d2)); break;
            case Style.Factory: start = Rng.Pick(new[] { 6 * 60, 7 * 60, 7 * 60, 8 * 60, 14 * 60 }); break;
            case Style.Service:
            {
                var info = Services.ServiceInfo.Get(b.Service);
                if (info.Category == Services.ServiceCategory.Education) { start = 8 * 60; len = 510; }
                else if (info.AllDay)
                {
                    start = Rng.Pick(new[] { 7 * 60, 7 * 60, 15 * 60 }); len = 480;
                    int a1 = Rng.Next(7), a2 = (a1 + 1 + Rng.Next(5)) % 7; off = (byte)((1 << a1) | (1 << a2));
                }
                else { start = 8 * 60 + 30 * Rng.Next(2); len = 480; }
                p.Wage = 1700 + p.Edu * 480 + Rng.Range(-100, 200);
                break;
            }
            default: start = Rng.Pick(new[] { 6 * 60, 6 * 60, 8 * 60, 14 * 60 }); break;
        }
        p.ShiftStart = (short)start; p.ShiftLen = (short)len; p.DaysOff = off;
        if (b.Style != Style.Service) p.Wage = 1500 + p.Edu * 420 + Rng.Range(-150, 250);
        p.Log(_city.Clock.Day, b.IsService ? $"Started work at the {Services.ServiceInfo.Get(b.Service).Name.ToLower()}" : $"Started a job ({StyleInfo.Get(b.Style).Name.ToLower()})");
        p.CommuteEst = Vector2.Distance(_city.Zones.Buildings[Households[p.Household].Home].Centre, b.Centre) / 9f + 180;
    }

    public void Fire(Person p)
    {
        if (p.Job < 0) return;
        _city.Zones.Buildings[p.Job].Workers.Remove(p.Id);
        p.Job = -1;
    }

    // ---------------------------------------------------------------- daily plans

    /// <summary>Builds everyone's plan for the given day, from 'fromTime' onwards.</summary>
    public void PlanDay(int day, double fromTime)
    {
        var zm = _city.Zones;
        var dow = GameClock.Epoch.AddDays(day).DayOfWeek;
        bool weekend = dow is DayOfWeek.Saturday or DayOfWeek.Sunday;
        bool term = _city.Education.IsTermDay(day);
        double dayStart = day * 86400.0;
        var shops = zm.Buildings.Where(b => b.Alive && b.State == BuildState.Built && b.Style == Style.Shops).ToList();
        foreach (var p in Persons)
        {
            if (!p.Available) continue;
            var hh = Households[p.Household];
            if (hh.Home < 0) continue;
            bool sick = p.Condition is Services.Condition.Minor or Services.Condition.Serious or Services.Condition.Emergency;
            if (sick || p.PregnantDue >= 0 && p.PregnantDue - day < 14) continue; // off sick / about to give birth
            if (p.GriefDays > 24) continue;                                       // compassionate leave

            // school and college
            if (p.School >= 0 && term && p.Age >= 4)
            {
                var sch = zm.Buildings[p.School];
                if (sch.Alive && sch.State == BuildState.Built)
                {
                    double go = dayStart + Rng.Range(8.0f, 8.55f) * 3600;
                    if (go >= fromTime) { Schedule(go, p.Id, EvDepart, sch.Id, Purpose.School); Today.SchoolExpected++; }
                    double back = dayStart + (sch.Service == Services.ServiceType.College ? 16.0 : 15.25) * 3600 + Rng.Range(0, 1500);
                    if (back >= fromTime) Schedule(back, p.Id, EvDepart, hh.Home, Purpose.Home);
                }
                continue;
            }
            if (!p.IsAdult) continue;

            bool works = p.Job >= 0 && zm.Buildings[p.Job].State == BuildState.Built && (p.DaysOff & (1 << (int)dow)) == 0;
            if (works)
            {
                double shift = dayStart + p.ShiftStart * 60.0;
                double depart = shift - p.CommuteEst - 300 - Rng.Range(0, 420);
                if (depart >= fromTime)
                {
                    Schedule(depart, p.Id, EvDepart, p.Job, Purpose.Work);
                    Today.WorkExpected++;
                }
                double leave = shift + p.ShiftLen * 60.0 + Rng.Range(0, 600);
                if (leave >= fromTime)
                {
                    if (shops.Count > 0 && Rng.Chance(0.2))
                    {
                        var shop = NearShop(shops, zm.Buildings[p.Job].Centre);
                        Schedule(leave, p.Id, EvDepart, shop.Id, Purpose.Shop);
                        Schedule(leave + 1800 + Rng.Range(0, 1800) + p.CommuteEst, p.Id, EvDepart, hh.Home, Purpose.Home);
                    }
                    else Schedule(leave, p.Id, EvDepart, hh.Home, Purpose.Home);
                }
            }
            else if (shops.Count > 0 && Rng.Chance(weekend ? 0.45 : p.Job < 0 ? 0.5 : 0.15))
            {
                double go = dayStart + Rng.Range(9.5f, 16f) * 3600;
                if (go < fromTime) continue;
                var shop = NearShop(shops, zm.Buildings[hh.Home].Centre);
                Schedule(go, p.Id, EvDepart, shop.Id, Purpose.Shop);
                Schedule(go + 2700 + Rng.Range(0, 3600) + p.CommuteEst, p.Id, EvDepart, hh.Home, Purpose.Home);
            }
        }
    }

    Building NearShop(List<Building> shops, Vector2 from)
    {
        // a random choice among the closest few, so not everyone uses one shop
        var best = shops.OrderBy(s => Vector2.DistanceSquared(s.Centre, from)).Take(6).ToList();
        return best[Rng.Next(best.Count)];
    }

    void Schedule(double t, int person, byte kind, int target, Purpose purpose, int trip = -1)
        => _events.Enqueue(new Ev { Person = person, Kind = kind, Target = target, Purpose = (byte)purpose, Trip = trip }, t);

    // ---------------------------------------------------------------- running the day

    public void ProcessEvents(double now)
    {
        while (_events.TryPeek(out var ev, out double t) && t <= now)
        {
            _events.Dequeue();
            switch (ev.Kind)
            {
                case EvDepart: Depart(ev.Person, ev.Target, (Purpose)ev.Purpose, now); break;
                case EvArrive: Arrive(ev.Trip, true); break;
                case EvRetrySpawn: TrySpawnCar(ev.Trip, now); break;
            }
        }
    }

    void Depart(int pid, int target, Purpose purpose, double now)
    {
        var p = Persons[pid];
        if (!p.Alive) return;
        if (p.Condition == Services.Condition.Emergency || p.Activity is Activity.CareHome or Activity.Away) return;
        if (p.Activity == Activity.Hospital && purpose != Purpose.Home) return;
        var zm = _city.Zones;
        if (target < 0 || !zm.Buildings[target].Alive) return;
        if (p.Location < 0)
        {
            // still travelling from an earlier trip: try again shortly
            Schedule(now + 300, pid, EvDepart, target, purpose);
            return;
        }
        if (p.Location == target) return;
        var from = zm.Buildings[p.Location];
        var to = zm.Buildings[target];
        var hh = Households[p.Household];
        float dist = Vector2.Distance(from.Centre, to.Centre);
        var trip = new Trip { Id = _nextTrip++, Person = pid, From = from.Id, To = to.Id, Purpose = purpose, Start = now };
        if (purpose == Purpose.Work) trip.Due = now - (now % 86400) + p.ShiftStart * 60.0;
        Trips[trip.Id] = trip;
        p.Location = -1; p.Trip = trip.Id; p.Activity = Activity.Travelling;
        Today.Departures++;

        if (purpose == Purpose.School) trip.Due = now - (now % 86400) + 8.75 * 3600;
        trip.Household = hh.Id;
        // most people with a car drive anything but a short hop (as in most UK towns);
        // young children are driven to school by a parent, who then drives home again
        bool carHere = hh.HasCar && hh.CarAt == from.Id;
        bool drive = p.IsAdult && carHere && dist > 300 && Rng.Chance(Math.Clamp(0.6f + (dist - 300) / 2000f, 0.6f, 0.95f));
        bool escort = !p.IsAdult && p.Age < 11 && purpose == Purpose.School && carHere && dist > 500 && Rng.Chance(0.6);
        if (drive || escort)
        {
            trip.Escort = escort;
            if (escort) Today.SchoolRuns++;
            trip.Mode = TravelMode.Car;
            hh.CarAt = -1;
            TrySpawnCar(trip.Id, now);
            return;
        }
        StartAbstract(trip, dist, now);
    }

    void StartAbstract(Trip trip, float dist, double now)
    {
        double dur;
        if (dist < 1600) { trip.Mode = TravelMode.Walk; dur = dist * 1.3 / 1.35; Today.WalkTrips++; }
        else { trip.Mode = TravelMode.Lift; dur = dist * 1.3 / 8.0 + 480; Today.LiftTrips++; }
        Schedule(now + dur, trip.Person, EvArrive, -1, trip.Purpose, trip.Id);
    }

    void TrySpawnCar(int tripId, double now)
    {
        if (!Trips.TryGetValue(tripId, out var trip)) return;
        var zm = _city.Zones;
        var from = zm.Buildings[trip.From]; var to = zm.Buildings[trip.To];
        var route = _city.Router.Route(from.Seg, from.CentreS, to.Seg, to.CentreS, out _);
        var hh = Households[trip.Household >= 0 ? trip.Household : Persons[trip.Person].Household];
        if (route == null)
        {
            if (trip.Ghost) { Trips.Remove(trip.Id); hh.CarAt = trip.To; return; }
            hh.CarAt = trip.From; // leave the car where it is
            StartAbstract(trip, Vector2.Distance(from.Centre, to.Centre), now);
            return;
        }
        int vid = _city.Traffic.Spawn(route, from.CentreS, to.Seg, to.CentreS, trip.Id, (int)(Rng.Hash(hh.Id) % 8));
        if (vid < 0)
        {
            if (++trip.SpawnTries > 12)
            {
                if (trip.Ghost) { Trips.Remove(trip.Id); hh.CarAt = trip.To; return; }
                hh.CarAt = trip.From; StartAbstract(trip, Vector2.Distance(from.Centre, to.Centre), now);
            }
            else Schedule(now + 8 + Rng.Range(0, 8), trip.Person, EvRetrySpawn, -1, trip.Purpose, trip.Id);
            return;
        }
        trip.Vehicle = vid;
        if (!trip.Ghost) Today.CarTrips++;
    }

    /// <summary>Called by traffic when a car arrives (or gives up and is removed).</summary>
    public void OnCarTripEnded(int tripId, bool success)
    {
        if (!success) Today.CarFailed++;
        Arrive(tripId, success);
    }

    void Arrive(int tripId, bool success)
    {
        if (!Trips.Remove(tripId, out var trip)) return;
        double now = _city.Clock.Seconds;
        if (trip.Ghost)
        {
            if (trip.Household >= 0) Households[trip.Household].CarAt = trip.To;
            return;
        }
        var p = Persons[trip.Person];
        var hh = Households[trip.Household >= 0 ? trip.Household : p.Household];
        if (trip.Mode == TravelMode.Car)
        {
            hh.CarAt = trip.To;
            if (trip.Escort)
            {
                // the parent drives the car back home
                var ghost = new Trip { Id = _nextTrip++, Person = trip.Person, From = trip.To, To = hh.Home, Purpose = Purpose.Home, Start = now, Ghost = true, Household = hh.Id, Mode = TravelMode.Car };
                Trips[ghost.Id] = ghost;
                hh.CarAt = -1;
                TrySpawnCar(ghost.Id, now);
            }
        }
        if (!p.Alive) return;
        p.Location = trip.To; p.Trip = -1;
        p.Activity = trip.Purpose switch
        {
            Purpose.Work => Activity.Work, Purpose.Shop => Activity.Shopping, Purpose.Leisure => Activity.Leisure,
            Purpose.School => Activity.School, Purpose.Doctor => Activity.Doctor, Purpose.Hospital => Activity.Hospital,
            Purpose.Funeral => Activity.Funeral, _ => Activity.Home,
        };
        if (trip.Purpose == Purpose.School) Today.SchoolArrived++;
        Arrived?.Invoke(p, trip);
        if (trip.Purpose == Purpose.Work)
        {
            Today.WorkArrived++;
            double dur = now - trip.Start;
            Today.CommuteSeconds += dur;
            if (now > trip.Due + 600) Today.WorkLate++;
            p.CommuteEst = p.CommuteEst * 0.6f + (float)dur * 0.4f;
        }
    }

    // ---------------------------------------------------------------- growth

    /// <summary>Households arrive while there are homes and the city is attractive.</summary>
    public int Migrate(double demand, bool fillAll)
    {
        int moved = 0;
        foreach (var b in _city.Zones.Buildings)
        {
            if (!b.Alive || b.State != BuildState.Built || b.Homes == 0) continue;
            int free = b.VacantHomes;
            for (int i = 0; i < free; i++)
            {
                if (!fillAll && !Rng.Chance(demand)) continue;
                MoveIn(b); moved++;
            }
        }
        return moved;
    }

    public void NewDay(int day)
    {
        if (Today.Day != day)
        {
            History.Add(Today);
            if (History.Count > 60) History.RemoveAt(0);
            Today = new DayStats { Day = day };
        }
        foreach (var p in Persons)
        {
            if (!p.Alive) continue;
            if (BirthdayToday(p, day) && p.Age < 110) { p.Age++; Birthday?.Invoke(p); }
            if (p.Job < 0 && p.IsWorkingAge) p.DaysUnemployed++;
        }
    }

    /// <summary>Households where every adult has been out of work a long time may leave.</summary>
    public int MonthlyMoveOuts()
    {
        int left = 0;
        foreach (var hh in Households)
        {
            if (!hh.Alive) continue;
            var adults = hh.Members.Select(m => Persons[m]).Where(p => p.IsWorkingAge).ToList();
            if (adults.Count == 0) continue;
            if (adults.All(a => a.Job < 0 && a.DaysUnemployed > 60) && Rng.Chance(0.25)) { MoveOut(hh); left++; }
        }
        return left;
    }

    /// <summary>After loading: anyone saved mid-journey has arrived; rebuild the rest of today's plan.</summary>
    public void AfterLoad()
    {
        foreach (var p in Persons)
        {
            if (!p.Alive) continue;
            if (p.Location < 0)
            {
                var hh = Households[p.Household];
                p.Location = hh.Home; p.Activity = Activity.Home; p.Trip = -1;
            }
            else if (p.Activity is Activity.Work or Activity.School or Activity.Shopping or Activity.Doctor or Activity.Funeral)
            {
                // send them home later today
                Schedule(_city.Clock.Seconds + 3600 + Rng.Range(0, 3600), p.Id, EvDepart, Households[p.Household].Home, Purpose.Home);
            }
        }
        foreach (var hh in Households) if (hh.Alive && hh.CarAt < 0) hh.CarAt = hh.Home;
        _alive = Persons.Count(p => p.Alive);
        Trips.Clear();
        _events.Clear();
        PlanDay(_city.Clock.Day, _city.Clock.Seconds);
    }

    public static bool BirthdayToday(Person p, int day) => ((day - p.BirthDay) % 365 + 365) % 365 == 0 && day != p.BirthDay;

    public int PendingEvents => _events.Count;
    public double NextEventTime => _events.TryPeek(out _, out double t) ? t : -1;
    internal void SetNextTrip(int n) => _nextTrip = n;
    internal int NextTrip => _nextTrip;
}
