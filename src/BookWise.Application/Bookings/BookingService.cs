using BookWise.Application.Abstractions;
using BookWise.Application.Common;
using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Bookings;

public sealed class BookingService(IAppDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateBookingRequest request) => new ValidationBuilder()
        .Id(request.ResourceId, "resourceId")
        .Required(request.Date, "date")
        .Date(request.Date, "date")
        .TimeSpan(request.StartTime, request.EndTime, "startTime", "endTime")
        .Required(request.Title, "title", Booking.TitleMaxLength)
        .Range(request.Attendees, "attendees", 1, Resource.MaxCapacity)
        .Optional(request.Notes, "notes", Booking.NotesMaxLength)
        .Build();

    public static ValidationResult Validate(ChangeBookingRequest request) => new ValidationBuilder()
        .Required(request.Date, "date")
        .Date(request.Date, "date")
        .TimeSpan(request.StartTime, request.EndTime, "startTime", "endTime")
        .Required(request.Title, "title", Booking.TitleMaxLength)
        .Range(request.Attendees, "attendees", 1, Resource.MaxCapacity)
        .Optional(request.Notes, "notes", Booking.NotesMaxLength)
        .Build();

    public static ValidationResult Validate(CancelBookingRequest request) => new ValidationBuilder()
        .Optional(request.Reason, "reason", Booking.ReasonMaxLength)
        .Build();

    public static ValidationResult Validate(BookingQuery query) => new ValidationBuilder()
        .Id(query.ResourceId, "resourceId", required: false)
        .Id(query.ResourceTypeId, "resourceTypeId", required: false)
        .Id(query.SeriesId, "seriesId", required: false)
        .Defined(query.Status, "status")
        .Optional(query.BookedBy, "bookedBy", AuditEntry.ActorMaxLength)
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    public async Task<PagedResult<BookingDto>> ListAsync(BookingQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var bookings = db.Bookings.AsNoTracking();
        if (query.ResourceId is { } resourceId)
        {
            bookings = bookings.Where(b => b.ResourceId == resourceId);
        }

        if (query.ResourceTypeId is { } typeId)
        {
            bookings = bookings.Where(b => db.Resources.Any(r => r.Id == b.ResourceId && r.ResourceTypeId == typeId));
        }

        if (query.SeriesId is { } seriesId)
        {
            bookings = bookings.Where(b => b.SeriesId == seriesId);
        }

        if (query.Status is { } status)
        {
            bookings = bookings.Where(b => b.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.BookedBy))
        {
            var bookedBy = SearchPattern.Exact(query.BookedBy);
            bookings = bookings.Where(b => EF.Functions.Like(b.BookedBy, bookedBy, SearchPattern.EscapeCharacter));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            bookings = bookings.Where(b => EF.Functions.Like(b.Title, pattern, SearchPattern.EscapeCharacter));
        }

        if (query.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            bookings = bookings.Where(b => b.Start >= start);
        }

        if (query.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
            bookings = bookings.Where(b => b.Start < end);
        }

        var page = await bookings.OrderBy(b => b.Start).ThenBy(b => b.Id).ToPagedResultAsync(query, cancellationToken);
        var codes = await ResourceCodes.ForAsync(db, page.Items.Select(b => b.ResourceId), cancellationToken);
        var now = timeProvider.SiteNow();
        return new PagedResult<BookingDto>(
            page.Items.Select(b => BookingDto.From(b, codes[b.ResourceId], now)).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<BookingDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var booking = await db.Bookings.AsNoTracking().FindRequiredAsync(id, Booking.EntityName, cancellationToken);
        var codes = await ResourceCodes.ForAsync(db, [booking.ResourceId], cancellationToken);
        return BookingDto.From(booking, codes[booking.ResourceId], timeProvider.SiteNow());
    }

    /// <summary>
    /// Books a time on a resource. A time that clashes with another booking or its buffer is turned down with
    /// <see cref="BookingConflictException"/> and the request is recorded; any other broken rule is a 422.
    /// </summary>
    public Task<BookingDto> CreateAsync(CreateBookingRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        return ConcurrencyRetry.RunAsync(db, async () =>
        {
            var resource = await db.Resources.FindRequiredAsync(request.ResourceId!.Value, Resource.EntityName, cancellationToken);
            resource.EnsureActive();
            var range = TimeRange.On(request.Date!.Value, request.StartTime!.Value, request.EndTime!.Value);
            var details = new BookingDetails(request.Title!, request.Attendees ?? 1, request.Notes);
            await EnsureFreeAsync(resource, range, details, null, cancellationToken);

            var booking = new Booking(resource, range, details, currentUser.Name, timeProvider.GetUtcNow());
            resource.TouchSchedule();
            db.Bookings.Add(booking);
            await db.SaveChangesAsync(cancellationToken);
            return BookingDto.From(booking, resource.Code, timeProvider.SiteNow());
        });
    }

    /// <summary>Moves a booking or changes what it is for, until its cancellation cut-off.</summary>
    public Task<BookingDto> ChangeAsync(int id, ChangeBookingRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        return ConcurrencyRetry.RunAsync(db, async () =>
        {
            var booking = await db.Bookings.FindRequiredAsync(id, Booking.EntityName, cancellationToken);
            var resource = await db.Resources.FindRequiredAsync(booking.ResourceId, Resource.EntityName, cancellationToken);
            var now = timeProvider.SiteNow();
            booking.EnsureChangeable(now);
            resource.EnsureActive();

            var range = TimeRange.On(request.Date!.Value, request.StartTime!.Value, request.EndTime!.Value);
            var details = new BookingDetails(request.Title!, request.Attendees ?? booking.Attendees, request.Notes);
            var moved = range != booking.Range;
            if (moved || details.Attendees != booking.Attendees)
            {
                await EnsureFreeAsync(resource, range, details, booking.Id, cancellationToken);
            }

            booking.Change(resource, range, details, now);
            if (moved)
            {
                resource.TouchSchedule();
            }

            await db.SaveChangesAsync(cancellationToken);
            return BookingDto.From(booking, resource.Code, now);
        });
    }

    public async Task<BookingDto> CancelAsync(int id, CancelBookingRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var booking = await db.Bookings.FindRequiredAsync(id, Booking.EntityName, cancellationToken);
        var now = timeProvider.SiteNow();
        booking.Cancel(currentUser.Name, request.Reason, now, timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        var codes = await ResourceCodes.ForAsync(db, [booking.ResourceId], cancellationToken);
        return BookingDto.From(booking, codes[booking.ResourceId], now);
    }

    /// <summary>Checks the time against the rules and other bookings; a clash is recorded and reported.</summary>
    private async Task EnsureFreeAsync(Resource resource, TimeRange range, BookingDetails details, int? bookingId, CancellationToken cancellationToken)
    {
        var booked = await BookedSlots.NearAsync(db, resource.Id, range.Start, range.End, resource.BufferMinutes, cancellationToken, bookingId);
        var check = SlotChecker.Check(resource, range, details.Attendees, booked, timeProvider.SiteNow());
        SlotChecker.EnsureNoRuleBroken(check);
        if (check.Problem != SlotProblem.Conflict)
        {
            return;
        }

        var rejection = new ConflictRejection(resource.Id, check, details.Title, currentUser.Name, timeProvider.GetUtcNow());
        db.ConflictRejections.Add(rejection);
        await db.SaveChangesAsync(cancellationToken);
        throw new BookingConflictException(check, rejection.Id);
    }
}
