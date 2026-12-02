using BookWise.Domain.Common;
using BookWise.Domain.Scheduling;
using BookWise.Domain.Series;

namespace BookWise.Domain.Bookings;

/// <summary>
/// A request for a time that clashed with other bookings, kept so that it can be followed up, for example by a
/// waitlist later on. A request turned down for any other reason, such as a closed day, is not recorded.
/// </summary>
public sealed class ConflictRejection : AggregateRoot
{
    public const string EntityName = "Conflict rejection";
    public const int MessageMaxLength = 300;

    private ConflictRejection()
    {
    }

    public ConflictRejection(int resourceId, SlotCheck check, string title, string requestedBy, DateTimeOffset now, BookingSeries? series = null)
    {
        if (check.Problem != SlotProblem.Conflict)
        {
            throw new ArgumentException("Only a clash with other bookings is recorded as a conflict.", nameof(check));
        }

        ResourceId = resourceId;
        Series = series;
        SeriesId = series?.Id;
        Start = check.Range.Start;
        End = check.Range.End;
        Title = title.Trim();
        RequestedBy = requestedBy;
        ConflictingBookingIds = check.Conflicts.Select(c => c.BookingId).Where(id => id > 0).Distinct().Order().ToArray();
        Message = check.Message!.Length > MessageMaxLength ? check.Message[..MessageMaxLength] : check.Message;
        RejectedAt = now;
        var conflicting = ConflictingBookingIds;
        Raise(() => new BookingConflictRejected(Id, ResourceId, Start, End, RequestedBy, conflicting, now));
    }

    public int ResourceId { get; private set; }

    /// <summary>The series whose occurrence was turned down, if it was created.</summary>
    public int? SeriesId { get; private set; }

    public DateTime Start { get; private set; }

    public DateTime End { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string RequestedBy { get; private set; } = string.Empty;

    public int[] ConflictingBookingIds { get; private set; } = [];

    public string Message { get; private set; } = string.Empty;

    public DateTimeOffset RejectedAt { get; private set; }

    internal BookingSeries? Series { get; private set; }

    public DateOnly Date => DateOnly.FromDateTime(Start);
}
