using BookWise.Domain.Series;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class RecurrenceRuleTests
{
    [Fact]
    public void A_daily_series_falls_on_every_day_up_to_and_including_the_end()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Daily, 1, Monday, Monday.AddDays(3));

        Assert.Equal([Monday, Tuesday, Wednesday, Monday.AddDays(3)], rule.Dates());
        Assert.Empty(rule.Days);
    }

    [Fact]
    public void A_daily_series_can_skip_days()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Daily, 3, Monday, Monday.AddDays(10));

        Assert.Equal([Monday, Monday.AddDays(3), Monday.AddDays(6), Monday.AddDays(9)], rule.Dates());
    }

    [Fact]
    public void A_weekly_series_falls_on_the_weekday_of_its_first_date_by_default()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Wednesday, Wednesday.AddDays(21));

        Assert.Equal([DayOfWeek.Wednesday], rule.Days);
        Assert.Equal([Wednesday, Wednesday.AddDays(7), Wednesday.AddDays(14), Wednesday.AddDays(21)], rule.Dates());
    }

    [Fact]
    public void A_weekly_series_can_fall_on_several_days()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Monday, Monday.AddDays(13), [DayOfWeek.Thursday, DayOfWeek.Monday]);

        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Thursday], rule.Days);
        Assert.Equal([Monday, Monday.AddDays(3), Monday.AddDays(7), Monday.AddDays(10)], rule.Dates());
    }

    [Fact]
    public void Days_before_the_first_date_in_its_week_are_left_out()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Wednesday, Wednesday.AddDays(7), [DayOfWeek.Monday, DayOfWeek.Friday]);

        Assert.Equal([Monday.AddDays(4), Monday.AddDays(7)], rule.Dates());
    }

    [Fact]
    public void A_weekly_series_can_run_every_other_week()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 2, Monday, Monday.AddDays(35));

        Assert.Equal([Monday, Monday.AddDays(14), Monday.AddDays(28)], rule.Dates());
    }

    [Fact]
    public void Sunday_comes_last_in_the_week()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Monday, Monday.AddDays(6), [DayOfWeek.Sunday, DayOfWeek.Monday]);

        Assert.Equal([Monday, Monday.AddDays(6)], rule.Dates());
    }

    [Fact]
    public void A_series_of_one_day_has_one_occurrence()
    {
        Assert.Single(new RecurrenceRule(RecurrenceFrequency.Daily, 1, Monday, Monday).Dates());
    }

    [Fact]
    public void A_series_cannot_end_before_it_starts()
    {
        Assert.Equal("invalid_series_end", CodeOf(() => new RecurrenceRule(RecurrenceFrequency.Daily, 1, Tuesday, Monday)));
    }

    [Fact]
    public void A_series_runs_for_at_most_a_year()
    {
        Assert.Equal("series_too_long", CodeOf(() => new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Monday, Monday.AddDays(366))));
        Assert.Equal(53, new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Monday, Monday.AddDays(365)).Dates().Count());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void The_interval_is_between_one_and_twelve(int interval)
    {
        Assert.Equal("out_of_range", CodeOf(() => new RecurrenceRule(RecurrenceFrequency.Daily, interval, Monday, Tuesday)));
    }

    [Fact]
    public void Days_of_the_week_are_only_for_weekly_series()
    {
        Assert.Equal("days_not_allowed", CodeOf(() => new RecurrenceRule(RecurrenceFrequency.Daily, 1, Monday, Tuesday, [DayOfWeek.Monday])));
    }

    [Fact]
    public void A_day_of_the_week_can_only_be_chosen_once()
    {
        Assert.Equal("duplicate_days", CodeOf(() => new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Monday, Tuesday, [DayOfWeek.Monday, DayOfWeek.Monday])));
    }

    [Fact]
    public void An_unknown_frequency_is_refused()
    {
        Assert.Equal("invalid_frequency", CodeOf(() => new RecurrenceRule((RecurrenceFrequency)5, 1, Monday, Tuesday)));
    }

    [Fact]
    public void A_rule_can_be_described()
    {
        Assert.Equal("Every day from 2026-03-16 to 2026-03-20", new RecurrenceRule(RecurrenceFrequency.Daily, 1, Monday, Monday.AddDays(4)).Describe());
        Assert.Equal("Every 2 days from 2026-03-16 to 2026-03-20", new RecurrenceRule(RecurrenceFrequency.Daily, 2, Monday, Monday.AddDays(4)).Describe());
        Assert.Equal(
            "Every 2 weeks on Monday, Friday from 2026-03-16 to 2026-04-24",
            new RecurrenceRule(RecurrenceFrequency.Weekly, 2, Monday, Monday.AddDays(39), [DayOfWeek.Friday, DayOfWeek.Monday]).Describe());
    }
}
