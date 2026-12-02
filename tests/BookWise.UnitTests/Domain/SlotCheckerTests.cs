using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class SlotCheckerTests
{
    private static SlotCheck Check(TimeRange range, int attendees = 1, params BookedSlot[] booked) =>
        SlotChecker.Check(Room(capacity: 8, buffer: 15), range, attendees, booked, Now);

    [Fact]
    public void A_time_within_the_hours_and_clear_of_bookings_is_free()
    {
        var check = Check(Range(Tuesday, "09:00", "10:00"));

        Assert.True(check.IsFree);
        Assert.Equal(SlotProblem.None, check.Problem);
        Assert.Null(check.Code);
        Assert.Null(check.Message);
        Assert.Empty(check.Conflicts);
    }

    [Theory]
    [InlineData("09:10", "10:00")]
    [InlineData("09:00", "09:50")]
    public void Bookings_start_and_end_on_the_grid(string start, string end)
    {
        var range = new TimeRange(At(Tuesday, start), At(Tuesday, end));

        Assert.Equal("not_on_grid", Check(range).Code);
    }

    [Fact]
    public void A_booking_cannot_run_into_the_next_day()
    {
        var check = Check(new TimeRange(At(Tuesday, "23:00"), At(Wednesday, "01:00")));

        Assert.Equal(SlotProblem.SpansDays, check.Problem);
        Assert.Equal("spans_days", check.Code);
    }

    [Fact]
    public void A_booking_ending_at_midnight_stays_on_its_day()
    {
        var check = Check(new TimeRange(At(Tuesday, "23:00"), At(Wednesday, "00:00")));

        Assert.Equal(SlotProblem.OutsideOpeningHours, check.Problem);
    }

    [Fact]
    public void A_time_that_has_started_cannot_be_booked()
    {
        var check = Check(Range(Monday, "08:45", "09:30"));

        Assert.Equal("in_past", check.Code);
        Assert.Equal("The time 2026-03-16 08:45–09:30 has already started.", check.Message);
    }

    [Fact]
    public void A_time_starting_now_can_still_be_booked()
    {
        Assert.True(Check(Range(Monday, "09:00", "10:00")).IsFree);
    }

    [Fact]
    public void Bookings_can_be_made_at_most_a_year_ahead()
    {
        var lastDay = Monday.AddDays(SlotChecker.MaxDaysAhead);
        var tooFar = Monday.AddDays(SlotChecker.MaxDaysAhead + 3);

        Assert.Equal(DayOfWeek.Tuesday, lastDay.DayOfWeek);
        Assert.True(Check(Range(lastDay, "09:00", "10:00")).IsFree);
        Assert.Equal("too_far_ahead", Check(Range(tooFar, "09:00", "10:00")).Code);
    }

    [Fact]
    public void A_booking_cannot_be_for_more_people_than_the_resource_holds()
    {
        var check = Check(Range(Tuesday, "09:00", "10:00"), attendees: 9);

        Assert.Equal("over_capacity", check.Code);
        Assert.Equal("Resource ROOM-A holds 8; 9 were requested.", check.Message);
        Assert.True(Check(Range(Tuesday, "09:00", "10:00"), attendees: 8).IsFree);
    }

    [Fact]
    public void A_resource_cannot_be_booked_on_a_closed_day()
    {
        var check = Check(Range(Saturday, "09:00", "10:00"));

        Assert.Equal("closed", check.Code);
        Assert.Equal("Resource ROOM-A is closed on Saturdays.", check.Message);
    }

    [Theory]
    [InlineData("07:45", "09:00")]
    [InlineData("17:30", "18:15")]
    public void A_booking_must_fit_within_the_opening_hours(string start, string end)
    {
        var check = Check(Range(Tuesday, start, end));

        Assert.Equal("outside_opening_hours", check.Code);
        Assert.Equal("Resource ROOM-A is open 08:00–18:00 on Tuesdays.", check.Message);
    }

    [Fact]
    public void A_booking_may_fill_the_whole_opening_hours()
    {
        Assert.True(Check(Range(Tuesday, "08:00", "18:00")).IsFree);
    }

    [Fact]
    public void An_overlap_names_the_booking_it_overlaps()
    {
        var check = Check(Range(Tuesday, "09:30", "10:30"), 1, Slot(7, Tuesday, "09:00", "10:00"), Slot(8, Tuesday, "10:30", "11:30"));

        Assert.Equal(SlotProblem.Conflict, check.Problem);
        Assert.Equal("booking_conflict", check.Code);
        Assert.Equal([7, 8], check.Conflicts.Select(c => c.BookingId));
        Assert.Equal("The time overlaps booking 7 (2026-03-17 09:00–10:00).", check.Message);
    }

    [Fact]
    public void A_clash_with_the_buffer_alone_says_so()
    {
        var check = Check(Range(Tuesday, "10:00", "11:00"), 1, Slot(7, Tuesday, "09:00", "10:00"));

        Assert.Equal("The time is within the 15-minute buffer kept around booking 7 (2026-03-17 09:00–10:00).", check.Message);
    }

    [Fact]
    public void A_clash_with_an_occurrence_of_the_same_series_is_named_as_such()
    {
        var check = Check(Range(Tuesday, "09:30", "10:00"), 1, Slot(0, Tuesday, "09:00", "10:00"));

        Assert.Equal("The time overlaps another occurrence of the series (2026-03-17 09:00–10:00).", check.Message);
    }

    [Fact]
    public void The_rules_are_checked_before_the_clashes()
    {
        var check = Check(Range(Tuesday, "09:00", "10:00"), 20, Slot(7, Tuesday, "09:00", "10:00"));

        Assert.Equal(SlotProblem.OverCapacity, check.Problem);
        Assert.Empty(check.Conflicts);
    }

    [Fact]
    public void Broken_rules_throw_but_clashes_are_left_to_the_caller()
    {
        var rule = Check(Range(Saturday, "09:00", "10:00"));
        var clash = Check(Range(Tuesday, "09:00", "10:00"), 1, Slot(7, Tuesday, "09:00", "10:00"));

        Assert.Equal("closed", Assert.Throws<BusinessRuleException>(() => SlotChecker.EnsureNoRuleBroken(rule)).Code);
        SlotChecker.EnsureNoRuleBroken(clash);
        SlotChecker.EnsureNoRuleBroken(Check(Range(Tuesday, "11:00", "12:00")));
    }
}
