using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class ResourceTests
{
    [Fact]
    public void A_new_resource_is_active_with_its_week_in_order()
    {
        var resource = new Resource(" room-a ", Details(), Days("09:00", "17:00", DayOfWeek.Friday, DayOfWeek.Monday), Stamp);

        Assert.Equal("ROOM-A", resource.Code);
        Assert.True(resource.IsActive);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday], resource.OpeningHours.Select(h => h.Day));
        Assert.Equal(15, resource.BufferMinutes);
        Assert.Equal(24, resource.CancellationCutoffHours);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public void The_capacity_must_be_within_range(int capacity)
    {
        Assert.Equal("out_of_range", CodeOf(() => Room(capacity: capacity)));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(125)]
    public void The_buffer_must_be_within_range(int buffer)
    {
        Assert.Equal("out_of_range", CodeOf(() => Room(buffer: buffer)));
    }

    [Fact]
    public void The_buffer_is_a_multiple_of_five_minutes()
    {
        Assert.Equal("invalid_buffer", CodeOf(() => Room(buffer: 12)));
    }

    [Fact]
    public void The_cut_off_is_at_most_a_week()
    {
        Assert.Equal("out_of_range", CodeOf(() => Room(cutoff: 169)));
        Assert.Equal(168, Room(cutoff: 168).CancellationCutoffHours);
    }

    [Fact]
    public void A_resource_is_closed_on_days_without_hours()
    {
        var resource = Room();

        Assert.Equal(Range(Monday, "08:00", "18:00"), resource.OpenOn(Monday));
        Assert.Null(resource.OpenOn(Saturday));
    }

    [Fact]
    public void The_capacity_cannot_drop_below_an_upcoming_booking()
    {
        var resource = Room(capacity: 8);

        Assert.Equal("capacity_below_bookings", CodeOf(() => resource.Update(Details(capacity: 5), largestUpcomingBooking: 6)));
        resource.Update(Details(capacity: 6, buffer: 30, name: "Room A"), largestUpcomingBooking: 6);

        Assert.Equal(6, resource.Capacity);
        Assert.Equal(30, resource.BufferMinutes);
        Assert.Equal("Room A", resource.Name);
    }

    [Fact]
    public void New_opening_hours_must_still_fit_every_upcoming_booking()
    {
        var resource = Room();
        var bookings = new[] { Range(Tuesday, "17:00", "18:00"), Range(Wednesday, "08:00", "09:00") };

        var exception = Assert.Throws<BusinessRuleException>(() => resource.SetOpeningHours(Weekdays("09:00", "17:00"), bookings));

        Assert.Equal("bookings_outside_new_hours", exception.Code);
        Assert.Equal("2 upcoming booking(s) would fall outside the new opening hours, the first on 2026-03-17 17:00–18:00.", exception.Message);
        Assert.Equal(T("08:00"), resource.OpeningHours[0].Opens);
    }

    [Fact]
    public void A_booking_on_a_day_that_closes_blocks_the_change()
    {
        var resource = Room();

        Assert.Equal("bookings_outside_new_hours", CodeOf(() => resource.SetOpeningHours(Days("08:00", "18:00", DayOfWeek.Monday), [Range(Tuesday, "10:00", "11:00")])));
    }

    [Fact]
    public void Opening_hours_that_fit_every_booking_replace_the_old_ones()
    {
        var resource = Room();

        resource.SetOpeningHours(Weekdays("07:00", "20:00").Concat(Days("09:00", "13:00", DayOfWeek.Saturday)), [Range(Tuesday, "17:00", "18:00")]);

        Assert.Equal(6, resource.OpeningHours.Count);
        Assert.Equal(Range(Saturday, "09:00", "13:00"), resource.OpenOn(Saturday));
    }

    [Fact]
    public void A_resource_with_upcoming_bookings_cannot_be_deactivated()
    {
        var resource = Room();

        Assert.Equal("resource_has_upcoming_bookings", CodeOf(() => resource.Deactivate(upcomingBookings: 2)));
        Assert.True(resource.IsActive);
    }

    [Fact]
    public void A_resource_can_be_deactivated_and_activated_once_each()
    {
        var resource = Room();

        resource.Deactivate(0);
        Assert.Equal("resource_already_inactive", CodeOf(() => resource.Deactivate(0)));
        Assert.Equal("resource_inactive", CodeOf(resource.EnsureActive));

        resource.Activate();
        Assert.Equal("resource_already_active", CodeOf(resource.Activate));
        resource.EnsureActive();
    }

    [Fact]
    public void Each_schedule_change_moves_the_revision_on()
    {
        var resource = Room();

        resource.TouchSchedule();
        resource.TouchSchedule();

        Assert.Equal(2, resource.ScheduleRevision);
    }

    [Fact]
    public void A_resource_type_has_an_upper_case_code()
    {
        var type = new ResourceType("room", " Meeting room ", Stamp);
        type.Rename("Meeting rooms");

        Assert.Equal("ROOM", type.Code);
        Assert.Equal("Meeting rooms", type.Name);
        Assert.Equal("invalid_code", CodeOf(() => new ResourceType("ROOM 1", "Room", Stamp)));
    }

    [Fact]
    public void Opening_hours_are_shown_with_their_day()
    {
        Assert.Equal("Monday 08:00–18:00", new OpeningHours(DayOfWeek.Monday, T("08:00"), T("18:00")).ToString());
    }
}
