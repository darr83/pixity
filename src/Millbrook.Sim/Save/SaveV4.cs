using Millbrook.Economy;
using Millbrook.People;
using Millbrook.Society;

namespace Millbrook.Save;

/// <summary>Version 4 of the save file: the economy and society (businesses, money, housing, justice, policies).</summary>
static class SaveV4
{
    public static void Write(City c, BinaryWriter w)
    {
        var pop = c.Pop;
        foreach (var p in pop.Persons)
        {
            w.Write(p.Experience); w.Write(p.Grade); w.Write((byte)p.LostJob); w.Write(p.Registered); w.Write(p.WorksOutside);
            w.Write(p.RetrainUntil); w.Write(p.Record); w.Write(p.PrisonUntil); w.Write(p.ProbationUntil); w.Write(p.CommunityHours);
            w.Write(p.GoneDay); w.Write(p.SinceOffence);
        }
        foreach (var h in pop.Households)
        {
            w.Write((byte)h.Tenure); w.Write(h.HousingCost); w.Write(h.Price); w.Write(h.Debt); w.Write(h.Arrears);
            w.Write(h.Income); w.Write(h.Benefits); w.Write(h.Costs); w.Write(h.Fares); w.Write(h.WaitingSince); w.Write(h.HomelessSince); w.Write(h.LastMoveCheck);
        }
        var fp = pop.FreePersonIds.ToList(); w.Write(fp.Count); foreach (var i in fp) w.Write(i);
        var fh = pop.FreeHouseholdIds.ToList(); w.Write(fh.Count); foreach (var i in fh) w.Write(i);
        w.Write(pop.Recycled);
        foreach (var b in c.Zones.Buildings) { w.Write(b.LandValue); w.Write(b.Business); w.Write(b.Posts); w.Write(b.Outside); }

        // businesses
        var m = c.Market;
        w.Write(m.SpendingPower); w.Write(m.OfficeDemand); w.Write(m.ExportDemand); w.Write(m.Openings); w.Write(m.Closures); w.Write(m.Redundancies);
        w.Write(m.All.Count);
        foreach (var x in m.All)
        {
            w.Write(x.Building); w.Write((byte)x.Kind); w.Write(x.Name); w.Write(x.Open); w.Write(x.OpenedDay); w.Write(x.ClosedDay);
            w.Write(x.Cash); w.Write(x.Stock); w.Write(x.Reputation); w.Write(x.Price);
            w.Write(x.Revenue); w.Write(x.Wages); w.Write(x.Rent); w.Write(x.Rates); w.Write(x.Goods); w.Write(x.Energy);
            w.Write(x.Customers); w.Write(x.StockOuts); w.Write(x.Made); w.Write(x.Sold); w.Write(x.Exported);
            w.Write(x.LossMonths); w.Write(x.LastProfit); w.Write(x.LastRevenue); w.Write(x.LastCustomers);
            w.Write(x.Profits.Count); foreach (var v in x.Profits) w.Write(v);
        }
        // goods on the road are delivered at once on loading
        var ship = c.Freight.Active.Values.ToList();
        w.Write(ship.Count);
        foreach (var s in ship) { w.Write(s.From); w.Write(s.To); w.Write(s.Qty); w.Write(s.Price); w.Write(s.Kind); }

        var lab = c.Labour;
        foreach (var v in lab.WageIndex) w.Write(v);
        w.Write(lab.Hired); w.Write(lab.Dismissals); w.Write(lab.ContractsEnded); w.Write(lab.Promotions);

        var ho = c.Housing;
        w.Write(ho.RentIndex); w.Write(ho.PriceIndex); w.Write(ho.Moves); w.Write(ho.Evictions); w.Write(ho.LeftCity); w.Write(ho.Allocations);
        w.Write(ho.Waiting.Count); foreach (var id in ho.Waiting) w.Write(id);

        var we = c.Welfare;
        w.Write(we.JobseekerLevel); w.Write(we.HousingLevel); w.Write(we.ChildLevel); w.Write(we.SicknessLevel); w.Write(we.Generous); w.Write(we.Retrained);

        var pol = c.Policies;
        w.Write(pol.Active.Length); foreach (var a in pol.Active) w.Write(a);

        var co = c.Council;
        w.Write(co.Approval); w.Write(co.LastElectionDay); w.Write(co.LastElection);
        w.Write(co.Loans.Count); foreach (var l in co.Loans) { w.Write(l.Principal); w.Write(l.Payment); w.Write(l.MonthsLeft); }
        foreach (var mo in co.History.Append(co.Current))
        {
            w.Write(mo.Benefits); w.Write(mo.WelfareGrant); w.Write(mo.PolicyCosts); w.Write(mo.PolicyIncome); w.Write(mo.LoanIn); w.Write(mo.LoanRepayments); w.Write(mo.CtReduction);
        }

        var j = c.Justice;
        w.Write(j.Recorded); w.Write(j.Solved); w.Write(j.Convicted); w.Write(j.Unsolved); w.Write(j.Dropped); w.Write(j.Reoffences); w.Write(j.Released); w.Write(j.Confidence);
        w.Write(j.Cases.Count);
        foreach (var k in j.Cases)
        {
            w.Write(k.Id); w.Write((byte)k.Type); w.Write(k.Day); w.Write(k.Time); w.Write(k.Place); w.Write(k.Victim); w.Write(k.VictimBusiness);
            w.Write(k.VictimName); w.Write(k.SuspectName); w.Write(k.Suspect); w.Write(k.Value); w.Write(k.Serious); w.Write(k.Cctv); w.Write(k.Witness);
            w.Write((byte)k.Stage); w.Write(k.ResponseMin); w.Write(k.ChargedDay); w.Write(k.ClosedDay); w.Write(k.Crown);
            w.Write((byte)k.Sentence); w.Write(k.SentenceDays); w.Write(k.Fine); w.Write(k.Outcome);
        }
    }

    public static void Read(City c, BinaryReader r)
    {
        var pop = c.Pop;
        foreach (var p in pop.Persons)
        {
            p.Experience = r.ReadSingle(); p.Grade = r.ReadByte(); p.LostJob = (JobLoss)r.ReadByte(); p.Registered = r.ReadBoolean(); p.WorksOutside = r.ReadBoolean();
            p.RetrainUntil = r.ReadInt32(); p.Record = r.ReadByte(); p.PrisonUntil = r.ReadInt32(); p.ProbationUntil = r.ReadInt32(); p.CommunityHours = r.ReadInt32();
            p.GoneDay = r.ReadInt32(); p.SinceOffence = r.ReadSingle();
        }
        foreach (var h in pop.Households)
        {
            h.Tenure = (HouseTenure)r.ReadByte(); h.HousingCost = r.ReadSingle(); h.Price = r.ReadSingle(); h.Debt = r.ReadSingle(); h.Arrears = r.ReadByte();
            h.Income = r.ReadSingle(); h.Benefits = r.ReadSingle(); h.Costs = r.ReadSingle(); h.Fares = r.ReadSingle(); h.WaitingSince = r.ReadInt32(); h.HomelessSince = r.ReadInt32(); h.LastMoveCheck = r.ReadInt32();
        }
        var fp = new List<int>(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) fp.Add(r.ReadInt32());
        var fh = new List<int>(); n = r.ReadInt32(); for (int i = 0; i < n; i++) fh.Add(r.ReadInt32());
        pop.RestoreFree(fp, fh);
        pop.Recycled = r.ReadInt32();
        foreach (var b in c.Zones.Buildings) { b.LandValue = r.ReadSingle(); b.Business = r.ReadInt32(); b.Posts = r.ReadInt32(); b.Outside = r.ReadInt32(); }

        var m = c.Market;
        m.SpendingPower = r.ReadSingle(); m.OfficeDemand = r.ReadSingle(); m.ExportDemand = r.ReadSingle(); m.Openings = r.ReadInt32(); m.Closures = r.ReadInt32(); m.Redundancies = r.ReadInt32();
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var x = new Business
            {
                Id = i, Building = r.ReadInt32(), Kind = (BusinessKind)r.ReadByte(), Name = r.ReadString(), Open = r.ReadBoolean(), OpenedDay = r.ReadInt32(), ClosedDay = r.ReadInt32(),
                Cash = r.ReadSingle(), Stock = r.ReadSingle(), Reputation = r.ReadSingle(), Price = r.ReadSingle(),
                Revenue = r.ReadSingle(), Wages = r.ReadSingle(), Rent = r.ReadSingle(), Rates = r.ReadSingle(), Goods = r.ReadSingle(), Energy = r.ReadSingle(),
                Customers = r.ReadInt32(), StockOuts = r.ReadInt32(), Made = r.ReadSingle(), Sold = r.ReadSingle(), Exported = r.ReadSingle(),
                LossMonths = r.ReadInt32(), LastProfit = r.ReadSingle(), LastRevenue = r.ReadSingle(), LastCustomers = r.ReadInt32(),
            };
            int np = r.ReadInt32(); for (int k = 0; k < np; k++) x.Profits.Add(r.ReadSingle());
            m.All.Add(x);
        }
        n = r.ReadInt32();
        var shipments = new List<Shipment>();
        for (int i = 0; i < n; i++) shipments.Add(new Shipment { From = r.ReadInt32(), To = r.ReadInt32(), Qty = r.ReadSingle(), Price = r.ReadSingle(), Kind = r.ReadByte() });

        var lab = c.Labour;
        for (int i = 0; i < lab.WageIndex.Length; i++) lab.WageIndex[i] = r.ReadSingle();
        lab.Hired = r.ReadInt32(); lab.Dismissals = r.ReadInt32(); lab.ContractsEnded = r.ReadInt32(); lab.Promotions = r.ReadInt32();

        var ho = c.Housing;
        ho.RentIndex = r.ReadSingle(); ho.PriceIndex = r.ReadSingle(); ho.Moves = r.ReadInt32(); ho.Evictions = r.ReadInt32(); ho.LeftCity = r.ReadInt32(); ho.Allocations = r.ReadInt32();
        n = r.ReadInt32(); for (int i = 0; i < n; i++) ho.Waiting.Add(r.ReadInt32());

        var we = c.Welfare;
        we.JobseekerLevel = r.ReadSingle(); we.HousingLevel = r.ReadSingle(); we.ChildLevel = r.ReadSingle(); we.SicknessLevel = r.ReadSingle(); we.Generous = r.ReadBoolean(); we.Retrained = r.ReadInt32();

        var pol = c.Policies;
        n = r.ReadInt32(); for (int i = 0; i < n; i++) { bool a = r.ReadBoolean(); if (i < pol.Active.Length) pol.Active[i] = a; }

        var co = c.Council;
        co.Approval = r.ReadDouble(); co.LastElectionDay = r.ReadInt32(); co.LastElection = r.ReadString();
        n = r.ReadInt32(); for (int i = 0; i < n; i++) co.Loans.Add(new Council.Loan { Principal = r.ReadDouble(), Payment = r.ReadDouble(), MonthsLeft = r.ReadInt32() });
        foreach (var mo in co.History.Append(co.Current))
        {
            mo.Benefits = r.ReadDouble(); mo.WelfareGrant = r.ReadDouble(); mo.PolicyCosts = r.ReadDouble(); mo.PolicyIncome = r.ReadDouble(); mo.LoanIn = r.ReadDouble(); mo.LoanRepayments = r.ReadDouble(); mo.CtReduction = r.ReadDouble();
        }

        var j = c.Justice;
        j.Recorded = r.ReadInt32(); j.Solved = r.ReadInt32(); j.Convicted = r.ReadInt32(); j.Unsolved = r.ReadInt32(); j.Dropped = r.ReadInt32(); j.Reoffences = r.ReadInt32(); j.Released = r.ReadInt32(); j.Confidence = r.ReadSingle();
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var k = new Case
            {
                Id = r.ReadInt32(), Type = (CrimeType)r.ReadByte(), Day = r.ReadInt32(), Time = r.ReadDouble(), Place = r.ReadInt32(), Victim = r.ReadInt32(), VictimBusiness = r.ReadInt32(),
                VictimName = r.ReadString(), SuspectName = r.ReadString(), Suspect = r.ReadInt32(), Value = r.ReadSingle(), Serious = r.ReadBoolean(), Cctv = r.ReadBoolean(), Witness = r.ReadBoolean(),
                Stage = (CaseStage)r.ReadByte(), ResponseMin = r.ReadSingle(), ChargedDay = r.ReadInt32(), ClosedDay = r.ReadInt32(), Crown = r.ReadBoolean(),
                Sentence = (Sentence)r.ReadByte(), SentenceDays = r.ReadInt32(), Fine = r.ReadSingle(), Outcome = r.ReadString(),
            };
            j.Add(k);
        }
        _pendingShipments = shipments;
    }

    static List<Shipment> _pendingShipments;

    /// <summary>After everything else is loaded: goods that were on the road arrive.</summary>
    public static void Finish(City c)
    {
        if (_pendingShipments == null) return;
        foreach (var s in _pendingShipments)
        {
            var buyer = s.To >= 0 ? c.Market.OfId(s.To) : null;
            var seller = s.From >= 0 ? c.Market.OfId(s.From) : null;
            if (buyer != null) { buyer.Stock += s.Qty; buyer.Goods += s.Qty * s.Price; }
            if (seller != null) { seller.Revenue += s.Qty * s.Price; seller.Sold += s.Qty; }
        }
        _pendingShipments = null;
    }
}
