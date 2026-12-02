using System.Globalization;

namespace BookWise.Domain.Scheduling;

/// <summary>A period from <see cref="Start"/> up to, but not including, <see cref="End"/>, in site time.</summary>
public readonly record struct TimeRange
{
    public TimeRange(DateTime start, DateTime end)
    {
        if (end <= start)
        {
            throw new ArgumentException("The end must be after the start.", nameof(end));
        }

        Start = start;
        End = end;
    }

    public DateTime Start { get; }

    public DateTime End { get; }

    public TimeSpan Duration => End - Start;

    public DateOnly Date => DateOnly.FromDateTime(Start);

    public static TimeRange On(DateOnly date, TimeOnly start, TimeOnly end) =>
        new(date.ToDateTime(start), date.ToDateTime(end));

    public static TimeRange From(DateTime start, int minutes) => new(start, start.AddMinutes(minutes));

    public bool Overlaps(TimeRange other) => Start < other.End && other.Start < End;

    public bool Contains(TimeRange other) => Start <= other.Start && other.End <= End;

    /// <summary>The range widened by <paramref name="minutes"/> on both sides, the time a booking blocks with its buffer.</summary>
    public TimeRange Widen(int minutes) => new(Start.AddMinutes(-minutes), End.AddMinutes(minutes));

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Start:yyyy-MM-dd HH:mm}–{End:HH:mm}");
}
