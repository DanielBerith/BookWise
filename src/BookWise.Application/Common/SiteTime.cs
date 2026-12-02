using BookWise.Domain.Scheduling;

namespace BookWise.Application.Common;

/// <summary>
/// All bookings are in one site time. Time zones are not supported yet, so the site time is the clock's UTC
/// time without an offset.
/// </summary>
public static class SiteTime
{
    public const string GridMessage = "Must be on a quarter of an hour (:00, :15, :30 or :45).";

    public static DateTime SiteNow(this TimeProvider timeProvider) =>
        DateTime.SpecifyKind(timeProvider.GetUtcNow().UtcDateTime, DateTimeKind.Unspecified);

    /// <summary>Checks an optional time of day: it must be on the quarter-hour grid.</summary>
    public static ValidationBuilder Time(this ValidationBuilder builder, TimeOnly? value, string field) =>
        value is { } time && !SlotGrid.IsOnGrid(time) ? builder.AddError(field, GridMessage) : builder;

    /// <summary>Checks a required start and end time on the grid, the end after the start.</summary>
    public static ValidationBuilder TimeSpan(this ValidationBuilder builder, TimeOnly? start, TimeOnly? end, string startField, string endField)
    {
        builder.Required(start, startField).Time(start, startField).Required(end, endField).Time(end, endField);
        return start is { } from && end is { } to && to <= from
            ? builder.AddError(endField, $"Must be after {startField}.")
            : builder;
    }
}
