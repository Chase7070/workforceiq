namespace WorkforceIQ.Api;

public record Slot(TimeOnly Start, TimeOnly Finish);
public record DueWork(DateOnly DueOn, decimal Hours);

/// <summary>Short is how many hours do not fit by the end of this day, counting everything due before it as well.</summary>
public record DayLoad(DateOnly Date, decimal Available, decimal Due, decimal Short, bool Clash);

/// <summary>POL-006 and POL-007. Hours decide, never the number of tasks.</summary>
public static class WorkRules
{
    /// <summary>A demo working day: eight hours with an unpaid half-hour lunch.</summary>
    static readonly Slot[] Shift = [new(new(8, 30), new(12, 30)), new(new(13, 0), new(17, 0))];

    public static readonly Slot AllDay = new(new(8, 30), new(17, 0));

    public static decimal Scheduled(DateOnly d) => CostRules.IsWorkday(d) ? 8 : 0;

    /// <summary>POL-006 §2.1. Only the part inside working hours is deducted, and overlapping commitments count once.</summary>
    public static decimal Available(DateOnly date, IEnumerable<Slot> busy)
    {
        if (!CostRules.IsWorkday(date)) return 0;
        var taken = 0;
        foreach (var part in Shift)
        {
            var reached = part.Start;
            foreach (var b in busy.OrderBy(b => b.Start))
            {
                var from = Max(b.Start, reached);
                var to = b.Finish < part.Finish ? b.Finish : part.Finish;
                if (to <= from) continue;
                taken += CostRules.Minutes(from, to);
                reached = to;
            }
        }
        return 8 - taken / 60m;
    }

    public static bool Clash(IEnumerable<Slot> busy)
    {
        var sorted = busy.OrderBy(b => b.Start).ThenBy(b => b.Finish).ToList();
        return sorted.Zip(sorted.Skip(1)).Any(x => x.Second.Start < x.First.Finish);
    }

    /// <summary>
    /// Today and the working days after it. Overdue work counts today, and work due on a weekend counts on the working day before it. Hours already recorded today are no longer available.
    /// </summary>
    public static List<DayLoad> Plan(DateOnly today, int days, Func<DateOnly, List<Slot>> busy, IReadOnlyCollection<DueWork> work, decimal workedToday)
    {
        var plan = new List<DayLoad>();
        decimal room = 0, needed = 0;
        for (var date = CostRules.IsWorkday(today) ? today : CostRules.NextWorkday(today); plan.Count < days; date = CostRules.NextWorkday(date))
        {
            var slots = busy(date);
            var available = Math.Max(0, Available(date, slots) - (date == today ? workedToday : 0));
            var due = work.Where(w => w.DueOn < CostRules.NextWorkday(date) && (w.DueOn >= date || plan.Count == 0)).Sum(w => w.Hours);
            room += available;
            needed += due;
            plan.Add(new(date, available, due, Math.Max(0, needed - room), Clash(slots)));
        }
        return plan;
    }

    /// <summary>POL-007 §2.2. Everything beyond the scheduled day. This is not a finding about pay.</summary>
    public static decimal Extra(DateOnly date, int minutesWorked) => Math.Max(0, minutesWorked / 60m - Scheduled(date));

    /// <summary>Demo starting estimates. The person doing the work changes them.</summary>
    public static decimal Estimate(TaskKind kind) => kind switch
    {
        TaskKind.ReviewClaim or TaskKind.IndependentReview or TaskKind.CustomerReview => 3,
        TaskKind.ReleasePayment or TaskKind.ConfirmPaymentResult => 0.5m,
        _ => 1,
    };

    static TimeOnly Max(TimeOnly a, TimeOnly b) => a > b ? a : b;
}
