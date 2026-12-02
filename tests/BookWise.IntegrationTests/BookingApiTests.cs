using System.Net;
using BookWise.Application.Bookings;
using BookWise.Application.Conflicts;
using BookWise.Domain.Bookings;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class BookingApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task A_booking_is_confirmed_with_its_cancellation_deadline()
    {
        var resource = await _api.NewResourceAsync(cutoff: 24);

        var response = await _api.PostBookingAsync(resource.Id, Wednesday, "10:00", "11:30", attendees: 5, title: "Quarterly review");
        var booking = await response.ReadAsync<BookingDto>(HttpStatusCode.Created);

        Assert.Equal($"/api/bookings/{booking.Id}", response.Headers.Location!.ToString());
        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(resource.Code, booking.ResourceCode);
        Assert.Equal(Wednesday, booking.Date);
        Assert.Equal(At(Wednesday, "10:00"), booking.Start);
        Assert.Equal(At(Wednesday, "11:30"), booking.End);
        Assert.Equal(5, booking.Attendees);
        Assert.Equal("user1", booking.BookedBy);
        Assert.Equal(At(Tuesday, "10:00"), booking.CancellationDeadline);
        Assert.True(booking.CanChange);
        Assert.Equal([BookingStatus.Cancelled], booking.AllowedTransitions);
    }

    [Fact]
    public async Task Making_a_booking_raises_an_event()
    {
        var resource = await _api.NewResourceAsync();

        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var created = Assert.Single(factory.Events.Received<BookingCreated>(), e => e.BookingId == booking.Id);
        Assert.Equal(resource.Id, created.ResourceId);
        Assert.Equal(At(Wednesday, "10:00"), created.Start);
        Assert.Null(created.SeriesId);
    }

    [Fact]
    public async Task The_next_booking_can_start_once_the_buffer_has_passed()
    {
        var resource = await _api.NewResourceAsync(buffer: 15);
        await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");

        var afterBuffer = await _api.PostBookingAsync(resource.Id, Tuesday, "10:15", "11:00");
        var beforeBuffer = await _api.PostBookingAsync(resource.Id, Tuesday, "08:00", "08:45");

        await afterBuffer.ShouldHaveStatusAsync(HttpStatusCode.Created);
        await beforeBuffer.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_booking_inside_the_buffer_is_turned_down_and_recorded()
    {
        var resource = await _api.NewResourceAsync(buffer: 15);
        var first = await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");

        var problem = await (await _api.As("user2").PostBookingAsync(resource.Id, Tuesday, "10:00", "11:00", title: "Too close")).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("booking_conflict", problem.Code());
        Assert.Equal($"The time is within the 15-minute buffer kept around booking {first.Id} (2026-03-17 09:00–10:00).", problem.GetProperty("detail").GetString());
        var conflict = Assert.Single(problem.GetProperty("conflicts").EnumerateArray());
        Assert.Equal(first.Id, conflict.GetProperty("bookingId").GetInt32());

        var rejection = await _api.Client.GetOkAsync<ConflictRejectionDto>($"/api/conflicts/{problem.GetProperty("rejectionId").GetInt32()}");
        Assert.Equal("Too close", rejection.Title);
        Assert.Equal("user2", rejection.RequestedBy);
        Assert.Equal([first.Id], rejection.ConflictingBookingIds);
        Assert.Equal(At(Tuesday, "10:00"), rejection.Start);
    }

    [Fact]
    public async Task A_turned_down_request_raises_an_event()
    {
        var resource = await _api.NewResourceAsync();
        var first = await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");

        var problem = await (await _api.PostBookingAsync(resource.Id, Tuesday, "09:30", "10:30")).ProblemAsync(HttpStatusCode.Conflict);

        var rejected = Assert.Single(factory.Events.Received<BookingConflictRejected>(), e => e.RejectionId == problem.GetProperty("rejectionId").GetInt32());
        Assert.Equal([first.Id], rejected.ConflictingBookingIds);
        Assert.Equal(At(Tuesday, "09:30"), rejected.Start);
        Assert.DoesNotContain(factory.Events.Received<BookingCreated>(), e => e.ResourceId == resource.Id && e.Start == At(Tuesday, "09:30"));
    }

    [Fact]
    public async Task An_overlap_lists_every_booking_in_the_way()
    {
        var resource = await _api.NewResourceAsync(buffer: 0);
        var first = await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");
        var second = await _api.BookAsync(resource.Id, Tuesday, "11:00", "12:00");

        var problem = await (await _api.PostBookingAsync(resource.Id, Tuesday, "09:30", "11:30")).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal($"The time overlaps booking {first.Id} (2026-03-17 09:00–10:00).", problem.GetProperty("detail").GetString());
        Assert.Equal([first.Id, second.Id], problem.GetProperty("conflicts").EnumerateArray().Select(c => c.GetProperty("bookingId").GetInt32()));
    }

    [Theory]
    [InlineData("2026-03-21", "09:00", "10:00", 1, "closed")]
    [InlineData("2026-03-17", "07:30", "09:00", 1, "outside_opening_hours")]
    [InlineData("2026-03-17", "09:00", "10:00", 9, "over_capacity")]
    [InlineData("2026-03-16", "08:00", "09:00", 1, "in_past")]
    [InlineData("2027-03-17", "09:00", "10:00", 1, "too_far_ahead")]
    public async Task Broken_rules_are_reported_with_a_code(string date, string start, string end, int attendees, string code)
    {
        var resource = await _api.NewResourceAsync(capacity: 8);

        var response = await _api.PostBookingAsync(resource.Id, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), start, end, attendees);

        Assert.Equal(code, (await response.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Empty((await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}")).Items);
    }

    [Fact]
    public async Task Times_off_the_quarter_hour_are_invalid_input()
    {
        var resource = await _api.NewResourceAsync();

        var problem = await (await _api.PostBookingAsync(resource.Id, Tuesday, "09:05", "10:00")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be on a quarter of an hour (:00, :15, :30 or :45)."], problem.FieldErrors("startTime"));
    }

    [Fact]
    public async Task Booking_an_unknown_resource_is_not_found()
    {
        await (await _api.PostBookingAsync(99_999, Tuesday, "09:00", "10:00")).ProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cancelling_frees_the_time_and_raises_an_event()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var cancelled = await (await _api.As("user2").PostCancelAsync(booking.Id, "Plans changed")).ReadAsync<BookingDto>();
        var replacement = await _api.PostBookingAsync(resource.Id, Wednesday, "10:00", "11:00");

        Assert.Equal(BookingStatus.Cancelled, cancelled.Status);
        Assert.Equal("user2", cancelled.CancelledBy);
        Assert.Equal("Plans changed", cancelled.CancellationReason);
        Assert.False(cancelled.CanChange);
        Assert.Empty(cancelled.AllowedTransitions);
        await replacement.ShouldHaveStatusAsync(HttpStatusCode.Created);
        var raised = Assert.Single(factory.Events.Received<BookingCancelled>(), e => e.BookingId == booking.Id);
        Assert.Equal("Plans changed", raised.Reason);
    }

    [Fact]
    public async Task A_reason_is_optional_when_cancelling()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var cancelled = await (await _api.Client.PostAsync($"/api/bookings/{booking.Id}/cancel", null)).ReadAsync<BookingDto>();

        Assert.Null(cancelled.CancellationReason);
    }

    [Fact]
    public async Task A_booking_cannot_be_cancelled_twice()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");
        await _api.PostCancelAsync(booking.Id);

        var problem = await (await _api.PostCancelAsync(booking.Id)).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("invalid_status_transition", problem.Code());
        Assert.Equal("Booking cannot move from Cancelled to Cancelled.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_booking_cannot_be_cancelled_after_its_cut_off()
    {
        var resource = await _api.NewResourceAsync(cutoff: 24);
        var booking = await _api.BookAsync(resource.Id, Tuesday, "08:00", "09:00");

        var problem = await (await _api.PostCancelAsync(booking.Id)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.False(booking.CanChange);
        Assert.Empty(booking.AllowedTransitions);
        Assert.Equal("cancellation_cutoff_passed", problem.Code());
        Assert.Equal("This booking could be cancelled or changed until 24 hour(s) before it starts; the deadline was 2026-03-16 08:00.", problem.GetProperty("detail").GetString());
        Assert.Equal(BookingStatus.Confirmed, (await _api.GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task A_booking_can_be_moved_to_a_free_time()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var moved = await (await _api.PutBookingAsync(booking.Id, Wednesday, "14:00", "15:30", attendees: 4, title: "Moved")).ReadAsync<BookingDto>();
        var oldTimeFree = await _api.PostBookingAsync(resource.Id, Wednesday, "10:00", "11:00");

        Assert.Equal(At(Wednesday, "14:00"), moved.Start);
        Assert.Equal(At(Wednesday, "15:30"), moved.End);
        Assert.Equal("Moved", moved.Title);
        Assert.Equal(4, moved.Attendees);
        await oldTimeFree.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_booking_can_grow_into_its_own_time()
    {
        var resource = await _api.NewResourceAsync(buffer: 30);
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var longer = await _api.PutBookingAsync(booking.Id, Wednesday, "09:30", "11:30");

        await longer.ShouldHaveStatusAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Moving_into_another_booking_is_turned_down_and_recorded()
    {
        var resource = await _api.NewResourceAsync();
        var other = await _api.BookAsync(resource.Id, Wednesday, "14:00", "15:00");
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var problem = await (await _api.PutBookingAsync(booking.Id, Wednesday, "14:30", "15:30", title: "Clashing move")).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal([other.Id], problem.GetProperty("conflicts").EnumerateArray().Select(c => c.GetProperty("bookingId").GetInt32()));
        Assert.Equal(At(Wednesday, "10:00"), (await _api.GetBookingAsync(booking.Id)).Start);
        Assert.Contains((await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}")).Items, r => r.Title == "Clashing move");
    }

    [Fact]
    public async Task A_booking_cannot_be_changed_after_its_cut_off()
    {
        var resource = await _api.NewResourceAsync(cutoff: 24);
        var booking = await _api.BookAsync(resource.Id, Tuesday, "08:00", "09:00");

        var problem = await (await _api.PutBookingAsync(booking.Id, Wednesday, "10:00", "11:00")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("cancellation_cutoff_passed", problem.Code());
    }

    [Fact]
    public async Task A_cancelled_booking_cannot_be_changed()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");
        await _api.PostCancelAsync(booking.Id);

        var problem = await (await _api.PutBookingAsync(booking.Id, Wednesday, "12:00", "13:00")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("booking_not_confirmed", problem.Code());
    }

    [Fact]
    public async Task Bookings_can_be_filtered_and_paged()
    {
        var type = await _api.CreateTypeAsync();
        var resource = await _api.CreateResourceAsync(type.Id);
        var other = await _api.CreateResourceAsync(type.Id);
        var early = await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00", title: "Design review");
        var late = await _api.As("user2").BookAsync(resource.Id, Wednesday.AddDays(1), "09:00", "10:00");
        var cancelled = await _api.BookAsync(resource.Id, Wednesday, "09:00", "10:00");
        var elsewhere = await _api.BookAsync(other.Id, Wednesday, "09:00", "10:00");
        await _api.PostCancelAsync(cancelled.Id);

        var ofResource = await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}");
        var ofType = await _api.ListAsync<BookingDto>($"/api/bookings?resourceTypeId={type.Id}&status=Confirmed");
        var byUser = await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}&bookedBy=user2");
        var inRange = await _api.ListAsync<BookingDto>($"/api/bookings?resourceTypeId={type.Id}&from=2026-03-18&to=2026-03-18");
        var searched = await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}&search=design");
        var paged = await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}&page=2&pageSize=2");

        Assert.Equal([early.Id, cancelled.Id, late.Id], ofResource.Items.Select(b => b.Id));
        Assert.Equal([early.Id, elsewhere.Id, late.Id], ofType.Items.Select(b => b.Id));
        Assert.Equal(late.Id, Assert.Single(byUser.Items).Id);
        Assert.Equal([cancelled.Id, elsewhere.Id], inRange.Items.Select(b => b.Id).Order());
        Assert.Equal(early.Id, Assert.Single(searched.Items).Id);
        Assert.Equal(late.Id, Assert.Single(paged.Items).Id);
        Assert.Equal(2, paged.TotalPages);
        Assert.True(paged.HasPreviousPage);
    }

    [Fact]
    public async Task Turned_down_requests_can_be_listed_by_resource_and_requester()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");
        await _api.As("user5").PostBookingAsync(resource.Id, Tuesday, "09:00", "09:30");
        await _api.As("user6").PostBookingAsync(resource.Id, Tuesday, "09:30", "10:00");

        var all = await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}");
        var byUser = await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}&requestedBy=user5");
        var otherDay = await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}&from=2026-03-18");

        Assert.Equal(["user6", "user5"], all.Items.Select(r => r.RequestedBy));
        Assert.Equal(At(Tuesday, "09:00"), Assert.Single(byUser.Items).Start);
        Assert.Empty(otherDay.Items);
    }
}
