using BookWise.Application.Availability;
using BookWise.Application.Bookings;
using BookWise.Application.Common;
using BookWise.Application.Conflicts;
using BookWise.Application.Resources;
using BookWise.Application.ResourceTypes;
using BookWise.Application.Series;
using BookWise.Domain.Series;
using static BookWise.UnitTests.TestData;

namespace BookWise.UnitTests.Application;

public class RequestValidatorTests
{
    private static readonly OpeningHoursRequest[] Hours = [new(DayOfWeek.Monday, T("08:00"), T("18:00"))];

    private static string[] Errors(ValidationResult result, string field) =>
        result.Errors.TryGetValue(field, out var errors) ? errors : [];

    [Fact]
    public void A_booking_request_needs_a_resource_date_times_and_title()
    {
        var result = BookingService.Validate(new CreateBookingRequest(null, null, null, null, null));

        Assert.Equal(["resourceId", "date", "startTime", "endTime", "title"], result.Errors.Keys);
        Assert.All(result.Errors.Values, e => Assert.Equal(["Required."], e));
    }

    [Fact]
    public void Booking_times_are_on_the_quarter_hour_and_the_end_follows_the_start()
    {
        var offGrid = BookingService.Validate(new CreateBookingRequest(1, Tuesday, T("09:10"), T("10:00"), "Meeting"));
        var backwards = BookingService.Validate(new CreateBookingRequest(1, Tuesday, T("10:00"), T("09:00"), "Meeting"));

        Assert.Equal([SiteTime.GridMessage], Errors(offGrid, "startTime"));
        Assert.Equal(["Must be after startTime."], Errors(backwards, "endTime"));
    }

    [Fact]
    public void A_valid_booking_request_passes()
    {
        Assert.True(BookingService.Validate(new CreateBookingRequest(1, Tuesday, T("09:00"), T("10:00"), "Meeting", 4, "Notes")).IsValid);
        Assert.True(BookingService.Validate(new ChangeBookingRequest(Tuesday, T("09:00"), T("10:00"), "Meeting")).IsValid);
    }

    [Fact]
    public void Attendees_title_and_notes_have_limits()
    {
        var result = BookingService.Validate(new CreateBookingRequest(1, Tuesday, T("09:00"), T("10:00"), new string('a', 151), 0, new string('b', 501)));

        Assert.Equal(["Must be at most 150 characters."], Errors(result, "title"));
        Assert.Equal(["Must be between 1 and 500."], Errors(result, "attendees"));
        Assert.Equal(["Must be at most 500 characters."], Errors(result, "notes"));
    }

    [Fact]
    public void Dates_must_be_reasonable()
    {
        var result = BookingService.Validate(new CreateBookingRequest(1, new DateOnly(1999, 12, 31), T("09:00"), T("10:00"), "Meeting"));

        Assert.Equal(["Must be between 2000-01-01 and 2100-12-31."], Errors(result, "date"));
    }

    [Fact]
    public void A_cancellation_reason_is_optional_but_limited()
    {
        Assert.True(BookingService.Validate(new CancelBookingRequest()).IsValid);
        Assert.Equal(["Must be at most 500 characters."], Errors(BookingService.Validate(new CancelBookingRequest(new string('x', 501))), "reason"));
    }

    [Fact]
    public void Booking_filters_are_checked()
    {
        var result = BookingService.Validate(new BookingQuery(ResourceId: 0, From: Wednesday, To: Tuesday, PageSize: 101));

        Assert.Equal(["Must be a positive number."], Errors(result, "resourceId"));
        Assert.Equal(["Must be on or after from."], Errors(result, "to"));
        Assert.Equal(["Must be between 1 and 100."], Errors(result, "pageSize"));
    }

    [Fact]
    public void A_resource_request_is_checked_field_by_field()
    {
        var result = ResourceService.Validate(new CreateResourceRequest("ROOM A", null, null, 0, null, 12, 200, null));

        Assert.Equal([Codes.PatternMessage], Errors(result, "code"));
        Assert.Equal(["Required."], Errors(result, "name"));
        Assert.Equal(["Required."], Errors(result, "resourceTypeId"));
        Assert.Equal(["Must be between 1 and 500."], Errors(result, "capacity"));
        Assert.Equal(["Must be a multiple of 5."], Errors(result, "bufferMinutes"));
        Assert.Equal(["Must be between 0 and 168."], Errors(result, "cancellationCutoffHours"));
        Assert.Equal(["Required."], Errors(result, "openingHours"));
    }

    [Fact]
    public void A_valid_resource_request_passes_with_defaults()
    {
        Assert.True(ResourceService.Validate(new CreateResourceRequest("ROOM-A", "Room A", 1, 8, null, null, null, Hours)).IsValid);
    }

    [Fact]
    public void An_update_must_give_every_field()
    {
        var result = ResourceService.Validate(new UpdateResourceRequest("Room A", 1, 8, null, null, null));

        Assert.Equal(["Required."], Errors(result, "bufferMinutes"));
        Assert.Equal(["Required."], Errors(result, "cancellationCutoffHours"));
    }

    [Fact]
    public void Each_opening_hours_item_is_checked_by_position()
    {
        var result = ResourceService.Validate(new SetOpeningHoursRequest([
            new OpeningHoursRequest(DayOfWeek.Monday, T("08:00"), T("18:00")),
            new OpeningHoursRequest(null, T("08:10"), T("08:00")),
            new OpeningHoursRequest((DayOfWeek)8, null, T("12:00")),
        ]));

        Assert.Equal(["Required."], Errors(result, "openingHours[1].day"));
        Assert.Equal([SiteTime.GridMessage], Errors(result, "openingHours[1].opens"));
        Assert.Equal(["Must be after openingHours[1].opens."], Errors(result, "openingHours[1].closes"));
        Assert.Single(Errors(result, "openingHours[2].day"));
        Assert.Equal(["Required."], Errors(result, "openingHours[2].opens"));
        Assert.DoesNotContain(result.Errors.Keys, k => k.StartsWith("openingHours[0]", StringComparison.Ordinal));
    }

    [Fact]
    public void A_week_has_at_most_seven_items()
    {
        var eight = Enumerable.Repeat(new OpeningHoursRequest(DayOfWeek.Monday, T("08:00"), T("18:00")), 8).ToList();

        Assert.Equal(["Can have at most 7 items, one per day."], Errors(ResourceService.Validate(new SetOpeningHoursRequest(eight)), "openingHours"));
    }

    [Fact]
    public void A_slot_check_needs_a_date_and_times()
    {
        var result = ResourceService.Validate(new SlotCheckQuery(null, T("10:00"), T("09:00")));

        Assert.Equal(["Required."], Errors(result, "date"));
        Assert.Equal(["Must be after startTime."], Errors(result, "endTime"));
    }

    [Fact]
    public void A_resource_type_needs_a_code_and_a_name()
    {
        var result = ResourceTypeService.Validate(new CreateResourceTypeRequest(null, ""));

        Assert.Equal(["Required."], Errors(result, "code"));
        Assert.Equal(["Required."], Errors(result, "name"));
        Assert.True(ResourceTypeService.Validate(new CreateResourceTypeRequest("ROOM", "Meeting room")).IsValid);
    }

    [Fact]
    public void A_series_request_needs_its_rule()
    {
        var result = SeriesService.Validate(new CreateSeriesRequest(1, "Stand-up", T("09:00"), T("09:30"), null, null, null));

        Assert.Equal(["Required."], Errors(result, "frequency"));
        Assert.Equal(["Required."], Errors(result, "firstDate"));
        Assert.Equal(["Required."], Errors(result, "until"));
    }

    [Fact]
    public void A_series_cannot_end_before_it_starts_or_repeat_too_rarely()
    {
        var result = SeriesService.Validate(new CreateSeriesRequest(1, "Stand-up", T("09:00"), T("09:30"), RecurrenceFrequency.Weekly, Wednesday, Tuesday, Interval: 13));

        Assert.Equal(["Must be on or after firstDate."], Errors(result, "until"));
        Assert.Equal(["Must be between 1 and 12."], Errors(result, "interval"));
    }

    [Fact]
    public void Days_of_the_week_belong_to_weekly_series_and_cannot_repeat()
    {
        var daily = SeriesService.Validate(new CreateSeriesRequest(1, "Stand-up", T("09:00"), T("09:30"), RecurrenceFrequency.Daily, Tuesday, Wednesday, DaysOfWeek: [DayOfWeek.Monday]));
        var repeated = SeriesService.Validate(new CreateSeriesRequest(1, "Stand-up", T("09:00"), T("09:30"), RecurrenceFrequency.Weekly, Tuesday, Wednesday, DaysOfWeek: [DayOfWeek.Monday, DayOfWeek.Monday]));

        Assert.Equal(["Can only be given for a weekly series."], Errors(daily, "daysOfWeek"));
        Assert.Equal(["Must not repeat an item."], Errors(repeated, "daysOfWeek"));
    }

    [Fact]
    public void A_series_conflict_mode_must_be_known()
    {
        var result = SeriesService.Validate(new CreateSeriesRequest(1, "Stand-up", T("09:00"), T("09:30"), RecurrenceFrequency.Weekly, Tuesday, Wednesday, ConflictMode: (SeriesConflictMode)4));

        Assert.Equal(["Must be one of: BookAvailable, AllOrNothing."], Errors(result, "conflictMode"));
    }

    [Theory]
    [InlineData(null, "Required.")]
    [InlineData(10, "Must be between 15 and 1440.")]
    [InlineData(50, "Must be a multiple of 15.")]
    [InlineData(1445, "Must be between 15 and 1440.")]
    public void A_free_slot_search_needs_a_duration_on_the_grid(int? minutes, string error)
    {
        var result = AvailabilityService.Validate(new AvailabilityQuery(1, Tuesday, minutes));

        Assert.Contains(error, Errors(result, "durationMinutes"));
    }

    [Fact]
    public void A_free_slot_search_can_be_limited_to_part_of_the_day()
    {
        var backwards = AvailabilityService.Validate(new AvailabilityQuery(1, Tuesday, 60, From: T("14:00"), To: T("12:00")));
        var valid = AvailabilityService.Validate(new AvailabilityQuery(1, Tuesday, 60, 4, T("12:00"), T("14:00")));

        Assert.Equal(["Must be after from."], Errors(backwards, "to"));
        Assert.True(valid.IsValid);
    }

    [Fact]
    public void The_next_slot_search_looks_at_most_sixty_days_ahead()
    {
        var result = AvailabilityService.Validate(new NextSlotQuery(1, 60, Days: 61));

        Assert.Equal(["Must be between 1 and 60."], Errors(result, "days"));
        Assert.Equal(["Required."], Errors(AvailabilityService.Validate(new NextSlotQuery(null, 60)), "resourceTypeId"));
    }

    [Fact]
    public void Conflict_filters_are_checked()
    {
        var result = ConflictService.Validate(new ConflictQuery(SeriesId: -1, From: Wednesday, To: Tuesday));

        Assert.Equal(["Must be a positive number."], Errors(result, "seriesId"));
        Assert.Equal(["Must be on or after from."], Errors(result, "to"));
    }
}
