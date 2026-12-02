using BookWise.Domain.Common;

namespace BookWise.Domain.Bookings;

public sealed record BookingCreated(
    int BookingId,
    int ResourceId,
    int? SeriesId,
    DateTime Start,
    DateTime End,
    string BookedBy,
    DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record BookingCancelled(
    int BookingId,
    int ResourceId,
    int? SeriesId,
    DateTime Start,
    DateTime End,
    string CancelledBy,
    string? Reason,
    DateTimeOffset OccurredAt) : IDomainEvent;

/// <summary>Raised when a request, or one occurrence of a series, is turned down because it clashes with other bookings.</summary>
public sealed record BookingConflictRejected(
    int RejectionId,
    int ResourceId,
    DateTime Start,
    DateTime End,
    string RequestedBy,
    IReadOnlyList<int> ConflictingBookingIds,
    DateTimeOffset OccurredAt) : IDomainEvent;
