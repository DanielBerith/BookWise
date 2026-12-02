using BookWise.Application.Abstractions;
using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;
using BookWise.Domain.Series;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Series;

public sealed class SeriesService(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateSeriesRequest request)
    {
        var builder = new ValidationBuilder()
            .Id(request.ResourceId, "resourceId")
            .Required(request.Title, "title", Booking.TitleMaxLength)
            .TimeSpan(request.StartTime, request.EndTime, "startTime", "endTime")
            .Required(request.Frequency, "frequency")
            .Defined(request.Frequency, "frequency")
            .Required(request.FirstDate, "firstDate")
            .Date(request.FirstDate, "firstDate")
            .Required(request.Until, "until")
            .Date(request.Until, "until")
            .DateRange(request.FirstDate, request.Until, "until", "firstDate")
            .Range(request.Interval, "interval", 1, RecurrenceRule.MaxInterval)
            .Range(request.Attendees, "attendees", 1, Resource.MaxCapacity)
            .Optional(request.Notes, "notes", Booking.NotesMaxLength)
            .Defined(request.ConflictMode, "conflictMode");
        if (request.DaysOfWeek is { Count: > 0 } days)
        {
            builder
                .Must(request.Frequency != RecurrenceFrequency.Daily, "daysOfWeek", "Can only be given for a weekly series.")
                .Must(days.All(Enum.IsDefined), "daysOfWeek", "Must contain days of the week.")
                .Must(days.Distinct().Count() == days.Count, "daysOfWeek", "Must not repeat an item.");
        }

        return builder.Build();
    }

    public static ValidationResult Validate(CancelSeriesRequest request) => new ValidationBuilder()
        .Optional(request.Reason, "reason", Booking.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(SeriesQuery query) => new ValidationBuilder()
        .Id(query.ResourceId, "resourceId", required: false)
        .Defined(query.Status, "status")
        .Optional(query.BookedBy, "bookedBy", AuditEntry.ActorMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<SeriesDto>> ListAsync(SeriesQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var series = db.Series.AsNoTracking();
        if (query.ResourceId is { } resourceId)
        {
            series = series.Where(s => s.ResourceId == resourceId);
        }

        if (query.Status is { } status)
        {
            series = series.Where(s => s.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.BookedBy))
        {
            var bookedBy = SearchPattern.Exact(query.BookedBy);
            series = series.Where(s => EF.Functions.Like(s.BookedBy, bookedBy, SearchPattern.EscapeCharacter));
        }

        var page = await series.OrderBy(s => s.FirstDate).ThenBy(s => s.Id).ToPagedResultAsync(query, cancellationToken);
        var items = new List<SeriesDto>();
        foreach (var item in page.Items)
        {
            items.Add(await ToDtoAsync(item, cancellationToken));
        }

        return new PagedResult<SeriesDto>(items, page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<SeriesDto> GetAsync(int id, CancellationToken cancellationToken) =>
        await ToDtoAsync(await db.Series.AsNoTracking().FindRequiredAsync(id, BookingSeries.EntityName, cancellationToken), cancellationToken);

    /// <summary>Checks every occurrence of a series without booking anything.</summary>
    public async Task<SeriesPreviewDto> PreviewAsync(CreateSeriesRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var resource = await db.Resources.AsNoTracking().FindRequiredAsync(request.ResourceId!.Value, Resource.EntityName, cancellationToken);
        var (rule, plans) = await PlanAsync(resource, request, cancellationToken);
        return SeriesPreviewDto.From(resource.Id, resource.Code, rule, plans);
    }

    /// <summary>
    /// Books every free occurrence of a series and reports the others. With <see cref="SeriesConflictMode.AllOrNothing"/>
    /// nothing is booked unless every occurrence on an open day is free. Clashes are always recorded.
    /// </summary>
    public Task<SeriesDto> CreateAsync(CreateSeriesRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        return ConcurrencyRetry.RunAsync(db, async () =>
        {
            var resource = await db.Resources.FindRequiredAsync(request.ResourceId!.Value, Resource.EntityName, cancellationToken);
            var (rule, plans) = await PlanAsync(resource, request, cancellationToken);
            var details = new BookingDetails(request.Title!, request.Attendees ?? 1, request.Notes);
            var now = timeProvider.GetUtcNow();
            var conflicts = plans.Where(p => p.Outcome == OccurrenceOutcome.Conflict).ToList();
            var nothingFree = !plans.Any(p => p.Outcome == OccurrenceOutcome.Booked);
            var allRequired = (request.ConflictMode ?? SeriesConflictMode.BookAvailable) == SeriesConflictMode.AllOrNothing;
            if (nothingFree || (allRequired && plans.Any(p => p.IsProblem)))
            {
                db.ConflictRejections.AddRange(conflicts.Select(p => new ConflictRejection(resource.Id, p.Check, details.Title, currentUser.Name, now)));
                await db.SaveChangesAsync(cancellationToken);
                var message = nothingFree
                    ? "None of the occurrences of the series can be booked."
                    : $"{plans.Count(p => p.IsProblem)} occurrence(s) of the series cannot be booked, so nothing was booked.";
                throw new SeriesNotBookedException(SeriesPreviewDto.From(resource.Id, resource.Code, rule, plans), conflicts.Count > 0, message);
            }

            var (series, bookings) = BookingSeries.Create(resource, rule, request.StartTime!.Value, request.EndTime!.Value, details, plans, currentUser.Name, now);
            db.Series.Add(series);
            db.Bookings.AddRange(bookings);
            db.ConflictRejections.AddRange(conflicts.Select(p => new ConflictRejection(resource.Id, p.Check, details.Title, currentUser.Name, now, series)));
            resource.TouchSchedule();
            await db.SaveChangesAsync(cancellationToken);
            return await ToDtoAsync(series, cancellationToken);
        });
    }

    /// <summary>Cancels a series and every booking of it whose cut-off has not passed.</summary>
    public async Task<SeriesCancellationDto> CancelAsync(int id, CancelSeriesRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var series = await db.Series.FindRequiredAsync(id, BookingSeries.EntityName, cancellationToken);
        var bookings = await db.Bookings.Where(b => b.SeriesId == id && b.Status == BookingStatus.Confirmed).ToListAsync(cancellationToken);
        var result = series.Cancel(bookings, currentUser.Name, request.Reason, timeProvider.SiteNow(), timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return new SeriesCancellationDto(
            await ToDtoAsync(series, cancellationToken),
            result.Cancelled.Select(b => b.Id).ToList(),
            result.Kept.Select(b => b.Id).ToList());
    }

    private async Task<(RecurrenceRule Rule, IReadOnlyList<OccurrencePlan> Plans)> PlanAsync(Resource resource, CreateSeriesRequest request, CancellationToken cancellationToken)
    {
        var rule = new RecurrenceRule(request.Frequency!.Value, request.Interval ?? 1, request.FirstDate!.Value, request.Until!.Value, request.DaysOfWeek);
        var from = rule.FirstDate.ToDateTime(TimeOnly.MinValue);
        var to = rule.Until.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var booked = await BookedSlots.NearAsync(db, resource.Id, from, to, resource.BufferMinutes, cancellationToken);
        var plans = SeriesPlanner.Plan(resource, rule, request.StartTime!.Value, request.EndTime!.Value, request.Attendees ?? 1, booked, timeProvider.SiteNow());
        return (rule, plans);
    }

    private async Task<SeriesDto> ToDtoAsync(BookingSeries series, CancellationToken cancellationToken)
    {
        var bookings = await db.Bookings.AsNoTracking()
            .Where(b => b.SeriesId == series.Id)
            .Select(b => new { b.Id, b.OccurrenceDate, b.Status })
            .ToListAsync(cancellationToken);
        var rejections = await db.ConflictRejections.AsNoTracking()
            .Where(r => r.SeriesId == series.Id)
            .Select(r => new { r.Start, r.ConflictingBookingIds })
            .ToListAsync(cancellationToken);
        var bookingsByDate = bookings.ToLookup(b => b.OccurrenceDate);
        var rejectionsByDate = rejections.ToLookup(r => DateOnly.FromDateTime(r.Start));
        var codes = await ResourceCodes.ForAsync(db, [series.ResourceId], cancellationToken);

        var occurrences = series.Occurrences.Select(o =>
        {
            var range = series.RangeOn(o.Date);
            var booking = o.Outcome == OccurrenceOutcome.Booked ? bookingsByDate[o.Date].MinBy(b => b.Id) : null;
            var conflicting = rejectionsByDate[o.Date].SelectMany(r => r.ConflictingBookingIds).Distinct().Order().ToList();
            return new OccurrenceDto(o.Date, range.Start, range.End, o.Outcome, o.Code, o.Message, booking?.Id, booking?.Status, conflicting);
        }).ToList();

        return new SeriesDto(
            series.Id,
            series.ResourceId,
            codes[series.ResourceId],
            series.Title,
            series.Attendees,
            series.Notes,
            series.Frequency,
            series.Interval,
            series.Days,
            series.FirstDate,
            series.Until,
            series.StartTime,
            series.EndTime,
            series.Rule.Describe(),
            series.Status,
            series.BookedBy,
            series.CreatedAt,
            series.CancelledBy,
            series.CancelledAt,
            series.CancellationReason,
            series.CountOf(OccurrenceOutcome.Booked),
            series.CountOf(OccurrenceOutcome.Conflict),
            series.CountOf(OccurrenceOutcome.Unavailable),
            series.CountOf(OccurrenceOutcome.Skipped),
            series.AllowedTransitions,
            occurrences);
    }
}
