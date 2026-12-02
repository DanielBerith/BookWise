using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class AvailabilityCalculatorTests
{
    [Fact]
    public void A_free_day_offers_the_opening_hours()
    {
        var availability = AvailabilityCalculator.For(Room(), Tuesday, [], 60, 1, Now)!;

        Assert.Equal(Range(Tuesday, "08:00", "18:00"), availability.Open);
        Assert.Equal([Range(Tuesday, "08:00", "18:00")], availability.Windows);
        Assert.Equal(At(Tuesday, "08:00"), availability.FirstStart);
    }

    [Fact]
    public void The_search_can_be_narrowed_to_part_of_the_day()
    {
        var availability = AvailabilityCalculator.For(Room(), Tuesday, [Range(Tuesday, "13:00", "14:00")], 60, 1, Now, T("12:00"), T("16:00"))!;

        Assert.Equal([Range(Tuesday, "14:15", "16:00")], availability.Windows);
    }

    [Fact]
    public void Narrowing_beyond_the_opening_hours_keeps_to_them()
    {
        var availability = AvailabilityCalculator.For(Room(), Tuesday, [], 60, 1, Now, T("06:00"), T("20:00"))!;

        Assert.Equal([Range(Tuesday, "08:00", "18:00")], availability.Windows);
    }

    [Fact]
    public void Nothing_is_offered_when_the_resource_cannot_take_the_booking()
    {
        var inactive = Room();
        inactive.Deactivate(0);

        Assert.Null(AvailabilityCalculator.For(Room(), Saturday, [], 60, 1, Now));
        Assert.Null(AvailabilityCalculator.For(inactive, Tuesday, [], 60, 1, Now));
        Assert.Null(AvailabilityCalculator.For(Room(capacity: 4), Tuesday, [], 60, 5, Now));
        Assert.Null(AvailabilityCalculator.For(Room(), Monday.AddDays(400), [], 60, 1, Now));
        Assert.Null(AvailabilityCalculator.For(Room(), Tuesday, [], 60, 1, Now, T("19:00"), T("20:00")));
        Assert.Null(AvailabilityCalculator.For(Room(), Tuesday, [Range(Tuesday, "08:00", "18:00")], 60, 1, Now));
    }

    [Fact]
    public void Resources_are_ranked_by_first_start_then_smallest_capacity_then_code()
    {
        var late = AvailabilityCalculator.For(Room(code: "ROOM-A"), Tuesday, [Range(Tuesday, "08:00", "09:00")], 60, 1, Now)!;
        var bigEarly = AvailabilityCalculator.For(Room(capacity: 20, code: "ROOM-B"), Tuesday, [], 60, 1, Now)!;
        var smallEarly = AvailabilityCalculator.For(Room(capacity: 4, code: "ROOM-D"), Tuesday, [], 60, 1, Now)!;
        var smallEarlyToo = AvailabilityCalculator.For(Room(capacity: 4, code: "ROOM-C"), Tuesday, [], 60, 1, Now)!;

        var ranked = AvailabilityCalculator.Rank([late, bigEarly, smallEarly, smallEarlyToo]);

        Assert.Equal(["ROOM-C", "ROOM-D", "ROOM-B", "ROOM-A"], ranked.Select(r => r.Resource.Code));
    }

    [Fact]
    public void The_first_slot_starts_at_the_first_free_start()
    {
        var availability = AvailabilityCalculator.For(Room(), Monday, [], 90, 1, At(Monday, "09:20"))!;

        Assert.Equal(Range(Monday, "09:30", "11:00"), AvailabilityCalculator.FirstSlot(availability, 90));
    }
}
