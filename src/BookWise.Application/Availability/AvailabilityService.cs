using BookWise.Application.Abstractions;
using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Application.Resources;
using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Availability;

public sealed record AvailabilityQuery(
    int? ResourceTypeId,
    DateOnly? Date,
    int? DurationMinutes,
    int? Attendees = null,
    TimeOnly? From = null,
    TimeOnly? To = null);

public sealed record NextSlotQuery(
    int? ResourceTypeId,
    int? DurationMinutes,
    int? Attendees = null,
    DateOnly? FromDate = null,
    int? Days = null,
    TimeOnly? From = null,
    TimeOnly? To = null);

public sealed record FreeWindowDto(DateTime From, DateTime To, DateTime LatestStart, int Minutes);

public sealed record FreeResourceDto(
    int ResourceId,
    string Code,
    string Name,
    int Capacity,
    string? Location,
    int BufferMinutes,
    TimeOnly Opens,
    TimeOnly Closes,
    DateTime FirstStart,
    IReadOnlyList<FreeWindowDto> Windows);

/// <summary>Resources of a type with room for a booking of the given length on a date, earliest first.</summary>
public sealed record AvailabilityDto(
    int ResourceTypeId,
    string ResourceTypeCode,
    DateOnly Date,
    int DurationMinutes,
    int Attendees,
    IReadOnlyList<FreeResourceDto> Resources);

/// <summary>The earliest time a booking fits on a resource of the type, searching day by day.</summary>
public sealed record NextSlotDto(
    bool Found,
    int? ResourceId,
    string? ResourceCode,
    DateTime? Start,
    DateTime? End,
    DateOnly SearchedFrom,
    DateOnly SearchedUntil);

public sealed class AvailabilityService(IAppDbContext db, TimeProvider timeProvider)
{
    public const int MinDuration = SlotGrid.Minutes;
    public const int MaxDuration = 24 * 60;
    public const int DefaultSearchDays = 14;
    public const int MaxSearchDays = 60;

    public static ValidationResult Validate(AvailabilityQuery query) => new ValidationBuilder()
        .Id(query.ResourceTypeId, "resourceTypeId")
        .Required(query.Date, "date")
        .Date(query.Date, "date")
        .Duration(query.DurationMinutes)
        .Range(query.Attendees, "attendees", 1, Resource.MaxCapacity)
        .PartOfDay(query.From, query.To)
        .Build();

    public static ValidationResult Validate(NextSlotQuery query) => new ValidationBuilder()
        .Id(query.ResourceTypeId, "resourceTypeId")
        .Duration(query.DurationMinutes)
        .Range(query.Attendees, "attendees", 1, Resource.MaxCapacity)
        .Date(query.FromDate, "fromDate")
        .Range(query.Days, "days", 1, MaxSearchDays)
        .PartOfDay(query.From, query.To)
        .Build();

    /// <summary>Every active resource of the type with room for the booking on the date, with its free windows.</summary>
    public async Task<AvailabilityDto> SearchAsync(AvailabilityQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var type = await db.ResourceTypes.AsNoTracking().FindRequiredAsync(query.ResourceTypeId!.Value, ResourceType.EntityName, cancellationToken);
        var date = query.Date!.Value;
        var duration = query.DurationMinutes!.Value;
        var attendees = query.Attendees ?? 1;
        var found = await FindAsync(type.Id, date, date, duration, attendees, query.From, query.To, cancellationToken);
        var resources = found
            .Select(a => new FreeResourceDto(
                a.Resource.Id,
                a.Resource.Code,
                a.Resource.Name,
                a.Resource.Capacity,
                a.Resource.Location,
                a.Resource.BufferMinutes,
                TimeOnly.FromDateTime(a.Open.Start),
                TimeOnly.FromDateTime(a.Open.End),
                a.FirstStart!.Value,
                a.Windows.Select(w => new FreeWindowDto(w.Start, w.End, w.End.AddMinutes(-duration), (int)w.Duration.TotalMinutes)).ToList()))
            .ToList();
        return new AvailabilityDto(type.Id, type.Code, date, duration, attendees, resources);
    }

    /// <summary>The first slot on any resource of the type, from a date onwards, for up to <see cref="MaxSearchDays"/> days.</summary>
    public async Task<NextSlotDto> NextAsync(NextSlotQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var type = await db.ResourceTypes.AsNoTracking().FindRequiredAsync(query.ResourceTypeId!.Value, ResourceType.EntityName, cancellationToken);
        var today = timeProvider.Today();
        var first = query.FromDate is { } fromDate && fromDate > today ? fromDate : today;
        var last = first.AddDays((query.Days ?? DefaultSearchDays) - 1);
        var duration = query.DurationMinutes!.Value;
        var found = await FindAsync(type.Id, first, last, duration, query.Attendees ?? 1, query.From, query.To, cancellationToken);
        var best = found.FirstOrDefault();
        var slot = best is null ? null : AvailabilityCalculator.FirstSlot(best, duration);
        return new NextSlotDto(best is not null, best?.Resource.Id, best?.Resource.Code, slot?.Start, slot?.End, first, last);
    }

    /// <summary>Availability per resource and day over a range of days, ordered by the earliest free start.</summary>
    private async Task<IReadOnlyList<ResourceAvailability>> FindAsync(
        int typeId,
        DateOnly first,
        DateOnly last,
        int duration,
        int attendees,
        TimeOnly? from,
        TimeOnly? to,
        CancellationToken cancellationToken)
    {
        var resources = await db.Resources.AsNoTracking()
            .Where(r => r.ResourceTypeId == typeId && r.IsActive && r.Capacity >= attendees)
            .ToListAsync(cancellationToken);
        if (resources.Count == 0)
        {
            return [];
        }

        var booked = await BookedSlots.ForResourcesAsync(
            db,
            resources.Select(r => r.Id).ToList(),
            first.ToDateTime(TimeOnly.MinValue),
            last.AddDays(1).ToDateTime(TimeOnly.MinValue),
            resources.Max(r => r.BufferMinutes),
            cancellationToken);
        var now = timeProvider.SiteNow();
        var found = new List<ResourceAvailability>();
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            found.AddRange(resources
                .Select(r => AvailabilityCalculator.For(r, date, booked[r.Id], duration, attendees, now, from, to))
                .OfType<ResourceAvailability>());
        }

        return AvailabilityCalculator.Rank(found);
    }
}

internal static class AvailabilityRules
{
    public static ValidationBuilder Duration(this ValidationBuilder builder, int? minutes) => builder
        .Required(minutes, "durationMinutes")
        .Range(minutes, "durationMinutes", AvailabilityService.MinDuration, AvailabilityService.MaxDuration)
        .Must(minutes is not { } value || value % SlotGrid.Minutes == 0, "durationMinutes", $"Must be a multiple of {SlotGrid.Minutes}.");

    public static ValidationBuilder PartOfDay(this ValidationBuilder builder, TimeOnly? from, TimeOnly? to) => builder
        .Time(from, "from")
        .Time(to, "to")
        .Must(from is not { } start || to is not { } end || end > start, "to", "Must be after from.");
}
