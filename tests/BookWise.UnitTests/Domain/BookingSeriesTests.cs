using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Scheduling;
using BookWise.Domain.Series;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Domain;

public class BookingSeriesTests
{
    private static readonly RecurrenceRule ThreeTuesdays = new(RecurrenceFrequency.Weekly, 1, Tuesday, Tuesday.AddDays(14));

    private static (BookingSeries Series, IReadOnlyList<Booking> Bookings) Create(
        RecurrenceRule? rule = null,
        IEnumerable<BookedSlot>? booked = null,
        int cutoff = 24,
        string start = "09:00",
        string end = "10:00")
    {
        var room = Room(cutoff: cutoff);
        var plan = SeriesPlanner.Plan(room, rule ?? ThreeTuesdays, T(start), T(end), 2, booked ?? [], Now);
        return BookingSeries.Create(room, rule ?? ThreeTuesdays, T(start), T(end), new BookingDetails("Stand-up", 2, null), plan, "user1", Stamp);
    }

    [Fact]
    public void Creating_a_series_books_each_free_occurrence()
    {
        var (series, bookings) = Create(booked: [Slot(9, Tuesday.AddDays(7), "09:00", "10:00")]);

        Assert.Equal(SeriesStatus.Active, series.Status);
        Assert.Equal(2, bookings.Count);
        Assert.Equal([Tuesday, Tuesday.AddDays(14)], bookings.Select(b => b.Date));
        Assert.All(bookings, b => Assert.Equal(b.Date, b.OccurrenceDate));
        Assert.All(bookings, b => Assert.Equal("Stand-up", b.Title));
        Assert.Equal(2, series.CountOf(OccurrenceOutcome.Booked));
        Assert.Equal(1, series.CountOf(OccurrenceOutcome.Conflict));
    }

    [Fact]
    public void The_series_keeps_the_outcome_of_every_occurrence()
    {
        var (series, _) = Create(booked: [Slot(9, Tuesday.AddDays(7), "09:00", "10:00")]);

        Assert.Equal(3, series.Occurrences.Count);
        var clash = series.Occurrences[1];
        Assert.Equal(Tuesday.AddDays(7), clash.Date);
        Assert.Equal(OccurrenceOutcome.Conflict, clash.Outcome);
        Assert.Equal("booking_conflict", clash.Code);
        Assert.Equal("The time overlaps booking 9 (2026-03-24 09:00–10:00).", clash.Message);
        Assert.Null(series.Occurrences[0].Code);
    }

    [Fact]
    public void The_series_keeps_its_rule()
    {
        var rule = new RecurrenceRule(RecurrenceFrequency.Weekly, 2, Monday, Monday.AddDays(28), [DayOfWeek.Wednesday, DayOfWeek.Monday]);

        var (series, _) = Create(rule, start: "10:00", end: "11:00");

        Assert.Equal(RecurrenceFrequency.Weekly, series.Frequency);
        Assert.Equal(2, series.Interval);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Wednesday], series.Days);
        Assert.Equal(rule.Describe(), series.Rule.Describe());
        Assert.Equal(Range(Wednesday, "10:00", "11:00"), series.RangeOn(Wednesday));
    }

    [Fact]
    public void A_series_with_nothing_free_is_not_created()
    {
        var booked = ThreeTuesdays.Dates().Select((d, i) => Slot(i + 1, d, "08:00", "12:00"));

        Assert.Equal("no_free_occurrences", CodeOf(() => Create(booked: booked)));
    }

    [Fact]
    public void Cancelling_a_series_cancels_the_bookings_that_are_still_open_to_change()
    {
        var (series, bookings) = Create(cutoff: 24);

        var result = series.Cancel(bookings, "user2", "No longer needed", At(Tuesday.AddDays(6), "08:00"), Stamp);

        Assert.Equal(SeriesStatus.Cancelled, series.Status);
        Assert.Equal("user2", series.CancelledBy);
        Assert.Equal("No longer needed", series.CancellationReason);
        Assert.Equal([bookings[1], bookings[2]], result.Cancelled);
        Assert.Empty(result.Kept);
        Assert.Equal(BookingStatus.Confirmed, bookings[0].Status);
        Assert.All(result.Cancelled, b => Assert.Equal("No longer needed", b.CancellationReason));
    }

    [Fact]
    public void Bookings_past_their_cut_off_are_kept_and_reported()
    {
        var (series, bookings) = Create(cutoff: 24);

        var result = series.Cancel(bookings, "user2", null, At(Tuesday.AddDays(7), "07:00"), Stamp);

        Assert.Equal([bookings[1]], result.Kept);
        Assert.Equal([bookings[2]], result.Cancelled);
        Assert.Equal("Series cancelled", bookings[2].CancellationReason);
        Assert.Equal(BookingStatus.Confirmed, bookings[1].Status);
    }

    [Fact]
    public void Bookings_that_already_ended_or_were_cancelled_are_left_alone()
    {
        var (series, bookings) = Create(cutoff: 0);
        bookings[2].Cancel("user1", null, Now, Stamp);

        var result = series.Cancel(bookings, "user2", null, At(Tuesday, "11:00"), Stamp);

        Assert.Equal([bookings[1]], result.Cancelled);
        Assert.Empty(result.Kept);
        Assert.Equal(BookingStatus.Confirmed, bookings[0].Status);
    }

    [Fact]
    public void A_series_can_only_be_cancelled_once()
    {
        var (series, bookings) = Create();
        series.Cancel(bookings, "user2", null, Now, Stamp);

        Assert.Throws<InvalidStatusTransitionException>(() => series.Cancel(bookings, "user2", null, Now, Stamp));
        Assert.Empty(series.AllowedTransitions);
    }

    [Fact]
    public void Bookings_of_other_series_are_not_touched()
    {
        var (series, _) = Create();
        WithId(series, 5);
        var (_, others) = Create();

        var result = series.Cancel(others, "user2", null, Now, Stamp);

        Assert.Empty(result.Cancelled);
        Assert.All(others, b => Assert.Equal(BookingStatus.Confirmed, b.Status));
    }
}
