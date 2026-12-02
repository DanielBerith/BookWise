using BookWise.Domain.Auditing;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;
using BookWise.Domain.Series;

namespace BookWise.Domain.Bookings;

public enum BookingStatus
{
    Confirmed,
    Cancelled,
}

/// <summary>What a booking is for; can be changed until the cancellation cut-off.</summary>
public sealed record BookingDetails(string Title, int Attendees, string? Notes);

/// <summary>
/// A resource booked for a period on one day. Whether the time is free is decided by <see cref="SlotChecker"/>
/// before a booking is made or moved; the booking itself keeps the cancellation cut-off of its resource at the
/// moment it was made, so later changes to the resource do not change the terms of existing bookings.
/// </summary>
public sealed class Booking : AggregateRoot
{
    public const string EntityName = "Booking";
    public const int TitleMaxLength = 150;
    public const int NotesMaxLength = 500;
    public const int ReasonMaxLength = 500;

    public static readonly StatusTransitions<BookingStatus> Transitions = new StatusTransitions<BookingStatus>(EntityName)
        .Allow(BookingStatus.Confirmed, BookingStatus.Cancelled);

    private Booking()
    {
    }

    public Booking(Resource resource, TimeRange range, BookingDetails details, string bookedBy, DateTimeOffset now, BookingSeries? series = null)
    {
        resource.EnsureActive();
        EnsureFits(resource, details.Attendees);
        ResourceId = resource.Id;
        Series = series;
        SeriesId = series?.Id;
        OccurrenceDate = series is null ? null : range.Date;
        Start = range.Start;
        End = range.End;
        Apply(details);
        CancellationCutoffHours = resource.CancellationCutoffHours;
        BookedBy = Guard.Text(bookedBy, "Booked by", AuditEntry.ActorMaxLength);
        Status = BookingStatus.Confirmed;
        CreatedAt = now;
        Raise(() => new BookingCreated(Id, ResourceId, SeriesId, Start, End, BookedBy, now));
    }

    public int ResourceId { get; private set; }

    /// <summary>The recurring series the booking belongs to, if any.</summary>
    public int? SeriesId { get; private set; }

    /// <summary>The date of the series occurrence the booking was made for; it stays the same if the booking is moved.</summary>
    public DateOnly? OccurrenceDate { get; private set; }

    public DateTime Start { get; private set; }

    public DateTime End { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public int Attendees { get; private set; }

    public string? Notes { get; private set; }

    public int CancellationCutoffHours { get; private set; }

    public BookingStatus Status { get; private set; }

    public string BookedBy { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>Set only while the series and its bookings are created together, so the series id is filled in on saving.</summary>
    internal BookingSeries? Series { get; private set; }

    public TimeRange Range => new(Start, End);

    public DateOnly Date => DateOnly.FromDateTime(Start);

    public DateTime CancellationDeadline => CancellationPolicy.Deadline(Start, CancellationCutoffHours);

    public IReadOnlyList<BookingStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>Whether the booking can still be cancelled or changed at <paramref name="now"/>.</summary>
    public bool CanChange(DateTime now) =>
        Status == BookingStatus.Confirmed && CancellationPolicy.CanChange(Start, CancellationCutoffHours, now);

    public bool HasEnded(DateTime now) => End <= now;

    /// <summary>
    /// Moves the booking or changes what it is for. The new time must have been checked as free, ignoring this
    /// booking itself. Changes are allowed until the cut-off of the current time.
    /// </summary>
    public void Change(Resource resource, TimeRange range, BookingDetails details, DateTime now)
    {
        EnsureChangeable(now);
        resource.EnsureActive();
        EnsureFits(resource, details.Attendees);
        Start = range.Start;
        End = range.End;
        Apply(details);
    }

    public void Cancel(string cancelledBy, string? reason, DateTime now, DateTimeOffset at)
    {
        Transitions.EnsureCanTransition(Status, BookingStatus.Cancelled);
        CancellationPolicy.EnsureCanChange(Start, CancellationCutoffHours, now);
        Status = BookingStatus.Cancelled;
        CancelledBy = Guard.Text(cancelledBy, "Cancelled by", AuditEntry.ActorMaxLength);
        CancelledAt = at;
        CancellationReason = Guard.OptionalText(reason, "Reason", ReasonMaxLength);
        var reasonGiven = CancellationReason;
        Raise(() => new BookingCancelled(Id, ResourceId, SeriesId, Start, End, cancelledBy, reasonGiven, at));
    }

    /// <summary>Throws unless the booking is confirmed and its cut-off has not passed.</summary>
    public void EnsureChangeable(DateTime now)
    {
        EnsureConfirmed();
        CancellationPolicy.EnsureCanChange(Start, CancellationCutoffHours, now);
    }

    private void EnsureConfirmed()
    {
        if (Status != BookingStatus.Confirmed)
        {
            throw new BusinessRuleException("booking_not_confirmed", $"Booking {Id} is {Status} and cannot be changed.");
        }
    }

    private static void EnsureFits(Resource resource, int attendees)
    {
        Guard.Range(attendees, "Attendees", 1, Resource.MaxCapacity);
        if (attendees > resource.Capacity)
        {
            throw new BusinessRuleException("over_capacity", $"Resource {resource.Code} holds {resource.Capacity}; {attendees} were requested.");
        }
    }

    private void Apply(BookingDetails details)
    {
        Title = Guard.Text(details.Title, "Title", TitleMaxLength);
        Attendees = details.Attendees;
        Notes = Guard.OptionalText(details.Notes, "Notes", NotesMaxLength);
    }
}
