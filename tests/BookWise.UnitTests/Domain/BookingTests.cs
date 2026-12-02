using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class BookingTests
{
    [Fact]
    public void A_new_booking_is_confirmed_and_raises_an_event()
    {
        var room = Room(cutoff: 24);
        var booking = new Booking(room, Range(Tuesday, "10:00", "11:00"), new BookingDetails(" Planning ", 4, " Bring laptops "), "user1", Stamp);

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(1, booking.ResourceId);
        Assert.Equal("Planning", booking.Title);
        Assert.Equal("Bring laptops", booking.Notes);
        Assert.Equal(4, booking.Attendees);
        Assert.Equal(24, booking.CancellationCutoffHours);
        Assert.Equal(At(Monday, "10:00"), booking.CancellationDeadline);
        Assert.Null(booking.SeriesId);
        Assert.Null(booking.OccurrenceDate);

        var created = Assert.IsType<BookingCreated>(Assert.Single(booking.DequeueDomainEvents()));
        Assert.Equal(At(Tuesday, "10:00"), created.Start);
        Assert.Equal("user1", created.BookedBy);
        Assert.Null(created.SeriesId);
    }

    [Fact]
    public void A_booking_cannot_be_for_more_people_than_the_resource_holds()
    {
        Assert.Equal("over_capacity", CodeOf(() => Book(Room(capacity: 4), Range(Tuesday, "10:00", "11:00"), attendees: 5)));
        Assert.Equal("out_of_range", CodeOf(() => Book(Room(), Range(Tuesday, "10:00", "11:00"), attendees: 0)));
    }

    [Fact]
    public void An_inactive_resource_cannot_be_booked()
    {
        var room = Room();
        room.Deactivate(0);

        Assert.Equal("resource_inactive", CodeOf(() => Book(room, Range(Tuesday, "10:00", "11:00"))));
    }

    [Fact]
    public void A_booking_needs_a_title()
    {
        Assert.Equal("required", CodeOf(() => Book(Room(), Range(Tuesday, "10:00", "11:00"), title: " ")));
    }

    [Fact]
    public void A_booking_keeps_the_cut_off_it_was_made_with()
    {
        var room = Room(cutoff: 2);
        var booking = Book(room, Range(Tuesday, "10:00", "11:00"));

        room.Update(Details(cutoff: 48), 0);

        Assert.Equal(2, booking.CancellationCutoffHours);
        Assert.True(booking.CanChange(At(Tuesday, "07:00")));
    }

    [Fact]
    public void Cancelling_before_the_cut_off_records_who_and_why()
    {
        var booking = Book(Room(cutoff: 24), Range(Tuesday, "10:00", "11:00"));
        booking.DequeueDomainEvents();

        booking.Cancel("user2", " Plans changed ", Now, Stamp);

        Assert.Equal(BookingStatus.Cancelled, booking.Status);
        Assert.Equal("user2", booking.CancelledBy);
        Assert.Equal(Stamp, booking.CancelledAt);
        Assert.Equal("Plans changed", booking.CancellationReason);
        Assert.Empty(booking.AllowedTransitions);
        var cancelled = Assert.IsType<BookingCancelled>(Assert.Single(booking.DequeueDomainEvents()));
        Assert.Equal("Plans changed", cancelled.Reason);
        Assert.Equal("user2", cancelled.CancelledBy);
    }

    [Fact]
    public void A_booking_cannot_be_cancelled_after_the_cut_off()
    {
        var booking = Book(Room(cutoff: 24), Range(Tuesday, "08:00", "09:00"));

        Assert.Equal("cancellation_cutoff_passed", CodeOf(() => booking.Cancel("user1", null, Now, Stamp)));
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
    }

    [Fact]
    public void A_booking_cannot_be_cancelled_twice()
    {
        var booking = Book(Room(), Range(Tuesday, "10:00", "11:00"));
        booking.Cancel("user1", null, Now, Stamp);

        var exception = Assert.Throws<InvalidStatusTransitionException>(() => booking.Cancel("user1", null, Now, Stamp));

        Assert.Equal("Booking cannot move from Cancelled to Cancelled.", exception.Message);
    }

    [Fact]
    public void A_booking_can_be_moved_and_changed_before_the_cut_off()
    {
        var room = Room();
        var booking = Book(room, Range(Tuesday, "10:00", "11:00"));

        booking.Change(room, Range(Wednesday, "14:00", "15:30"), new BookingDetails("Review", 6, null), Now);

        Assert.Equal(At(Wednesday, "14:00"), booking.Start);
        Assert.Equal(At(Wednesday, "15:30"), booking.End);
        Assert.Equal("Review", booking.Title);
        Assert.Equal(6, booking.Attendees);
        Assert.Equal(Wednesday, booking.Date);
    }

    [Fact]
    public void The_cut_off_of_the_current_time_decides_whether_it_can_be_moved()
    {
        var room = Room(cutoff: 24);
        var booking = Book(room, Range(Tuesday, "08:00", "09:00"));

        Assert.Equal("cancellation_cutoff_passed", CodeOf(() => booking.Change(room, Range(Wednesday, "14:00", "15:00"), new BookingDetails("Moved", 1, null), Now)));
    }

    [Fact]
    public void A_cancelled_booking_cannot_be_changed()
    {
        var room = Room();
        var booking = Book(room, Range(Tuesday, "10:00", "11:00"));
        booking.Cancel("user1", null, Now, Stamp);

        Assert.Equal("booking_not_confirmed", CodeOf(() => booking.EnsureChangeable(Now)));
        Assert.False(booking.CanChange(Now));
    }

    [Fact]
    public void A_move_must_still_fit_the_capacity()
    {
        var room = Room(capacity: 4);
        var booking = Book(room, Range(Tuesday, "10:00", "11:00"));

        Assert.Equal("over_capacity", CodeOf(() => booking.Change(room, Range(Tuesday, "10:00", "11:00"), new BookingDetails("Bigger", 5, null), Now)));
    }

    [Fact]
    public void A_booking_has_ended_once_its_end_has_passed()
    {
        var booking = Book(Room(cutoff: 0), Range(Monday, "09:00", "10:00"));

        Assert.False(booking.HasEnded(At(Monday, "09:59")));
        Assert.True(booking.HasEnded(At(Monday, "10:00")));
        Assert.Equal([BookingStatus.Cancelled], booking.AllowedTransitions);
    }
}
