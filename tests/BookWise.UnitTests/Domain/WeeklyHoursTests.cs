using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class WeeklyHoursTests
{
    [Fact]
    public void A_week_is_ordered_from_Monday_to_Sunday()
    {
        var week = WeeklyHours.Validate(Days("09:00", "17:00", DayOfWeek.Sunday, DayOfWeek.Wednesday, DayOfWeek.Monday));

        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Sunday], week.Select(h => h.Day));
    }

    [Fact]
    public void A_week_needs_at_least_one_open_day()
    {
        Assert.Equal("no_opening_hours", CodeOf(() => WeeklyHours.Validate([])));
    }

    [Fact]
    public void A_day_can_only_have_one_set_of_hours()
    {
        var hours = Days("08:00", "12:00", DayOfWeek.Monday).Concat(Days("13:00", "17:00", DayOfWeek.Monday));

        Assert.Equal("duplicate_opening_day", CodeOf(() => WeeklyHours.Validate(hours)));
    }

    [Theory]
    [InlineData("17:00", "09:00")]
    [InlineData("09:00", "09:00")]
    public void The_closing_time_must_be_after_the_opening_time(string opens, string closes)
    {
        Assert.Equal("invalid_opening_hours", CodeOf(() => WeeklyHours.Validate(Days(opens, closes, DayOfWeek.Monday))));
    }

    [Theory]
    [InlineData("08:10", "17:00")]
    [InlineData("08:00", "17:05")]
    public void Opening_hours_are_on_the_quarter_hour_grid(string opens, string closes)
    {
        Assert.Equal("opening_hours_not_on_grid", CodeOf(() => WeeklyHours.Validate(Days(opens, closes, DayOfWeek.Monday))));
    }

    [Fact]
    public void An_unknown_day_is_refused()
    {
        Assert.Equal("invalid_opening_day", CodeOf(() => WeeklyHours.Validate(Days("08:00", "17:00", (DayOfWeek)9))));
    }

    [Fact]
    public void The_hours_of_a_date_are_those_of_its_day_of_the_week()
    {
        var week = WeeklyHours.Validate(Weekdays());

        Assert.Equal(DayOfWeek.Monday, WeeklyHours.On(week, Monday)!.Day);
        Assert.Null(WeeklyHours.On(week, Saturday));
        Assert.Equal(Range(Monday, "08:00", "18:00"), WeeklyHours.On(week, Monday)!.On(Monday));
    }

    [Theory]
    [InlineData(DayOfWeek.Monday, 0)]
    [InlineData(DayOfWeek.Wednesday, 2)]
    [InlineData(DayOfWeek.Saturday, 5)]
    [InlineData(DayOfWeek.Sunday, 6)]
    public void Days_are_counted_from_Monday(DayOfWeek day, int index)
    {
        Assert.Equal(index, WeeklyHours.DayIndex(day));
    }

    [Fact]
    public void A_week_can_be_described()
    {
        var hours = Days("09:00", "13:00", DayOfWeek.Saturday).Concat(Days("08:00", "18:00", DayOfWeek.Friday));

        Assert.Equal("Friday 08:00–18:00, Saturday 09:00–13:00", WeeklyHours.Describe(hours));
    }
}
