using BookWise.Domain.Scheduling;
using BookWise.Domain.Series;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class SeriesPlannerTests
{
    private static IReadOnlyList<OccurrencePlan> Plan(
        RecurrenceRule rule,
        string start = "09:00",
        string end = "10:00",
        int attendees = 1,
        IEnumerable<BookedSlot>? booked = null,
        BookWise.Domain.Resources.Resource? resource = null) =>
        SeriesPlanner.Plan(resource ?? Room(), rule, T(start), T(end), attendees, booked ?? [], Now);

    [Fact]
    public void Every_free_occurrence_is_planned_for_booking()
    {
        var plans = Plan(new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Tuesday, Tuesday.AddDays(14)));

        Assert.Equal(3, plans.Count);
        Assert.All(plans, p => Assert.Equal(OccurrenceOutcome.Booked, p.Outcome));
        Assert.All(plans, p => Assert.Null(p.Code));
        Assert.Equal(Range(Tuesday.AddDays(7), "09:00", "10:00"), plans[1].Range);
    }

    [Fact]
    public void Days_the_resource_is_closed_are_skipped_without_being_a_problem()
    {
        var plans = Plan(new RecurrenceRule(RecurrenceFrequency.Daily, 1, Tuesday, Tuesday.AddDays(6)));

        Assert.Equal(
            [OccurrenceOutcome.Booked, OccurrenceOutcome.Booked, OccurrenceOutcome.Booked, OccurrenceOutcome.Booked, OccurrenceOutcome.Skipped, OccurrenceOutcome.Skipped, OccurrenceOutcome.Booked],
            plans.Select(p => p.Outcome));
        Assert.False(plans[4].IsProblem);
        Assert.Equal("closed", plans[4].Code);
    }

    [Fact]
    public void A_clash_is_reported_for_the_occurrence_it_affects()
    {
        var booked = new[] { Slot(12, Tuesday.AddDays(7), "09:30", "10:30") };

        var plans = Plan(new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Tuesday, Tuesday.AddDays(14)), booked: booked);

        Assert.Equal([OccurrenceOutcome.Booked, OccurrenceOutcome.Conflict, OccurrenceOutcome.Booked], plans.Select(p => p.Outcome));
        Assert.True(plans[1].IsProblem);
        Assert.Equal("booking_conflict", plans[1].Code);
        Assert.Equal([12], plans[1].Check.Conflicts.Select(c => c.BookingId));
        Assert.Equal("The time overlaps booking 12 (2026-03-24 09:30–10:30).", plans[1].Message);
    }

    [Fact]
    public void A_day_with_shorter_hours_makes_its_occurrence_unavailable()
    {
        var room = Room(hours: Weekdays().Concat(Days("09:00", "13:00", DayOfWeek.Saturday)));

        var plans = Plan(new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Monday, Saturday, [DayOfWeek.Monday, DayOfWeek.Saturday]), "12:00", "14:00", resource: room);

        Assert.Equal([OccurrenceOutcome.Booked, OccurrenceOutcome.Unavailable], plans.Select(p => p.Outcome));
        Assert.Equal("outside_opening_hours", plans[1].Code);
        Assert.Equal("Resource ROOM-A is open 09:00–13:00 on Saturdays.", plans[1].Message);
    }

    [Fact]
    public void An_occurrence_today_whose_time_has_passed_is_unavailable()
    {
        var plans = Plan(new RecurrenceRule(RecurrenceFrequency.Daily, 1, Monday, Tuesday), "08:00", "09:00");

        Assert.Equal([OccurrenceOutcome.Unavailable, OccurrenceOutcome.Booked], plans.Select(p => p.Outcome));
        Assert.Equal("in_past", plans[0].Code);
    }

    [Fact]
    public void Occurrences_of_one_series_cannot_clash_with_each_other()
    {
        var room = Room(buffer: 120, hours: EveryDay("00:00", "23:45"));

        var plans = Plan(new RecurrenceRule(RecurrenceFrequency.Daily, 1, Tuesday, Tuesday.AddDays(3)), "00:00", "23:45", resource: room);

        Assert.Equal([OccurrenceOutcome.Booked, OccurrenceOutcome.Conflict, OccurrenceOutcome.Booked, OccurrenceOutcome.Conflict], plans.Select(p => p.Outcome));
        Assert.Contains("another occurrence of the series", plans[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rules_that_are_the_same_every_time_fail_the_whole_series()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Tuesday, Tuesday.AddDays(14));

        Assert.Equal("over_capacity", CodeOf(() => Plan(rule, attendees: 9)));
        Assert.Equal("not_on_grid", CodeOf(() => Plan(rule, "09:10", "10:00")));
        Assert.Equal("invalid_time_range", CodeOf(() => Plan(rule, "10:00", "09:00")));
    }

    [Fact]
    public void A_series_cannot_start_in_the_past_or_end_more_than_a_year_ahead()
    {
        Assert.Equal("in_past", CodeOf(() => Plan(new RecurrenceRule(RecurrenceFrequency.Daily, 1, Monday.AddDays(-1), Tuesday))));
        Assert.Equal("too_far_ahead", CodeOf(() => Plan(new RecurrenceRule(RecurrenceFrequency.Weekly, 1, Tuesday, Monday.AddDays(366)))));
    }

    [Fact]
    public void An_inactive_resource_cannot_take_a_series()
    {
        var room = Room();
        room.Deactivate(0);

        Assert.Equal("resource_inactive", CodeOf(() => Plan(new RecurrenceRule(RecurrenceFrequency.Daily, 1, Tuesday, Wednesday), resource: room)));
    }
}
