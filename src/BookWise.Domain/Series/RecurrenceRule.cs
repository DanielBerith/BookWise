using BookWise.Domain.Common;
using BookWise.Domain.Scheduling;

namespace BookWise.Domain.Series;

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
}

/// <summary>
/// When a recurring booking repeats: every <see cref="Interval"/> days, or every <see cref="Interval"/> weeks on
/// the given days of the week, from <see cref="FirstDate"/> up to and including <see cref="Until"/>.
/// </summary>
public sealed record RecurrenceRule
{
    public const int MaxInterval = 12;
    public const int MaxSpanDays = 365;

    public RecurrenceRule(RecurrenceFrequency frequency, int interval, DateOnly firstDate, DateOnly until, IEnumerable<DayOfWeek>? days = null)
    {
        if (!Enum.IsDefined(frequency))
        {
            throw new BusinessRuleException("invalid_frequency", "The frequency must be Daily or Weekly.");
        }

        Guard.Range(interval, "Interval", 1, MaxInterval);
        if (until < firstDate)
        {
            throw new BusinessRuleException("invalid_series_end", "The end date of a series cannot be before its first date.");
        }

        if (until.DayNumber - firstDate.DayNumber > MaxSpanDays)
        {
            throw new BusinessRuleException("series_too_long", $"A series can run for at most {MaxSpanDays} days.");
        }

        var chosen = (days ?? []).ToList();
        if (frequency == RecurrenceFrequency.Daily && chosen.Count > 0)
        {
            throw new BusinessRuleException("days_not_allowed", "Days of the week can only be chosen for a weekly series.");
        }

        if (chosen.Count != chosen.Distinct().Count())
        {
            throw new BusinessRuleException("duplicate_days", "A day of the week can only be chosen once.");
        }

        if (chosen.Any(d => !Enum.IsDefined(d)))
        {
            throw new BusinessRuleException("invalid_opening_day", "The day of the week is not valid.");
        }

        Frequency = frequency;
        Interval = interval;
        FirstDate = firstDate;
        Until = until;
        Days = frequency == RecurrenceFrequency.Weekly
            ? (chosen.Count == 0 ? [firstDate.DayOfWeek] : chosen.OrderBy(WeeklyHours.DayIndex).ToArray())
            : [];
    }

    public RecurrenceFrequency Frequency { get; }

    public int Interval { get; }

    public DateOnly FirstDate { get; }

    public DateOnly Until { get; }

    /// <summary>The days of the week a weekly series falls on, Monday first; empty for a daily series.</summary>
    public IReadOnlyList<DayOfWeek> Days { get; }

    /// <summary>The dates of every occurrence, in order.</summary>
    public IEnumerable<DateOnly> Dates()
    {
        if (Frequency == RecurrenceFrequency.Daily)
        {
            for (var date = FirstDate; date <= Until; date = date.AddDays(Interval))
            {
                yield return date;
            }

            yield break;
        }

        var weekStart = FirstDate.AddDays(-WeeklyHours.DayIndex(FirstDate.DayOfWeek));
        for (; weekStart <= Until; weekStart = weekStart.AddDays(7 * Interval))
        {
            foreach (var day in Days)
            {
                var date = weekStart.AddDays(WeeklyHours.DayIndex(day));
                if (date >= FirstDate && date <= Until)
                {
                    yield return date;
                }
            }
        }
    }

    public string Describe()
    {
        var every = Frequency == RecurrenceFrequency.Daily
            ? (Interval == 1 ? "Every day" : $"Every {Interval} days")
            : (Interval == 1 ? "Every week" : $"Every {Interval} weeks") + " on " + string.Join(", ", Days);
        return $"{every} from {FirstDate:yyyy-MM-dd} to {Until:yyyy-MM-dd}";
    }
}
