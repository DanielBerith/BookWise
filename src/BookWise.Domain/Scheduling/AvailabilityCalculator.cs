using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;

namespace BookWise.Domain.Scheduling;

/// <summary>Free time on one resource on one day, for a booking of a given length.</summary>
public sealed record ResourceAvailability(Resource Resource, DateOnly Date, TimeRange Open, IReadOnlyList<TimeRange> Windows)
{
    public DateTime? FirstStart => Windows.Count == 0 ? null : Windows[0].Start;
}

/// <summary>
/// Works out where a booking of a given length fits on a day: per resource, the free windows inside the opening
/// hours, optionally narrowed to part of the day, after the current time and clear of other bookings and the
/// buffer; and across resources, the earliest slot, preferring the smallest resource that fits.
/// </summary>
public static class AvailabilityCalculator
{
    public static ResourceAvailability? For(
        Resource resource,
        DateOnly date,
        IEnumerable<TimeRange> booked,
        int durationMinutes,
        int attendees,
        DateTime now,
        TimeOnly? from = null,
        TimeOnly? to = null)
    {
        if (!resource.IsActive || attendees > resource.Capacity || date > DateOnly.FromDateTime(now).AddDays(SlotChecker.MaxDaysAhead))
        {
            return null;
        }

        if (resource.OpenOn(date) is not { } open)
        {
            return null;
        }

        var start = from is { } earliest && date.ToDateTime(earliest) > open.Start ? date.ToDateTime(earliest) : open.Start;
        var end = to is { } latest && date.ToDateTime(latest) < open.End ? date.ToDateTime(latest) : open.End;
        if (end <= start)
        {
            return null;
        }

        var windows = FreeSlotFinder.FreeWindows(new TimeRange(start, end), booked, resource.BufferMinutes, durationMinutes, now);
        return windows.Count == 0 ? null : new ResourceAvailability(resource, date, open, windows);
    }

    /// <summary>Orders resources by their first free start, then the smallest capacity, then the code.</summary>
    public static IReadOnlyList<ResourceAvailability> Rank(IEnumerable<ResourceAvailability> availability) =>
        availability
            .OrderBy(a => a.FirstStart)
            .ThenBy(a => a.Resource.Capacity)
            .ThenBy(a => a.Resource.Code, StringComparer.Ordinal)
            .ToList();

    /// <summary>The time a booking of <paramref name="durationMinutes"/> would take at the first free start, if any.</summary>
    public static TimeRange? FirstSlot(ResourceAvailability availability, int durationMinutes) =>
        availability.FirstStart is { } start ? TimeRange.From(start, durationMinutes) : null;
}
