using System.Globalization;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;

namespace BookWise.Domain.Bookings;

public enum SlotProblem
{
    None,
    NotOnGrid,
    SpansDays,
    InPast,
    TooFarAhead,
    OverCapacity,
    Closed,
    OutsideOpeningHours,
    Conflict,
}

/// <summary>Whether a time can be booked on a resource, and if not, the first reason why.</summary>
public sealed record SlotCheck(TimeRange Range, SlotProblem Problem, string? Message, IReadOnlyList<BookedSlot> Conflicts)
{
    public bool IsFree => Problem == SlotProblem.None;

    public string? Code => Problem switch
    {
        SlotProblem.None => null,
        SlotProblem.NotOnGrid => "not_on_grid",
        SlotProblem.SpansDays => "spans_days",
        SlotProblem.InPast => "in_past",
        SlotProblem.TooFarAhead => "too_far_ahead",
        SlotProblem.OverCapacity => "over_capacity",
        SlotProblem.Closed => "closed",
        SlotProblem.OutsideOpeningHours => "outside_opening_hours",
        _ => "booking_conflict",
    };
}

/// <summary>
/// The rules for booking a time on a resource: on the quarter-hour grid, within one day, not in the past,
/// at most a year ahead, within the capacity and the opening hours, and clear of other bookings and their
/// buffer. The checks run in that order and the first one that fails is reported.
/// </summary>
public static class SlotChecker
{
    public const int MaxDaysAhead = 365;

    public static SlotCheck Check(Resource resource, TimeRange range, int attendees, IEnumerable<BookedSlot> booked, DateTime now)
    {
        if (!SlotGrid.IsOnGrid(range.Start) || !SlotGrid.IsOnGrid(range.End))
        {
            return Fail(range, SlotProblem.NotOnGrid, "Bookings start and end on a quarter of an hour.");
        }

        if (DateOnly.FromDateTime(range.End.AddTicks(-1)) != range.Date)
        {
            return Fail(range, SlotProblem.SpansDays, "A booking must start and end on the same day.");
        }

        if (range.Start < now)
        {
            return Fail(range, SlotProblem.InPast, Format($"The time {range} has already started."));
        }

        if (range.Date > DateOnly.FromDateTime(now).AddDays(MaxDaysAhead))
        {
            return Fail(range, SlotProblem.TooFarAhead, $"Bookings can be made at most {MaxDaysAhead} days ahead.");
        }

        if (attendees > resource.Capacity)
        {
            return Fail(range, SlotProblem.OverCapacity, $"Resource {resource.Code} holds {resource.Capacity}; {attendees} were requested.");
        }

        if (resource.OpenOn(range.Date) is not { } open)
        {
            return Fail(range, SlotProblem.Closed, $"Resource {resource.Code} is closed on {range.Date.DayOfWeek}s.");
        }

        if (!open.Contains(range))
        {
            return Fail(range, SlotProblem.OutsideOpeningHours, Format($"Resource {resource.Code} is open {open.Start:HH:mm}–{open.End:HH:mm} on {range.Date.DayOfWeek}s."));
        }

        var conflicts = ConflictDetector.Conflicts(range, booked, resource.BufferMinutes);
        if (conflicts.Count > 0)
        {
            return new SlotCheck(range, SlotProblem.Conflict, Describe(range, conflicts, resource.BufferMinutes), conflicts);
        }

        return new SlotCheck(range, SlotProblem.None, null, []);
    }

    /// <summary>Throws for any problem other than a clash with another booking, which callers handle themselves.</summary>
    public static void EnsureNoRuleBroken(SlotCheck check)
    {
        if (!check.IsFree && check.Problem != SlotProblem.Conflict)
        {
            throw new BusinessRuleException(check.Code!, check.Message!);
        }
    }

    /// <summary>Names the first clash, saying whether the times overlap or only the buffer is in the way.</summary>
    private static string Describe(TimeRange range, IReadOnlyList<BookedSlot> conflicts, int bufferMinutes)
    {
        var overlap = conflicts.FirstOrDefault(c => c.Range.Overlaps(range));
        if (overlap is not null)
        {
            return $"The time overlaps {Name(overlap)} ({overlap.Range}).";
        }

        var first = conflicts[0];
        return $"The time is within the {bufferMinutes}-minute buffer kept around {Name(first)} ({first.Range}).";
    }

    private static string Name(BookedSlot slot) =>
        slot.BookingId > 0 ? $"booking {slot.BookingId}" : "another occurrence of the series";

    private static SlotCheck Fail(TimeRange range, SlotProblem problem, string message) => new(range, problem, message, []);

    private static string Format(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
