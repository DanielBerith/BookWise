using BookWise.Domain.Bookings;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class ConflictRejectionTests
{
    [Fact]
    public void A_rejection_records_the_request_and_the_bookings_in_the_way()
    {
        var check = SlotChecker.Check(Room(), Range(Tuesday, "09:30", "11:00"), 1, [Slot(4, Tuesday, "09:00", "10:00"), Slot(2, Tuesday, "10:30", "12:00"), Slot(0, Tuesday, "10:00", "10:30")], Now);

        var rejection = new ConflictRejection(1, check, " Budget review ", "user3", Stamp);

        Assert.Equal(At(Tuesday, "09:30"), rejection.Start);
        Assert.Equal(At(Tuesday, "11:00"), rejection.End);
        Assert.Equal(Tuesday, rejection.Date);
        Assert.Equal("Budget review", rejection.Title);
        Assert.Equal("user3", rejection.RequestedBy);
        Assert.Equal([2, 4], rejection.ConflictingBookingIds);
        Assert.Equal(check.Message, rejection.Message);
        Assert.Null(rejection.SeriesId);
    }

    [Fact]
    public void A_rejection_raises_an_event_with_the_conflicting_bookings()
    {
        var check = SlotChecker.Check(Room(), Range(Tuesday, "09:30", "10:30"), 1, [Slot(4, Tuesday, "09:00", "10:00")], Now);
        var rejection = new ConflictRejection(1, check, "Budget review", "user3", Stamp);

        var raised = Assert.IsType<BookingConflictRejected>(Assert.Single(rejection.DequeueDomainEvents()));

        Assert.Equal([4], raised.ConflictingBookingIds);
        Assert.Equal("user3", raised.RequestedBy);
        Assert.Equal(1, raised.ResourceId);
    }

    [Fact]
    public void Only_a_clash_is_recorded_as_a_conflict()
    {
        var closed = SlotChecker.Check(Room(), Range(Saturday, "09:00", "10:00"), 1, [], Now);

        Assert.Throws<ArgumentException>(() => new ConflictRejection(1, closed, "Weekend", "user3", Stamp));
    }
}
