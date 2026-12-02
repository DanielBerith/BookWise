namespace BookWise.Domain.Scheduling;

/// <summary>Bookings and opening hours start and end on a quarter of an hour.</summary>
public static class SlotGrid
{
    public const int Minutes = 15;

    public static bool IsOnGrid(DateTime value) => value.Second == 0 && value.Millisecond == 0 && value.Microsecond == 0 && value.Minute % Minutes == 0;

    public static bool IsOnGrid(TimeOnly value) => value.Second == 0 && value.Millisecond == 0 && value.Minute % Minutes == 0;

    /// <summary>The first grid time at or after <paramref name="value"/>.</summary>
    public static DateTime RoundUp(DateTime value)
    {
        var floor = RoundDown(value);
        return floor == value ? value : floor.AddMinutes(Minutes);
    }

    /// <summary>The last grid time at or before <paramref name="value"/>.</summary>
    public static DateTime RoundDown(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute - (value.Minute % Minutes), 0, value.Kind);
}
