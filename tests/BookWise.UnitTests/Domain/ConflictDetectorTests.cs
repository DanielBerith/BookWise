using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class ConflictDetectorTests
{
    private static readonly BookedSlot Morning = Slot(1, Monday, "09:00", "10:00");

    [Fact]
    public void A_booking_that_starts_once_the_buffer_has_passed_is_free()
    {
        Assert.Empty(ConflictDetector.Conflicts(Range(Monday, "10:15", "11:00"), [Morning], 15));
        Assert.Empty(ConflictDetector.Conflicts(Range(Monday, "08:00", "08:45"), [Morning], 15));
    }

    [Fact]
    public void A_booking_inside_the_buffer_after_another_clashes()
    {
        Assert.Equal([Morning], ConflictDetector.Conflicts(Range(Monday, "10:00", "11:00"), [Morning], 15));
    }

    [Fact]
    public void A_booking_whose_own_buffer_would_reach_into_another_clashes()
    {
        Assert.Equal([Morning], ConflictDetector.Conflicts(Range(Monday, "08:00", "09:00"), [Morning], 15));
    }

    [Fact]
    public void Without_a_buffer_bookings_can_be_back_to_back()
    {
        Assert.Empty(ConflictDetector.Conflicts(Range(Monday, "10:00", "11:00"), [Morning], 0));
        Assert.Empty(ConflictDetector.Conflicts(Range(Monday, "08:00", "09:00"), [Morning], 0));
    }

    [Fact]
    public void Overlapping_bookings_always_clash()
    {
        Assert.Equal([Morning], ConflictDetector.Conflicts(Range(Monday, "09:30", "09:45"), [Morning], 0));
    }

    [Fact]
    public void Every_clash_is_reported_in_time_order()
    {
        var later = Slot(3, Monday, "11:00", "12:00");
        var earlier = Slot(2, Monday, "08:00", "08:30");

        var conflicts = ConflictDetector.Conflicts(Range(Monday, "08:15", "11:30"), [later, Morning, earlier], 0);

        Assert.Equal([2, 1, 3], conflicts.Select(c => c.BookingId));
    }

    [Fact]
    public void Bookings_on_other_days_do_not_clash()
    {
        Assert.Empty(ConflictDetector.Conflicts(Range(Tuesday, "09:00", "10:00"), [Morning], 30));
    }

    [Fact]
    public void A_buffer_can_reach_across_midnight()
    {
        var late = Slot(4, Monday, "23:00", "23:45");

        Assert.Equal([late], ConflictDetector.Conflicts(Range(Tuesday, "00:00", "01:00"), [late], 30));
        Assert.Empty(ConflictDetector.Conflicts(Range(Tuesday, "00:15", "01:00"), [late], 30));
    }

    [Fact]
    public void The_search_window_covers_the_buffer_on_both_sides()
    {
        var window = ConflictDetector.SearchWindow(Range(Monday, "09:00", "10:00"), 30);

        Assert.Equal(Range(Monday, "08:30", "10:30"), window);
    }
}
