using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class FreeSlotFinderTests
{
    private static readonly TimeRange Open = Range(Tuesday, "08:00", "18:00");

    [Fact]
    public void An_empty_day_is_free_from_opening_to_closing()
    {
        var windows = FreeSlotFinder.FreeWindows(Open, [], 15, 60, Now);

        Assert.Equal([Open], windows);
    }

    [Fact]
    public void Bookings_and_their_buffer_split_the_day()
    {
        var windows = FreeSlotFinder.FreeWindows(Open, [Range(Tuesday, "10:00", "11:00")], 15, 30, Now);

        Assert.Equal([Range(Tuesday, "08:00", "09:45"), Range(Tuesday, "11:15", "18:00")], windows);
    }

    [Fact]
    public void A_buffer_off_the_grid_rounds_the_window_inwards()
    {
        var windows = FreeSlotFinder.FreeWindows(Open, [Range(Tuesday, "10:00", "11:00")], 10, 30, Now);

        Assert.Equal([Range(Tuesday, "08:00", "09:45"), Range(Tuesday, "11:15", "18:00")], windows);
    }

    [Fact]
    public void Gaps_shorter_than_the_duration_are_left_out()
    {
        var booked = new[] { Range(Tuesday, "09:00", "10:00"), Range(Tuesday, "10:45", "12:00") };

        var windows = FreeSlotFinder.FreeWindows(Open, booked, 0, 60, Now);

        Assert.Equal([Range(Tuesday, "08:00", "09:00"), Range(Tuesday, "12:00", "18:00")], windows);
    }

    [Fact]
    public void A_gap_exactly_as_long_as_the_duration_is_kept()
    {
        var booked = new[] { Range(Tuesday, "09:00", "10:00"), Range(Tuesday, "11:00", "12:00") };

        var windows = FreeSlotFinder.FreeWindows(Open, booked, 0, 60, Now);

        Assert.Contains(Range(Tuesday, "10:00", "11:00"), windows);
    }

    [Fact]
    public void Nothing_before_the_current_time_is_offered()
    {
        var open = Range(Monday, "08:00", "18:00");

        var windows = FreeSlotFinder.FreeWindows(open, [], 0, 60, At(Monday, "09:05"));

        Assert.Equal([Range(Monday, "09:15", "18:00")], windows);
    }

    [Fact]
    public void A_day_that_has_passed_has_no_windows()
    {
        var open = Range(Monday.AddDays(-7), "08:00", "18:00");

        Assert.Empty(FreeSlotFinder.FreeWindows(open, [], 0, 15, Now));
    }

    [Fact]
    public void The_buffer_of_a_booking_before_opening_still_counts()
    {
        var windows = FreeSlotFinder.FreeWindows(Open, [Range(Tuesday, "07:00", "08:00")], 30, 60, Now);

        Assert.Equal(At(Tuesday, "08:30"), windows[0].Start);
    }

    [Fact]
    public void A_booking_filling_the_day_leaves_nothing()
    {
        Assert.Empty(FreeSlotFinder.FreeWindows(Open, [Range(Tuesday, "08:00", "18:00")], 0, 15, Now));
    }

    [Fact]
    public void Bookings_outside_the_open_period_are_ignored()
    {
        var windows = FreeSlotFinder.FreeWindows(Open, [Range(Wednesday, "09:00", "10:00")], 15, 60, Now);

        Assert.Equal([Open], windows);
    }

    [Fact]
    public void Overlapping_and_touching_ranges_are_merged_in_order()
    {
        var merged = FreeSlotFinder.Merge([
            Range(Tuesday, "13:00", "14:00"),
            Range(Tuesday, "09:00", "10:00"),
            Range(Tuesday, "09:30", "11:00"),
            Range(Tuesday, "11:00", "11:30"),
        ]);

        Assert.Equal([Range(Tuesday, "09:00", "11:30"), Range(Tuesday, "13:00", "14:00")], merged);
    }

    [Fact]
    public void A_range_inside_another_is_absorbed()
    {
        var merged = FreeSlotFinder.Merge([Range(Tuesday, "09:00", "12:00"), Range(Tuesday, "10:00", "11:00")]);

        Assert.Equal([Range(Tuesday, "09:00", "12:00")], merged);
    }
}
