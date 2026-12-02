using System.Net;
using BookWise.Application.Bookings;
using BookWise.Application.Conflicts;
using BookWise.Application.Series;
using BookWise.Domain.Bookings;
using BookWise.Domain.Series;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class SeriesApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_weekly_series_books_the_free_weeks_and_reports_the_clash()
    {
        var resource = await _api.NewResourceAsync();
        var workshop = await _api.As("user8").BookAsync(resource.Id, NextMonday, "09:30", "10:30");

        var response = await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Monday.AddDays(1), Monday.AddDays(22)));
        var series = await response.ReadAsync<SeriesDto>(HttpStatusCode.Created);

        Assert.Equal($"/api/series/{series.Id}", response.Headers.Location!.ToString());
        Assert.Equal("Every week on Tuesday from 2026-03-17 to 2026-04-07", series.Description);
        Assert.Equal(4, series.Booked);
        Assert.Equal(0, series.Conflicts);
        Assert.Equal(SeriesStatus.Active, series.Status);

        var mondays = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, NextMonday, NextMonday.AddDays(14)));

        Assert.Equal(2, mondays.Booked);
        Assert.Equal(1, mondays.Conflicts);
        var clash = mondays.Occurrences[0];
        Assert.Equal(OccurrenceOutcome.Conflict, clash.Outcome);
        Assert.Equal("booking_conflict", clash.Code);
        Assert.Equal([workshop.Id], clash.ConflictingBookingIds);
        Assert.Null(clash.BookingId);
        Assert.All(mondays.Occurrences.Skip(1), o => Assert.Equal(BookingStatus.Confirmed, o.BookingStatus));
    }

    [Fact]
    public async Task The_bookings_and_clashes_of_a_series_point_back_to_it()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Wednesday.AddDays(7), "09:00", "10:00");

        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Wednesday, Wednesday.AddDays(14)));

        var bookings = await _api.ListAsync<BookingDto>($"/api/bookings?seriesId={series.Id}");
        var conflicts = await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?seriesId={series.Id}");
        Assert.Equal([Wednesday, Wednesday.AddDays(14)], bookings.Items.Select(b => b.Date));
        Assert.All(bookings.Items, b => Assert.Equal(series.Id, b.SeriesId));
        Assert.Equal(Wednesday.AddDays(7), Assert.Single(conflicts.Items).Date);
        Assert.Equal(2, factory.Events.Received<BookingCreated>().Count(e => e.SeriesId == series.Id));
        Assert.Contains(factory.Events.Received<BookingConflictRejected>(), e => e.RejectionId == conflicts.Items[0].Id);
    }

    [Fact]
    public async Task A_daily_series_skips_the_days_the_resource_is_closed()
    {
        var resource = await _api.NewResourceAsync();

        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Daily, Wednesday, Wednesday.AddDays(6), "12:00", "13:00"));

        Assert.Equal(5, series.Booked);
        Assert.Equal(2, series.Skipped);
        Assert.Equal(
            [OccurrenceOutcome.Booked, OccurrenceOutcome.Booked, OccurrenceOutcome.Booked, OccurrenceOutcome.Skipped, OccurrenceOutcome.Skipped, OccurrenceOutcome.Booked, OccurrenceOutcome.Booked],
            series.Occurrences.Select(o => o.Outcome));
        Assert.Equal("closed", series.Occurrences[3].Code);
    }

    [Fact]
    public async Task Occurrences_outside_the_hours_of_their_day_are_unavailable()
    {
        var resource = await _api.NewResourceAsync(hours: [.. Weekdays(), .. Hours("09:00", "13:00", DayOfWeek.Saturday)]);

        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Monday, Monday.AddDays(13), "12:00", "14:00", [DayOfWeek.Monday, DayOfWeek.Saturday]));

        Assert.Equal(2, series.Booked);
        Assert.Equal(2, series.Unavailable);
        var saturday = series.Occurrences.First(o => o.Date == Saturday);
        Assert.Equal(OccurrenceOutcome.Unavailable, saturday.Outcome);
        Assert.Equal("Resource " + resource.Code + " is open 09:00–13:00 on Saturdays.", saturday.Message);
    }

    [Fact]
    public async Task All_or_nothing_books_nothing_when_a_week_clashes()
    {
        var resource = await _api.NewResourceAsync();
        var blocker = await _api.BookAsync(resource.Id, Tuesday.AddDays(7), "09:00", "10:00");

        var problem = await (await _api.As("user3").PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Tuesday, Tuesday.AddDays(14), mode: SeriesConflictMode.AllOrNothing)))
            .ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("series_conflict", problem.Code());
        Assert.Equal("1 occurrence(s) of the series cannot be booked, so nothing was booked.", problem.GetProperty("detail").GetString());
        var preview = problem.GetProperty("series");
        Assert.Equal(2, preview.GetProperty("free").GetInt32());
        Assert.Equal(1, preview.GetProperty("conflicts").GetInt32());
        Assert.Equal(blocker.Id, preview.GetProperty("occurrences")[1].GetProperty("conflictingBookingIds")[0].GetInt32());

        var bookings = await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}");
        Assert.Equal(blocker.Id, Assert.Single(bookings.Items).Id);
        var rejection = Assert.Single((await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}")).Items);
        Assert.Null(rejection.SeriesId);
        Assert.Equal("user3", rejection.RequestedBy);
    }

    [Fact]
    public async Task All_or_nothing_also_refuses_unavailable_occurrences()
    {
        var resource = await _api.NewResourceAsync(hours: [.. Weekdays(), .. Hours("09:00", "13:00", DayOfWeek.Saturday)]);

        var problem = await (await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Monday, Saturday, "12:00", "14:00", [DayOfWeek.Monday, DayOfWeek.Saturday], SeriesConflictMode.AllOrNothing)))
            .ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("series_unavailable", problem.Code());
        Assert.Equal(1, problem.GetProperty("series").GetProperty("unavailable").GetInt32());
        Assert.Empty((await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}")).Items);
    }

    [Fact]
    public async Task A_series_with_nothing_free_is_not_created()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Tuesday, "08:00", "18:00");

        var problem = await (await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Daily, Tuesday, Tuesday))).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("None of the occurrences of the series can be booked.", problem.GetProperty("detail").GetString());
        Assert.Empty((await _api.ListAsync<SeriesDto>($"/api/series?resourceId={resource.Id}")).Items);
    }

    [Fact]
    public async Task A_preview_checks_every_occurrence_without_booking_or_recording_anything()
    {
        var resource = await _api.NewResourceAsync();
        var blocker = await _api.BookAsync(resource.Id, Wednesday, "09:00", "10:00");

        var preview = await (await _api.Client.PostJsonAsync("/api/series/preview", Series(resource.Id, RecurrenceFrequency.Daily, Wednesday, Wednesday.AddDays(4)))).ReadAsync<SeriesPreviewDto>();

        Assert.Equal(2, preview.Free);
        Assert.Equal(1, preview.Conflicts);
        Assert.Equal(2, preview.Skipped);
        Assert.Equal([blocker.Id], preview.Occurrences[0].ConflictingBookingIds);
        Assert.Single((await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}")).Items);
        Assert.Empty((await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}")).Items);
    }

    [Fact]
    public async Task Rules_that_apply_to_every_occurrence_fail_the_whole_series()
    {
        var resource = await _api.NewResourceAsync(capacity: 4);

        var tooMany = await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Tuesday, Tuesday.AddDays(7)) with { Attendees = 5 });
        var started = await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Monday.AddDays(-7), Tuesday));
        var tooLong = await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Tuesday, Tuesday.AddDays(365)));

        Assert.Equal("over_capacity", (await tooMany.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("in_past", (await started.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("too_far_ahead", (await tooLong.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
    }

    [Fact]
    public async Task A_daily_series_cannot_be_given_days_of_the_week()
    {
        var resource = await _api.NewResourceAsync();

        var problem = await (await _api.PostSeriesAsync(Series(resource.Id, RecurrenceFrequency.Daily, Tuesday, Wednesday, days: [DayOfWeek.Tuesday]))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Can only be given for a weekly series."], problem.FieldErrors("daysOfWeek"));
    }

    [Fact]
    public async Task Cancelling_a_series_keeps_the_bookings_past_their_cut_off()
    {
        var resource = await _api.NewResourceAsync(cutoff: 24);
        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Daily, Tuesday, Tuesday.AddDays(2), "08:00", "09:00"));
        var bookings = (await _api.ListAsync<BookingDto>($"/api/bookings?seriesId={series.Id}")).Items;

        var result = await (await _api.As("user2").Client.PostJsonAsync($"/api/series/{series.Id}/cancel", new CancelSeriesRequest("Team moved"))).ReadAsync<SeriesCancellationDto>();

        Assert.Equal([bookings[0].Id], result.KeptBookingIds);
        Assert.Equal([bookings[1].Id, bookings[2].Id], result.CancelledBookingIds);
        Assert.Equal(SeriesStatus.Cancelled, result.Series.Status);
        Assert.Equal("user2", result.Series.CancelledBy);
        Assert.Equal("Team moved", result.Series.CancellationReason);
        Assert.Equal(
            [BookingStatus.Confirmed, BookingStatus.Cancelled, BookingStatus.Cancelled],
            result.Series.Occurrences.Select(o => o.BookingStatus));
        Assert.Equal(2, factory.Events.Received<BookingCancelled>().Count(e => e.SeriesId == series.Id));
    }

    [Fact]
    public async Task A_series_can_only_be_cancelled_once()
    {
        var resource = await _api.NewResourceAsync();
        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Wednesday, Wednesday.AddDays(7)));
        await _api.Client.PostAsync($"/api/series/{series.Id}/cancel", null);

        var problem = await (await _api.Client.PostAsync($"/api/series/{series.Id}/cancel", null)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Series cannot move from Cancelled to Cancelled.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_moved_occurrence_stays_linked_to_its_date_in_the_series()
    {
        var resource = await _api.NewResourceAsync();
        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Wednesday, Wednesday.AddDays(7)));
        var second = series.Occurrences[1].BookingId!.Value;

        await (await _api.PutBookingAsync(second, Wednesday.AddDays(8), "15:00", "16:00", title: "Stand-up")).ShouldHaveStatusAsync(HttpStatusCode.OK);
        var reloaded = await _api.GetSeriesAsync(series.Id);

        Assert.Equal(second, reloaded.Occurrences[1].BookingId);
        Assert.Equal(Wednesday.AddDays(7), reloaded.Occurrences[1].Date);
    }

    [Fact]
    public async Task Series_can_be_listed_by_resource_and_status()
    {
        var resource = await _api.NewResourceAsync();
        var kept = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Wednesday, Wednesday.AddDays(7)));
        var cancelled = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Tuesday, Tuesday.AddDays(7)));
        await _api.Client.PostAsync($"/api/series/{cancelled.Id}/cancel", null);

        var all = await _api.ListAsync<SeriesDto>($"/api/series?resourceId={resource.Id}");
        var active = await _api.ListAsync<SeriesDto>($"/api/series?resourceId={resource.Id}&status=Active");

        Assert.Equal([cancelled.Id, kept.Id], all.Items.Select(s => s.Id));
        Assert.Equal(kept.Id, Assert.Single(active.Items).Id);
    }

    [Fact]
    public async Task Weekly_days_are_returned_in_week_order()
    {
        var resource = await _api.NewResourceAsync();

        var series = await _api.CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Tuesday, Tuesday.AddDays(13), days: [DayOfWeek.Friday, DayOfWeek.Tuesday]));

        Assert.Equal([DayOfWeek.Tuesday, DayOfWeek.Friday], series.DaysOfWeek);
        Assert.Equal(4, series.Booked);
    }
}
