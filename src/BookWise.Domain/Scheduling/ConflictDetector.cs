namespace BookWise.Domain.Scheduling;

/// <summary>A confirmed booking that holds time on a resource.</summary>
public sealed record BookedSlot(int BookingId, TimeRange Range);

/// <summary>
/// Finds the bookings a requested time clashes with. A booking blocks its own time plus the resource's buffer
/// before and after it, so with a 15-minute buffer a booking ending at 11:00 leaves the resource free from
/// 11:15. The check is symmetric: the new booking's buffer must not reach into an existing one either.
/// </summary>
public static class ConflictDetector
{
    public static IReadOnlyList<BookedSlot> Conflicts(TimeRange requested, IEnumerable<BookedSlot> booked, int bufferMinutes) =>
        booked
            .Where(b => b.Range.Widen(bufferMinutes).Overlaps(requested))
            .OrderBy(b => b.Range.Start)
            .ThenBy(b => b.BookingId)
            .ToList();

    /// <summary>The window around a requested time in which existing bookings can clash with it, for loading them.</summary>
    public static TimeRange SearchWindow(TimeRange requested, int bufferMinutes) => requested.Widen(bufferMinutes);
}
