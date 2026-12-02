using BookWise.Application.Common;
using BookWise.Domain.Bookings;
using BookWise.Domain.Series;

namespace BookWise.Application.Series;

/// <summary>What to do when some occurrences of a new series cannot be booked.</summary>
public enum SeriesConflictMode
{
    /// <summary>Book the free occurrences and report the others.</summary>
    BookAvailable,

    /// <summary>Book nothing unless every occurrence is free; days the resource is closed do not count.</summary>
    AllOrNothing,
}

public sealed record CreateSeriesRequest(
    int? ResourceId,
    string? Title,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    RecurrenceFrequency? Frequency,
    DateOnly? FirstDate,
    DateOnly? Until,
    int? Interval = null,
    IReadOnlyList<DayOfWeek>? DaysOfWeek = null,
    int? Attendees = null,
    string? Notes = null,
    SeriesConflictMode? ConflictMode = null);

public sealed record CancelSeriesRequest(string? Reason = null);

public sealed record SeriesQuery(
    int? ResourceId = null,
    SeriesStatus? Status = null,
    string? BookedBy = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record OccurrenceDto(
    DateOnly Date,
    DateTime Start,
    DateTime End,
    OccurrenceOutcome Outcome,
    string? Code,
    string? Message,
    int? BookingId,
    BookingStatus? BookingStatus,
    IReadOnlyList<int> ConflictingBookingIds);

/// <summary>How a series would turn out, occurrence by occurrence, before anything is booked.</summary>
public sealed record SeriesPreviewDto(
    int ResourceId,
    string ResourceCode,
    string Description,
    int Free,
    int Conflicts,
    int Unavailable,
    int Skipped,
    IReadOnlyList<OccurrenceDto> Occurrences)
{
    public static SeriesPreviewDto From(int resourceId, string resourceCode, RecurrenceRule rule, IReadOnlyList<OccurrencePlan> plans) => new(
        resourceId,
        resourceCode,
        rule.Describe(),
        plans.Count(p => p.Outcome == OccurrenceOutcome.Booked),
        plans.Count(p => p.Outcome == OccurrenceOutcome.Conflict),
        plans.Count(p => p.Outcome == OccurrenceOutcome.Unavailable),
        plans.Count(p => p.Outcome == OccurrenceOutcome.Skipped),
        plans.Select(p => new OccurrenceDto(
            p.Date,
            p.Range.Start,
            p.Range.End,
            p.Outcome,
            p.Code,
            p.Message,
            null,
            null,
            p.Check.Conflicts.Select(c => c.BookingId).Where(id => id > 0).Distinct().Order().ToList())).ToList());
}

public sealed record SeriesDto(
    int Id,
    int ResourceId,
    string ResourceCode,
    string Title,
    int Attendees,
    string? Notes,
    RecurrenceFrequency Frequency,
    int Interval,
    IReadOnlyList<DayOfWeek> DaysOfWeek,
    DateOnly FirstDate,
    DateOnly Until,
    TimeOnly StartTime,
    TimeOnly EndTime,
    string Description,
    SeriesStatus Status,
    string BookedBy,
    DateTimeOffset CreatedAt,
    string? CancelledBy,
    DateTimeOffset? CancelledAt,
    string? CancellationReason,
    int Booked,
    int Conflicts,
    int Unavailable,
    int Skipped,
    IReadOnlyList<SeriesStatus> AllowedTransitions,
    IReadOnlyList<OccurrenceDto> Occurrences);

public sealed record SeriesCancellationDto(SeriesDto Series, IReadOnlyList<int> CancelledBookingIds, IReadOnlyList<int> KeptBookingIds);

/// <summary>
/// A series that was not booked: nothing could be booked, or the conflict mode asked for all or nothing. The
/// clashes are recorded as conflict rejections.
/// </summary>
public sealed class SeriesNotBookedException(SeriesPreviewDto preview, bool hasConflicts, string message) : ConflictException(message)
{
    public const string ConflictCode = "series_conflict";
    public const string UnavailableCode = "series_unavailable";

    public SeriesPreviewDto Preview { get; } = preview;

    /// <summary>True when an occurrence clashes with another booking; otherwise the occurrences were only unavailable.</summary>
    public bool HasConflicts { get; } = hasConflicts;

    public string Code => HasConflicts ? ConflictCode : UnavailableCode;
}
