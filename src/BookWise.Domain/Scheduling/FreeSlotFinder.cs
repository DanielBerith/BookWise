namespace BookWise.Domain.Scheduling;

/// <summary>
/// Works out when a booking of a given length still fits on one day: within the opening hours, not before
/// <c>notBefore</c>, and clear of every booking plus the buffer. Free windows start and end on the slot grid;
/// any start in a window from its start up to its end less the duration is free.
/// </summary>
public static class FreeSlotFinder
{
    public static IReadOnlyList<TimeRange> FreeWindows(
        TimeRange open,
        IEnumerable<TimeRange> booked,
        int bufferMinutes,
        int durationMinutes,
        DateTime notBefore)
    {
        var blocked = Merge(booked.Select(b => b.Widen(bufferMinutes)).Where(b => b.Overlaps(open)));
        var windows = new List<TimeRange>();
        var cursor = Max(open.Start, notBefore);
        foreach (var block in blocked)
        {
            AddWindow(windows, cursor, Min(block.Start, open.End), durationMinutes);
            cursor = Max(cursor, block.End);
        }

        AddWindow(windows, cursor, open.End, durationMinutes);
        return windows;
    }

    /// <summary>Joins overlapping or touching ranges and orders them.</summary>
    public static IReadOnlyList<TimeRange> Merge(IEnumerable<TimeRange> ranges)
    {
        var merged = new List<TimeRange>();
        foreach (var range in ranges.OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                merged[^1] = new TimeRange(merged[^1].Start, Max(merged[^1].End, range.End));
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    private static void AddWindow(List<TimeRange> windows, DateTime from, DateTime to, int durationMinutes)
    {
        var start = SlotGrid.RoundUp(from);
        var end = SlotGrid.RoundDown(to);
        if (end > start && (end - start).TotalMinutes >= durationMinutes)
        {
            windows.Add(new TimeRange(start, end));
        }
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
