using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;

namespace BookWise.Domain.Series;

public enum OccurrenceOutcome
{
    /// <summary>The time was free and is booked.</summary>
    Booked,

    /// <summary>The time clashes with other bookings.</summary>
    Conflict,

    /// <summary>The resource is open that day, but the time cannot be booked, for example outside the opening hours.</summary>
    Unavailable,

    /// <summary>The resource is closed that day, so the date is left out without counting as a problem.</summary>
    Skipped,
}

/// <summary>The result of checking one occurrence of a series.</summary>
public sealed record OccurrencePlan(DateOnly Date, TimeRange Range, OccurrenceOutcome Outcome, SlotCheck Check)
{
    public bool IsProblem => Outcome is OccurrenceOutcome.Conflict or OccurrenceOutcome.Unavailable;

    public string? Code => Outcome == OccurrenceOutcome.Booked ? null : Check.Code;

    public string? Message => Outcome == OccurrenceOutcome.Booked ? null : Check.Message;
}

/// <summary>
/// Checks every occurrence of a recurring booking against the resource. Rules that are the same for every
/// occurrence, such as the capacity or the quarter-hour grid, fail the whole series up front; the rest are
/// reported per occurrence. Occurrences found free are held for the rest of the series, so two occurrences of
/// one series never clash with each other.
/// </summary>
public static class SeriesPlanner
{
    public static IReadOnlyList<OccurrencePlan> Plan(
        Resource resource,
        RecurrenceRule rule,
        TimeOnly startTime,
        TimeOnly endTime,
        int attendees,
        IEnumerable<BookedSlot> booked,
        DateTime now)
    {
        EnsureSameForEveryOccurrence(resource, rule, startTime, endTime, attendees, now);

        var held = booked.ToList();
        var plans = new List<OccurrencePlan>();
        foreach (var date in rule.Dates())
        {
            var range = TimeRange.On(date, startTime, endTime);
            var check = SlotChecker.Check(resource, range, attendees, held, now);
            var outcome = check.Problem switch
            {
                SlotProblem.None => OccurrenceOutcome.Booked,
                SlotProblem.Conflict => OccurrenceOutcome.Conflict,
                SlotProblem.Closed => OccurrenceOutcome.Skipped,
                _ => OccurrenceOutcome.Unavailable,
            };
            if (outcome == OccurrenceOutcome.Booked)
            {
                held.Add(new BookedSlot(0, range));
            }

            plans.Add(new OccurrencePlan(date, range, outcome, check));
        }

        return plans;
    }

    private static void EnsureSameForEveryOccurrence(Resource resource, RecurrenceRule rule, TimeOnly startTime, TimeOnly endTime, int attendees, DateTime now)
    {
        resource.EnsureActive();
        if (endTime <= startTime)
        {
            throw new BusinessRuleException("invalid_time_range", "The end time must be after the start time.");
        }

        var first = TimeRange.On(rule.FirstDate, startTime, endTime);
        var check = SlotChecker.Check(resource, first, attendees, [], now);
        if (check.Problem is SlotProblem.NotOnGrid or SlotProblem.OverCapacity)
        {
            SlotChecker.EnsureNoRuleBroken(check);
        }

        if (rule.FirstDate < DateOnly.FromDateTime(now))
        {
            throw new BusinessRuleException("in_past", $"The first date {rule.FirstDate:yyyy-MM-dd} has already passed.");
        }

        if (rule.Until > DateOnly.FromDateTime(now).AddDays(SlotChecker.MaxDaysAhead))
        {
            throw new BusinessRuleException("too_far_ahead", $"Bookings can be made at most {SlotChecker.MaxDaysAhead} days ahead.");
        }
    }
}
