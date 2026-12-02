using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class SlotGridTests
{
    [Theory]
    [InlineData("09:00", true)]
    [InlineData("09:15", true)]
    [InlineData("09:30", true)]
    [InlineData("09:45", true)]
    [InlineData("09:10", false)]
    [InlineData("09:59", false)]
    public void Times_are_on_the_grid_on_each_quarter_of_an_hour(string time, bool onGrid)
    {
        Assert.Equal(onGrid, SlotGrid.IsOnGrid(T(time)));
        Assert.Equal(onGrid, SlotGrid.IsOnGrid(At(Monday, time)));
    }

    [Fact]
    public void Seconds_take_a_time_off_the_grid()
    {
        Assert.False(SlotGrid.IsOnGrid(At(Monday, "09:00").AddSeconds(30)));
        Assert.False(SlotGrid.IsOnGrid(new TimeOnly(9, 0, 30)));
        Assert.False(SlotGrid.IsOnGrid(At(Monday, "09:00").AddMilliseconds(1)));
    }

    [Theory]
    [InlineData("09:00", "09:00")]
    [InlineData("09:01", "09:15")]
    [InlineData("09:14", "09:15")]
    [InlineData("09:46", "10:00")]
    public void Rounding_up_finds_the_next_grid_time(string time, string expected)
    {
        Assert.Equal(At(Monday, expected), SlotGrid.RoundUp(At(Monday, time)));
    }

    [Fact]
    public void Rounding_up_late_in_the_evening_moves_to_the_next_day()
    {
        Assert.Equal(At(Tuesday, "00:00"), SlotGrid.RoundUp(At(Monday, "23:50")));
    }

    [Theory]
    [InlineData("09:00", "09:00")]
    [InlineData("09:14", "09:00")]
    [InlineData("09:59", "09:45")]
    public void Rounding_down_finds_the_previous_grid_time(string time, string expected)
    {
        Assert.Equal(At(Monday, expected), SlotGrid.RoundDown(At(Monday, time)));
    }

    [Fact]
    public void Rounding_down_drops_seconds()
    {
        Assert.Equal(At(Monday, "09:15"), SlotGrid.RoundDown(At(Monday, "09:15").AddSeconds(42)));
    }
}
