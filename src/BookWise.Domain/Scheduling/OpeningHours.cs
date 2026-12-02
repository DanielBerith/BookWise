using System.Globalization;
using BookWise.Domain.Common;

namespace BookWise.Domain.Scheduling;

/// <summary>The hours a resource can be booked on one day of the week.</summary>
public sealed record OpeningHours(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes)
{
    public TimeRange On(DateOnly date) => TimeRange.On(date, Opens, Closes);

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Day} {Opens:HH\\:mm}–{Closes:HH\\:mm}");
}

/// <summary>A week of opening hours: at most one period per day; a day without one is closed.</summary>
public static class WeeklyHours
{
    /// <summary>Checks a week of opening hours and returns it ordered from Monday to Sunday.</summary>
    public static IReadOnlyList<OpeningHours> Validate(IEnumerable<OpeningHours> hours)
    {
        var week = hours.OrderBy(h => DayIndex(h.Day)).ToList();
        if (week.Count == 0)
        {
            throw new BusinessRuleException("no_opening_hours", "A resource needs opening hours on at least one day.");
        }

        var repeated = week.GroupBy(h => h.Day).FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null)
        {
            throw new BusinessRuleException("duplicate_opening_day", $"{repeated.Key} has more than one set of opening hours.");
        }

        foreach (var day in week)
        {
            if (!Enum.IsDefined(day.Day))
            {
                throw new BusinessRuleException("invalid_opening_day", "The day of the week is not valid.");
            }

            if (day.Closes <= day.Opens)
            {
                throw new BusinessRuleException("invalid_opening_hours", $"On {day.Day} the closing time must be after the opening time.");
            }

            if (!SlotGrid.IsOnGrid(day.Opens) || !SlotGrid.IsOnGrid(day.Closes))
            {
                throw new BusinessRuleException("opening_hours_not_on_grid", $"On {day.Day} the opening hours must be on a quarter of an hour.");
            }
        }

        return week;
    }

    public static OpeningHours? On(IEnumerable<OpeningHours> hours, DateOnly date) =>
        hours.FirstOrDefault(h => h.Day == date.DayOfWeek);

    /// <summary>Monday first, Sunday last.</summary>
    public static int DayIndex(DayOfWeek day) => ((int)day + 6) % 7;

    public static string Describe(IEnumerable<OpeningHours> hours) =>
        string.Join(", ", hours.OrderBy(h => DayIndex(h.Day)).Select(h => h.ToString()));
}
