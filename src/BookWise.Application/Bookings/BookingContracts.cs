using BookWise.Application.Common;
using BookWise.Domain.Bookings;
using BookWise.Domain.Scheduling;

namespace BookWise.Application.Bookings;

public sealed record BookingDto(
    int Id,
    int ResourceId,
    string ResourceCode,
    int? SeriesId,
    DateOnly Date,
    DateTime Start,
    DateTime End,
    string Title,
    int Attendees,
    string? Notes,
    BookingStatus Status,
    string BookedBy,
    DateTimeOffset CreatedAt,
    int CancellationCutoffHours,
    DateTime CancellationDeadline,
    bool CanChange,
    string? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    IReadOnlyList<BookingStatus> AllowedTransitions)
{
    public static BookingDto From(Booking booking, string resourceCode, DateTime now) => new(
        booking.Id,
        booking.ResourceId,
        resourceCode,
        booking.SeriesId,
        booking.Date,
        booking.Start,
        booking.End,
        booking.Title,
        booking.Attendees,
        booking.Notes,
        booking.Status,
        booking.BookedBy,
        booking.CreatedAt,
        booking.CancellationCutoffHours,
        booking.CancellationDeadline,
        booking.CanChange(now),
        booking.CancelledBy,
        booking.CancelledAt,
        booking.CancellationReason,
        booking.CanChange(now) ? booking.AllowedTransitions : []);
}

public sealed record ConflictDto(int BookingId, DateTime Start, DateTime End)
{
    public static IReadOnlyList<ConflictDto> From(IEnumerable<BookedSlot> conflicts) =>
        conflicts.Where(c => c.BookingId > 0).Select(c => new ConflictDto(c.BookingId, c.Range.Start, c.Range.End)).ToList();
}

public sealed record CreateBookingRequest(
    int? ResourceId,
    DateOnly? Date,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    string? Title,
    int? Attendees = null,
    string? Notes = null);

public sealed record ChangeBookingRequest(
    DateOnly? Date,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    string? Title,
    int? Attendees = null,
    string? Notes = null);

public sealed record CancelBookingRequest(string? Reason = null);

public sealed record BookingQuery(
    int? ResourceId = null,
    int? ResourceTypeId = null,
    int? SeriesId = null,
    BookingStatus? Status = null,
    string? BookedBy = null,
    string? Search = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>A booking request turned down because the time clashes with other bookings; the request is recorded.</summary>
public sealed class BookingConflictException(SlotCheck check, int rejectionId) : ConflictException(check.Message!)
{
    public const string Code = "booking_conflict";

    public int RejectionId { get; } = rejectionId;

    public IReadOnlyList<ConflictDto> Conflicts { get; } = ConflictDto.From(check.Conflicts);
}
