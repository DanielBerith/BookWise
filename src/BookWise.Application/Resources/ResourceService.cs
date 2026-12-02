using BookWise.Application.Abstractions;
using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Resources;

public sealed class ResourceService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateResourceRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Resource.CodeMaxLength)
        .Required(request.Name, "name", Resource.NameMaxLength)
        .Id(request.ResourceTypeId, "resourceTypeId")
        .Required(request.Capacity, "capacity")
        .Range(request.Capacity, "capacity", 1, Resource.MaxCapacity)
        .Optional(request.Location, "location", Resource.LocationMaxLength)
        .Buffer(request.BufferMinutes)
        .Range(request.CancellationCutoffHours, "cancellationCutoffHours", 0, Resource.MaxCancellationCutoffHours)
        .OpeningHours(request.OpeningHours, "openingHours")
        .Build();

    public static ValidationResult Validate(UpdateResourceRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Resource.NameMaxLength)
        .Id(request.ResourceTypeId, "resourceTypeId")
        .Required(request.Capacity, "capacity")
        .Range(request.Capacity, "capacity", 1, Resource.MaxCapacity)
        .Optional(request.Location, "location", Resource.LocationMaxLength)
        .Required(request.BufferMinutes, "bufferMinutes")
        .Buffer(request.BufferMinutes)
        .Required(request.CancellationCutoffHours, "cancellationCutoffHours")
        .Range(request.CancellationCutoffHours, "cancellationCutoffHours", 0, Resource.MaxCancellationCutoffHours)
        .Build();

    public static ValidationResult Validate(SetOpeningHoursRequest request) => new ValidationBuilder()
        .OpeningHours(request.OpeningHours, "openingHours")
        .Build();

    public static ValidationResult Validate(ResourceQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Id(query.ResourceTypeId, "resourceTypeId", required: false)
        .Range(query.MinCapacity, "minCapacity", 1, Resource.MaxCapacity)
        .Paging(query)
        .Build();

    public static ValidationResult Validate(SlotCheckQuery query) => new ValidationBuilder()
        .Required(query.Date, "date")
        .Date(query.Date, "date")
        .Required(query.StartTime, "startTime")
        .Required(query.EndTime, "endTime")
        .Must(query.StartTime is not { } start || query.EndTime is not { } end || end > start, "endTime", "Must be after startTime.")
        .Range(query.Attendees, "attendees", 1, Resource.MaxCapacity)
        .Id(query.ExcludeBookingId, "excludeBookingId", required: false)
        .Build();

    public async Task<PagedResult<ResourceDto>> ListAsync(ResourceQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var resources = db.Resources.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            resources = resources.Where(r =>
                EF.Functions.Like(r.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(r.Name, pattern, SearchPattern.EscapeCharacter)
                || (r.Location != null && EF.Functions.Like(r.Location, pattern, SearchPattern.EscapeCharacter)));
        }

        if (query.ResourceTypeId is { } typeId)
        {
            resources = resources.Where(r => r.ResourceTypeId == typeId);
        }

        if (query.IsActive is { } isActive)
        {
            resources = resources.Where(r => r.IsActive == isActive);
        }

        if (query.MinCapacity is { } minCapacity)
        {
            resources = resources.Where(r => r.Capacity >= minCapacity);
        }

        var page = await resources.OrderBy(r => r.Code).ToPagedResultAsync(query, cancellationToken);
        var types = await TypeCodesAsync(page.Items.Select(r => r.ResourceTypeId), cancellationToken);
        return new PagedResult<ResourceDto>(
            page.Items.Select(r => ResourceDto.From(r, types[r.ResourceTypeId])).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<ResourceDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var resource = await db.Resources.AsNoTracking().FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        return await ToDtoAsync(resource, cancellationToken);
    }

    public async Task<ResourceDto> CreateAsync(CreateResourceRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        await EnsureTypeExistsAsync(request.ResourceTypeId!.Value, cancellationToken);
        var resource = new Resource(
            request.Code!,
            Details(request.Name, request.ResourceTypeId, request.Capacity, request.Location, request.BufferMinutes ?? 0, request.CancellationCutoffHours ?? 0),
            OpeningHoursRules.ToDomain(request.OpeningHours!),
            timeProvider.GetUtcNow());
        if (await db.Resources.AnyAsync(r => r.Code == resource.Code, cancellationToken))
        {
            throw new ConflictException($"Resource code {resource.Code} is already in use.");
        }

        db.Resources.Add(resource);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(resource, cancellationToken);
    }

    /// <summary>Changes the details; the capacity cannot drop below an upcoming booking. Existing bookings keep their buffer and cut-off.</summary>
    public async Task<ResourceDto> UpdateAsync(int id, UpdateResourceRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var resource = await db.Resources.FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        await EnsureTypeExistsAsync(request.ResourceTypeId!.Value, cancellationToken);
        var largest = await Upcoming(id).MaxAsync(b => (int?)b.Attendees, cancellationToken) ?? 0;
        resource.Update(
            Details(request.Name, request.ResourceTypeId, request.Capacity, request.Location, request.BufferMinutes!.Value, request.CancellationCutoffHours!.Value),
            largest);
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(resource, cancellationToken);
    }

    /// <summary>Replaces the weekly opening hours; every upcoming booking must still fit within them.</summary>
    public async Task<ResourceDto> SetOpeningHoursAsync(int id, SetOpeningHoursRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var resource = await db.Resources.FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        var upcoming = await Upcoming(id).Select(b => new { b.Start, b.End }).ToListAsync(cancellationToken);
        resource.SetOpeningHours(OpeningHoursRules.ToDomain(request.OpeningHours!), upcoming.Select(b => new TimeRange(b.Start, b.End)));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(resource, cancellationToken);
    }

    public async Task<ResourceDto> DeactivateAsync(int id, CancellationToken cancellationToken)
    {
        var resource = await db.Resources.FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        resource.Deactivate(await Upcoming(id).CountAsync(cancellationToken));
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(resource, cancellationToken);
    }

    public async Task<ResourceDto> ActivateAsync(int id, CancellationToken cancellationToken)
    {
        var resource = await db.Resources.FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        resource.Activate();
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(resource, cancellationToken);
    }

    /// <summary>The bookings on a resource on one day, the time their buffer blocks, and the free windows left.</summary>
    public async Task<ScheduleDto> ScheduleAsync(int id, DateOnly? date, CancellationToken cancellationToken)
    {
        new ValidationBuilder().Date(date, "date").Build().ThrowIfInvalid();

        var resource = await db.Resources.AsNoTracking().FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        var day = date ?? timeProvider.Today();
        var dayStart = day.ToDateTime(TimeOnly.MinValue);
        var dayEnd = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var nearby = await db.Bookings.AsNoTracking()
            .Where(b => b.ResourceId == id
                && b.Status == BookingStatus.Confirmed
                && b.Start < dayEnd.AddMinutes(resource.BufferMinutes)
                && b.End > dayStart.AddMinutes(-resource.BufferMinutes))
            .OrderBy(b => b.Start)
            .ToListAsync(cancellationToken);

        var open = resource.OpenOn(day);
        var free = open is { } hours && resource.IsActive
            ? FreeSlotFinder.FreeWindows(hours, nearby.Select(b => b.Range), resource.BufferMinutes, SlotGrid.Minutes, timeProvider.SiteNow())
            : [];
        var bookings = nearby
            .Where(b => b.Date == day)
            .Select(b => new ScheduledBookingDto(
                b.Id,
                b.Start,
                b.End,
                b.Start.AddMinutes(-resource.BufferMinutes),
                b.End.AddMinutes(resource.BufferMinutes),
                b.Title,
                b.Attendees,
                b.BookedBy,
                b.SeriesId))
            .ToList();
        var opening = WeeklyHours.On(resource.OpeningHours, day);
        return new ScheduleDto(resource.Id, resource.Code, day, opening is not null, opening?.Opens, opening?.Closes, resource.BufferMinutes, bookings, WindowDto.Of(free));
    }

    /// <summary>Whether a time can be booked, without booking it; a booking being moved can be left out of the check.</summary>
    public async Task<SlotCheckDto> CheckAsync(int id, SlotCheckQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var resource = await db.Resources.AsNoTracking().FindRequiredAsync(id, Resource.EntityName, cancellationToken);
        resource.EnsureActive();
        var range = TimeRange.On(query.Date!.Value, query.StartTime!.Value, query.EndTime!.Value);
        var booked = await BookedSlots.NearAsync(db, id, range.Start, range.End, resource.BufferMinutes, cancellationToken, query.ExcludeBookingId);
        var check = SlotChecker.Check(resource, range, query.Attendees ?? 1, booked, timeProvider.SiteNow());
        return SlotCheckDto.From(id, check);
    }

    private IQueryable<Booking> Upcoming(int resourceId)
    {
        var now = timeProvider.SiteNow();
        return db.Bookings.Where(b => b.ResourceId == resourceId && b.Status == BookingStatus.Confirmed && b.End > now);
    }

    private async Task EnsureTypeExistsAsync(int typeId, CancellationToken cancellationToken)
    {
        if (!await db.ResourceTypes.AnyAsync(t => t.Id == typeId, cancellationToken))
        {
            throw new NotFoundException(ResourceType.EntityName, typeId);
        }
    }

    private async Task<ResourceDto> ToDtoAsync(Resource resource, CancellationToken cancellationToken)
    {
        var types = await TypeCodesAsync([resource.ResourceTypeId], cancellationToken);
        return ResourceDto.From(resource, types[resource.ResourceTypeId]);
    }

    private async Task<Dictionary<int, string>> TypeCodesAsync(IEnumerable<int> typeIds, CancellationToken cancellationToken)
    {
        var ids = typeIds.Distinct().ToList();
        return await db.ResourceTypes.AsNoTracking().Where(t => ids.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Code, cancellationToken);
    }

    private static ResourceDetails Details(string? name, int? typeId, int? capacity, string? location, int bufferMinutes, int cutoffHours) =>
        new(name!, typeId!.Value, capacity!.Value, location, bufferMinutes, cutoffHours);
}

internal static class ResourceRules
{
    public static ValidationBuilder Buffer(this ValidationBuilder builder, int? bufferMinutes) => builder
        .Range(bufferMinutes, "bufferMinutes", 0, Resource.MaxBufferMinutes)
        .Must(bufferMinutes is not { } buffer || buffer % Resource.BufferStepMinutes == 0, "bufferMinutes", $"Must be a multiple of {Resource.BufferStepMinutes}.");
}
