using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class CancellationPolicyTests
{
    private static readonly DateTime Start = At(Tuesday, "10:00");

    [Fact]
    public void The_deadline_is_the_cut_off_before_the_start()
    {
        Assert.Equal(At(Monday, "10:00"), CancellationPolicy.Deadline(Start, 24));
        Assert.Equal(At(Tuesday, "08:00"), CancellationPolicy.Deadline(Start, 2));
        Assert.Equal(Start, CancellationPolicy.Deadline(Start, 0));
    }

    [Fact]
    public void A_booking_can_be_changed_up_to_and_including_the_deadline()
    {
        Assert.True(CancellationPolicy.CanChange(Start, 24, At(Monday, "09:59")));
        Assert.True(CancellationPolicy.CanChange(Start, 24, At(Monday, "10:00")));
        Assert.False(CancellationPolicy.CanChange(Start, 24, At(Monday, "10:00").AddSeconds(1)));
    }

    [Fact]
    public void Without_a_cut_off_a_booking_can_be_changed_until_it_starts()
    {
        Assert.True(CancellationPolicy.CanChange(Start, 0, Start));
        Assert.False(CancellationPolicy.CanChange(Start, 0, Start.AddMinutes(1)));
    }

    [Fact]
    public void Missing_the_deadline_names_it()
    {
        var exception = Assert.Throws<BusinessRuleException>(() =>
            CancellationPolicy.EnsureCanChange(Start, 48, Now));

        Assert.Equal("cancellation_cutoff_passed", exception.Code);
        Assert.Equal("This booking could be cancelled or changed until 48 hour(s) before it starts; the deadline was 2026-03-15 10:00.", exception.Message);
    }

    [Fact]
    public void Missing_the_start_without_a_cut_off_says_so()
    {
        var exception = Assert.Throws<BusinessRuleException>(() =>
            CancellationPolicy.EnsureCanChange(At(Monday, "08:00"), 0, Now));

        Assert.Equal("This booking could be cancelled or changed until it starts; the deadline was 2026-03-16 08:00.", exception.Message);
    }
}
