using BookWise.Application.Abstractions;
using BookWise.Domain.Bookings;
using BookWise.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Bookings;

/// <summary>Loads the confirmed bookings that can clash with a period, taking the buffer into account.</summary>
internal static class BookedSlots
{
    public static async Task<List<BookedSlot>> NearAsync(
        IAppDbContext db,
        int resourceId,
        DateTime from,
        DateTime to,
        int bufferMinutes,
        CancellationToken cancellationToken,
        int? excludeBookingId = null)
    {
        var windowStart = from.AddMinutes(-bufferMinutes);
        var windowEnd = to.AddMinutes(bufferMinutes);
        var exclude = excludeBookingId ?? 0;
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => b.ResourceId == resourceId
                && b.Status == BookingStatus.Confirmed
                && b.Start < windowEnd
                && b.End > windowStart
                && b.Id != exclude)
            .Select(b => new { b.Id, b.Start, b.End })
            .ToListAsync(cancellationToken);
        return bookings.Select(b => new BookedSlot(b.Id, new TimeRange(b.Start, b.End))).ToList();
    }

    /// <summary>Confirmed bookings of several resources near a period, grouped by resource.</summary>
    public static async Task<ILookup<int, TimeRange>> ForResourcesAsync(
        IAppDbContext db,
        IReadOnlyList<int> resourceIds,
        DateTime from,
        DateTime to,
        int maxBufferMinutes,
        CancellationToken cancellationToken)
    {
        var windowStart = from.AddMinutes(-maxBufferMinutes);
        var windowEnd = to.AddMinutes(maxBufferMinutes);
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => resourceIds.Contains(b.ResourceId)
                && b.Status == BookingStatus.Confirmed
                && b.Start < windowEnd
                && b.End > windowStart)
            .Select(b => new { b.ResourceId, b.Start, b.End })
            .ToListAsync(cancellationToken);
        return bookings.ToLookup(b => b.ResourceId, b => new TimeRange(b.Start, b.End));
    }
}
