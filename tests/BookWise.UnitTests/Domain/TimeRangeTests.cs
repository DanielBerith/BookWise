using BookWise.Domain.Scheduling;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class TimeRangeTests
{
    [Fact]
    public void A_range_must_end_after_it_starts()
    {
        var start = At(Monday, "09:00");

        Assert.Throws<ArgumentException>(() => new TimeRange(start, start));
        Assert.Throws<ArgumentException>(() => new TimeRange(start, start.AddMinutes(-15)));
    }

    [Fact]
    public void A_range_knows_its_date_and_duration()
    {
        var range = Range(Monday, "09:00", "10:30");

        Assert.Equal(Monday, range.Date);
        Assert.Equal(TimeSpan.FromMinutes(90), range.Duration);
        Assert.Equal(range, TimeRange.From(At(Monday, "09:00"), 90));
    }

    [Theory]
    [InlineData("09:00", "10:00", true)]
    [InlineData("08:00", "09:15", true)]
    [InlineData("09:45", "11:00", true)]
    [InlineData("09:15", "09:45", true)]
    [InlineData("08:00", "11:00", true)]
    [InlineData("08:00", "09:00", false)]
    [InlineData("10:00", "11:00", false)]
    public void Ranges_that_only_touch_do_not_overlap(string start, string end, bool overlaps)
    {
        var booked = Range(Monday, "09:00", "10:00");
        var other = Range(Monday, start, end);

        Assert.Equal(overlaps, booked.Overlaps(other));
        Assert.Equal(overlaps, other.Overlaps(booked));
    }

    [Fact]
    public void A_range_contains_ranges_inside_it_including_its_edges()
    {
        var open = Range(Monday, "08:00", "18:00");

        Assert.True(open.Contains(Range(Monday, "08:00", "18:00")));
        Assert.True(open.Contains(Range(Monday, "12:00", "13:00")));
        Assert.False(open.Contains(Range(Monday, "07:45", "09:00")));
        Assert.False(open.Contains(Range(Monday, "17:30", "18:15")));
    }

    [Fact]
    public void Widening_adds_the_minutes_on_both_sides()
    {
        var widened = Range(Monday, "09:00", "10:00").Widen(15);

        Assert.Equal(At(Monday, "08:45"), widened.Start);
        Assert.Equal(At(Monday, "10:15"), widened.End);
    }

    [Fact]
    public void Widening_can_cross_midnight()
    {
        var widened = Range(Monday, "23:00", "23:45").Widen(30);

        Assert.Equal(At(Tuesday, "00:15"), widened.End);
    }

    [Fact]
    public void A_range_is_shown_with_its_date_and_times()
    {
        Assert.Equal("2026-03-16 09:00–10:30", Range(Monday, "09:00", "10:30").ToString());
    }
}
