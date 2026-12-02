using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;

namespace BookWise.Domain.Series;

public enum SeriesStatus
{
    Active,
    Cancelled,
}

/// <summary>How one occurrence turned out when the series was booked.</summary>
public sealed record SeriesOccurrence(DateOnly Date, OccurrenceOutcome Outcome, string? Code, string? Message);

/// <summary>The bookings a series cancellation cancelled, and those it had to keep because their cut-off had passed.</summary>
public sealed record SeriesCancellation(IReadOnlyList<Booking> Cancelled, IReadOnlyList<Booking> Kept);

/// <summary>
/// A recurring booking: the same time on a resource every day or every week until an end date. Each free
/// occurrence becomes a booking of its own, which can later be moved or cancelled on its own; the series keeps
/// the report of how every occurrence turned out when it was booked.
/// </summary>
public sealed class BookingSeries : AggregateRoot
{
    public const string EntityName = "Series";

    public static readonly StatusTransitions<SeriesStatus> Transitions = new StatusTransitions<SeriesStatus>(EntityName)
        .Allow(SeriesStatus.Active, SeriesStatus.Cancelled);

    private BookingSeries()
    {
    }

    private BookingSeries(Resource resource, RecurrenceRule rule, TimeOnly startTime, TimeOnly endTime, BookingDetails details, IReadOnlyList<OccurrencePlan> plans, string bookedBy, DateTimeOffset now)
    {
        ResourceId = resource.Id;
        Title = Guard.Text(details.Title, "Title", Booking.TitleMaxLength);
        Attendees = details.Attendees;
        Notes = Guard.OptionalText(details.Notes, "Notes", Booking.NotesMaxLength);
        Frequency = rule.Frequency;
        Interval = rule.Interval;
        Days = [.. rule.Days];
        FirstDate = rule.FirstDate;
        Until = rule.Until;
        StartTime = startTime;
        EndTime = endTime;
        BookedBy = Guard.Text(bookedBy, "Booked by", AuditEntry.ActorMaxLength);
        Status = SeriesStatus.Active;
        CreatedAt = now;
        Occurrences = plans.Select(p => new SeriesOccurrence(p.Date, p.Outcome, p.Code, p.Message)).ToList();
    }

    public int ResourceId { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public int Attendees { get; private set; }

    public string? Notes { get; private set; }

    public RecurrenceFrequency Frequency { get; private set; }

    public int Interval { get; private set; }

    public DayOfWeek[] Days { get; private set; } = [];

    public DateOnly FirstDate { get; private set; }

    public DateOnly Until { get; private set; }

    public TimeOnly StartTime { get; private set; }

    public TimeOnly EndTime { get; private set; }

    public string BookedBy { get; private set; } = string.Empty;

    public SeriesStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string? CancelledBy { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public IReadOnlyList<SeriesOccurrence> Occurrences { get; private set; } = [];

    public RecurrenceRule Rule => new(Frequency, Interval, FirstDate, Until, Frequency == RecurrenceFrequency.Weekly ? Days : null);

    public int CountOf(OccurrenceOutcome outcome) => Occurrences.Count(o => o.Outcome == outcome);

    public IReadOnlyList<SeriesStatus> AllowedTransitions => Transitions.AllowedFrom(Status);

    /// <summary>
    /// Creates the series and a booking for every occurrence planned as free. At least one occurrence must be
    /// free; a series with nothing to book is not created.
    /// </summary>
    public static (BookingSeries Series, IReadOnlyList<Booking> Bookings) Create(
        Resource resource,
        RecurrenceRule rule,
        TimeOnly startTime,
        TimeOnly endTime,
        BookingDetails details,
        IReadOnlyList<OccurrencePlan> plans,
        string bookedBy,
        DateTimeOffset now)
    {
        if (!plans.Any(p => p.Outcome == OccurrenceOutcome.Booked))
        {
            throw new BusinessRuleException("no_free_occurrences", "None of the occurrences of the series can be booked.");
        }

        var series = new BookingSeries(resource, rule, startTime, endTime, details, plans, bookedBy, now);
        var bookings = plans
            .Where(p => p.Outcome == OccurrenceOutcome.Booked)
            .Select(p => new Booking(resource, p.Range, details, bookedBy, now, series))
            .ToList();
        return (series, bookings);
    }

    /// <summary>
    /// Cancels the series and every booking of it that can still be cancelled. Bookings whose cut-off has
    /// passed but that have not ended yet are kept and reported; bookings that already ended are history.
    /// </summary>
    public SeriesCancellation Cancel(IEnumerable<Booking> bookings, string cancelledBy, string? reason, DateTime now, DateTimeOffset at)
    {
        Transitions.EnsureCanTransition(Status, SeriesStatus.Cancelled);
        Status = SeriesStatus.Cancelled;
        CancelledBy = Guard.Text(cancelledBy, "Cancelled by", AuditEntry.ActorMaxLength);
        CancelledAt = at;
        CancellationReason = Guard.OptionalText(reason, "Reason", Booking.ReasonMaxLength);

        var cancelled = new List<Booking>();
        var kept = new List<Booking>();
        foreach (var booking in bookings.Where(b => b.SeriesId == Id && b.Status == BookingStatus.Confirmed).OrderBy(b => b.Start))
        {
            if (booking.CanChange(now))
            {
                booking.Cancel(cancelledBy, CancellationReason ?? "Series cancelled", now, at);
                cancelled.Add(booking);
            }
            else if (!booking.HasEnded(now))
            {
                kept.Add(booking);
            }
        }

        return new SeriesCancellation(cancelled, kept);
    }

    public TimeRange RangeOn(DateOnly date) => TimeRange.On(date, StartTime, EndTime);
}
