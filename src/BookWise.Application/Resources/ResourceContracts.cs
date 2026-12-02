using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;

namespace BookWise.Application.Resources;

public sealed record OpeningHoursDto(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes)
{
    public static IReadOnlyList<OpeningHoursDto> From(IEnumerable<OpeningHours> hours) =>
        hours.Select(h => new OpeningHoursDto(h.Day, h.Opens, h.Closes)).ToList();
}

public sealed record ResourceDto(
    int Id,
    string Code,
    string Name,
    int ResourceTypeId,
    string ResourceTypeCode,
    int Capacity,
    string? Location,
    int BufferMinutes,
    int CancellationCutoffHours,
    bool IsActive,
    IReadOnlyList<OpeningHoursDto> OpeningHours,
    DateTimeOffset CreatedAt)
{
    public static ResourceDto From(Resource resource, string typeCode) => new(
        resource.Id,
        resource.Code,
        resource.Name,
        resource.ResourceTypeId,
        typeCode,
        resource.Capacity,
        resource.Location,
        resource.BufferMinutes,
        resource.CancellationCutoffHours,
        resource.IsActive,
        OpeningHoursDto.From(resource.OpeningHours),
        resource.CreatedAt);
}

public sealed record OpeningHoursRequest(DayOfWeek? Day, TimeOnly? Opens, TimeOnly? Closes);

public sealed record CreateResourceRequest(
    string? Code,
    string? Name,
    int? ResourceTypeId,
    int? Capacity,
    string? Location,
    int? BufferMinutes,
    int? CancellationCutoffHours,
    IReadOnlyList<OpeningHoursRequest>? OpeningHours);

public sealed record UpdateResourceRequest(
    string? Name,
    int? ResourceTypeId,
    int? Capacity,
    string? Location,
    int? BufferMinutes,
    int? CancellationCutoffHours);

public sealed record SetOpeningHoursRequest(IReadOnlyList<OpeningHoursRequest>? OpeningHours);

public sealed record ResourceQuery(
    string? Search = null,
    int? ResourceTypeId = null,
    bool? IsActive = null,
    int? MinCapacity = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

public sealed record WindowDto(DateTime From, DateTime To, int Minutes)
{
    public static IReadOnlyList<WindowDto> Of(IEnumerable<TimeRange> windows) =>
        windows.Select(w => new WindowDto(w.Start, w.End, (int)w.Duration.TotalMinutes)).ToList();
}

public sealed record ScheduledBookingDto(
    int BookingId,
    DateTime Start,
    DateTime End,
    DateTime BlockedFrom,
    DateTime BlockedUntil,
    string Title,
    int Attendees,
    string BookedBy,
    int? SeriesId);

/// <summary>A resource's day: its opening hours, the bookings with the time their buffer blocks, and the free windows left.</summary>
public sealed record ScheduleDto(
    int ResourceId,
    string ResourceCode,
    DateOnly Date,
    bool IsOpen,
    TimeOnly? Opens,
    TimeOnly? Closes,
    int BufferMinutes,
    IReadOnlyList<ScheduledBookingDto> Bookings,
    IReadOnlyList<WindowDto> FreeWindows);

public sealed record SlotCheckQuery(DateOnly? Date, TimeOnly? StartTime, TimeOnly? EndTime, int? Attendees = null, int? ExcludeBookingId = null);

public sealed record SlotCheckDto(
    int ResourceId,
    DateTime Start,
    DateTime End,
    bool IsFree,
    string? Code,
    string? Message,
    IReadOnlyList<ConflictDto> Conflicts)
{
    public static SlotCheckDto From(int resourceId, SlotCheck check) => new(
        resourceId,
        check.Range.Start,
        check.Range.End,
        check.IsFree,
        check.Code,
        check.Message,
        ConflictDto.From(check.Conflicts));
}

public static class OpeningHoursRules
{
    public static ValidationBuilder OpeningHours(this ValidationBuilder builder, IReadOnlyList<OpeningHoursRequest>? hours, string field)
    {
        if (hours is null || hours.Count == 0)
        {
            return builder.AddError(field, "Required.");
        }

        builder.Must(hours.Count <= 7, field, "Can have at most 7 items, one per day.");
        for (var i = 0; i < hours.Count; i++)
        {
            var item = hours[i];
            var prefix = $"{field}[{i}]";
            if (item is null)
            {
                builder.AddError(prefix, "Required.");
                continue;
            }

            builder
                .Required(item.Day, $"{prefix}.day")
                .Defined(item.Day, $"{prefix}.day")
                .TimeSpan(item.Opens, item.Closes, $"{prefix}.opens", $"{prefix}.closes");
        }

        return builder;
    }

    public static IReadOnlyList<OpeningHours> ToDomain(IEnumerable<OpeningHoursRequest> hours) =>
        hours.Select(h => new OpeningHours(h.Day!.Value, h.Opens!.Value, h.Closes!.Value)).ToList();
}
