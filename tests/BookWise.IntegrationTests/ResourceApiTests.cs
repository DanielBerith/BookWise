using System.Net;
using BookWise.Application.Conflicts;
using BookWise.Application.Resources;
using BookWise.Application.ResourceTypes;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class ResourceApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Resource_types_can_be_created_renamed_and_listed()
    {
        var code = UniqueCode("TYPE");
        var created = await (await _api.Client.PostJsonAsync("/api/resource-types", new CreateResourceTypeRequest(code.ToLowerInvariant(), "Parking space"))).ReadAsync<ResourceTypeDto>(HttpStatusCode.Created);
        await _api.CreateResourceAsync(created.Id);

        var renamed = await (await _api.Client.PutJsonAsync($"/api/resource-types/{created.Id}", new RenameResourceTypeRequest("Parking bay"))).ReadAsync<ResourceTypeDto>();
        var listed = await _api.ListAsync<ResourceTypeDto>($"/api/resource-types?search={code}");

        Assert.Equal(code, created.Code);
        Assert.Equal("Parking bay", renamed.Name);
        Assert.Equal(1, Assert.Single(listed.Items).ResourceCount);
    }

    [Fact]
    public async Task A_resource_type_code_is_unique()
    {
        var type = await _api.CreateTypeAsync();

        var response = await _api.Client.PostJsonAsync("/api/resource-types", new CreateResourceTypeRequest(type.Code, "Again"));

        var problem = await response.ProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal($"Resource type code {type.Code} is already in use.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_resource_is_created_with_its_week_in_order()
    {
        var type = await _api.CreateTypeAsync();
        var hours = Hours("09:00", "13:00", DayOfWeek.Saturday).Concat(Weekdays()).ToArray();

        var resource = await _api.CreateResourceAsync(type.Id, capacity: 12, buffer: 10, cutoff: 4, hours: hours);

        Assert.Equal(type.Code, resource.ResourceTypeCode);
        Assert.Equal(12, resource.Capacity);
        Assert.Equal(10, resource.BufferMinutes);
        Assert.Equal(4, resource.CancellationCutoffHours);
        Assert.True(resource.IsActive);
        Assert.Equal(DayOfWeek.Monday, resource.OpeningHours[0].Day);
        Assert.Equal(new OpeningHoursDto(DayOfWeek.Saturday, T("09:00"), T("13:00")), resource.OpeningHours[^1]);
    }

    [Fact]
    public async Task A_resource_code_is_unique_and_its_type_must_exist()
    {
        var resource = await _api.NewResourceAsync();

        var duplicate = await _api.PostResourceAsync(resource.ResourceTypeId, code: resource.Code);
        var unknownType = await _api.PostResourceAsync(99_999);

        await duplicate.ProblemAsync(HttpStatusCode.Conflict);
        var problem = await unknownType.ProblemAsync(HttpStatusCode.NotFound);
        Assert.Equal("Resource type 99999 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Opening_hours_with_a_day_twice_are_refused()
    {
        var type = await _api.CreateTypeAsync();
        var hours = Hours("08:00", "12:00", DayOfWeek.Monday).Concat(Hours("13:00", "17:00", DayOfWeek.Monday)).ToArray();

        var problem = await (await _api.PostResourceAsync(type.Id, hours: hours)).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("duplicate_opening_day", problem.Code());
    }

    [Fact]
    public async Task Invalid_fields_are_reported_by_name()
    {
        var type = await _api.CreateTypeAsync();
        var hours = new[] { new OpeningHoursRequest(DayOfWeek.Monday, T("09:00"), T("08:00")) };

        var problem = await (await _api.PostResourceAsync(type.Id, capacity: 0, buffer: 7, hours: hours)).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be between 1 and 500."], problem.FieldErrors("capacity"));
        Assert.Equal(["Must be a multiple of 5."], problem.FieldErrors("bufferMinutes"));
        Assert.Equal(["Must be after openingHours[0].opens."], problem.FieldErrors("openingHours[0].closes"));
    }

    [Fact]
    public async Task Resources_can_be_filtered_by_type_activity_and_capacity()
    {
        var type = await _api.CreateTypeAsync();
        var small = await _api.CreateResourceAsync(type.Id, capacity: 2);
        var large = await _api.CreateResourceAsync(type.Id, capacity: 20);
        await _api.Client.PostAsync($"/api/resources/{small.Id}/deactivate", null);

        var all = await _api.ListAsync<ResourceDto>($"/api/resources?resourceTypeId={type.Id}");
        var active = await _api.ListAsync<ResourceDto>($"/api/resources?resourceTypeId={type.Id}&isActive=true");
        var roomy = await _api.ListAsync<ResourceDto>($"/api/resources?resourceTypeId={type.Id}&minCapacity=10");
        var searched = await _api.ListAsync<ResourceDto>($"/api/resources?search={small.Code}");

        Assert.Equal(2, all.TotalCount);
        Assert.Equal(large.Id, Assert.Single(active.Items).Id);
        Assert.Equal(large.Id, Assert.Single(roomy.Items).Id);
        Assert.Equal(small.Id, Assert.Single(searched.Items).Id);
    }

    [Fact]
    public async Task The_capacity_cannot_drop_below_an_upcoming_booking()
    {
        var resource = await _api.NewResourceAsync(capacity: 8);
        await _api.BookAsync(resource.Id, Tuesday, "10:00", "11:00", attendees: 6);

        var tooSmall = await _api.Client.PutJsonAsync($"/api/resources/{resource.Id}", new UpdateResourceRequest("Resource", resource.ResourceTypeId, 5, null, 15, 24));
        var updated = await (await _api.Client.PutJsonAsync($"/api/resources/{resource.Id}", new UpdateResourceRequest("Smaller room", resource.ResourceTypeId, 6, "Floor 2", 30, 12))).ReadAsync<ResourceDto>();

        Assert.Equal("capacity_below_bookings", (await tooSmall.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal(6, updated.Capacity);
        Assert.Equal("Floor 2", updated.Location);
        Assert.Equal(30, updated.BufferMinutes);
    }

    [Fact]
    public async Task Changing_the_cut_off_does_not_change_existing_bookings()
    {
        var resource = await _api.NewResourceAsync(cutoff: 2);
        var booking = await _api.BookAsync(resource.Id, Tuesday, "10:00", "11:00");

        await _api.Client.PutJsonAsync($"/api/resources/{resource.Id}", new UpdateResourceRequest("Resource", resource.ResourceTypeId, 8, null, 15, 48));

        Assert.Equal(2, (await _api.GetBookingAsync(booking.Id)).CancellationCutoffHours);
    }

    [Fact]
    public async Task New_opening_hours_must_fit_the_upcoming_bookings()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Tuesday, "17:00", "18:00");

        var refused = await _api.Client.PutJsonAsync($"/api/resources/{resource.Id}/opening-hours", new SetOpeningHoursRequest(Weekdays("08:00", "17:00")));
        var accepted = await (await _api.Client.PutJsonAsync($"/api/resources/{resource.Id}/opening-hours", new SetOpeningHoursRequest(Weekdays("07:00", "20:00")))).ReadAsync<ResourceDto>();

        var problem = await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("bookings_outside_new_hours", problem.Code());
        Assert.Contains("2026-03-17 17:00–18:00", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(T("07:00"), accepted.OpeningHours[0].Opens);
    }

    [Fact]
    public async Task A_resource_with_upcoming_bookings_cannot_be_deactivated()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");

        var refused = await _api.Client.PostAsync($"/api/resources/{resource.Id}/deactivate", null);
        await _api.PostCancelAsync(booking.Id);
        var deactivated = await (await _api.Client.PostAsync($"/api/resources/{resource.Id}/deactivate", null)).ReadAsync<ResourceDto>();

        Assert.Equal("resource_has_upcoming_bookings", (await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.False(deactivated.IsActive);
    }

    [Fact]
    public async Task An_inactive_resource_cannot_be_booked_until_it_is_activated()
    {
        var resource = await _api.NewResourceAsync();
        await _api.Client.PostAsync($"/api/resources/{resource.Id}/deactivate", null);

        var refused = await _api.PostBookingAsync(resource.Id, Tuesday, "10:00", "11:00");
        var again = await _api.Client.PostAsync($"/api/resources/{resource.Id}/deactivate", null);
        await _api.Client.PostAsync($"/api/resources/{resource.Id}/activate", null);
        var booked = await _api.PostBookingAsync(resource.Id, Tuesday, "10:00", "11:00");

        Assert.Equal("resource_inactive", (await refused.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        Assert.Equal("resource_already_inactive", (await again.ProblemAsync(HttpStatusCode.UnprocessableEntity)).Code());
        await booked.ShouldHaveStatusAsync(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_schedule_shows_bookings_with_their_buffer_and_the_free_windows()
    {
        var resource = await _api.NewResourceAsync(buffer: 15);
        var first = await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");
        var second = await _api.BookAsync(resource.Id, Tuesday, "13:00", "14:30", attendees: 3, title: "Workshop");

        var schedule = await _api.Client.GetOkAsync<ScheduleDto>($"/api/resources/{resource.Id}/schedule?date=2026-03-17");

        Assert.True(schedule.IsOpen);
        Assert.Equal(T("08:00"), schedule.Opens);
        Assert.Equal([first.Id, second.Id], schedule.Bookings.Select(b => b.BookingId));
        Assert.Equal(At(Tuesday, "08:45"), schedule.Bookings[0].BlockedFrom);
        Assert.Equal(At(Tuesday, "14:45"), schedule.Bookings[1].BlockedUntil);
        Assert.Equal("Workshop", schedule.Bookings[1].Title);
        Assert.Equal(
            [(At(Tuesday, "08:00"), At(Tuesday, "08:45")), (At(Tuesday, "10:15"), At(Tuesday, "12:45")), (At(Tuesday, "14:45"), At(Tuesday, "18:00"))],
            schedule.FreeWindows.Select(w => (w.From, w.To)));
    }

    [Fact]
    public async Task The_schedule_of_a_closed_day_is_empty()
    {
        var resource = await _api.NewResourceAsync();

        var schedule = await _api.Client.GetOkAsync<ScheduleDto>($"/api/resources/{resource.Id}/schedule?date=2026-03-21");

        Assert.False(schedule.IsOpen);
        Assert.Null(schedule.Opens);
        Assert.Empty(schedule.FreeWindows);
    }

    [Fact]
    public async Task The_schedule_of_today_starts_at_the_current_time()
    {
        var resource = await _api.NewResourceAsync();

        var schedule = await _api.Client.GetOkAsync<ScheduleDto>($"/api/resources/{resource.Id}/schedule");

        Assert.Equal(Monday, schedule.Date);
        Assert.Equal(At(Monday, "09:00"), Assert.Single(schedule.FreeWindows).From);
    }

    [Fact]
    public async Task A_time_can_be_checked_without_booking_it()
    {
        var resource = await _api.NewResourceAsync(buffer: 15);
        var booking = await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");

        var clash = await _api.Client.GetOkAsync<SlotCheckDto>($"/api/resources/{resource.Id}/check?date=2026-03-17&startTime=10:00&endTime=11:00");
        var free = await _api.Client.GetOkAsync<SlotCheckDto>($"/api/resources/{resource.Id}/check?date=2026-03-17&startTime=10:15&endTime=11:00");
        var itself = await _api.Client.GetOkAsync<SlotCheckDto>($"/api/resources/{resource.Id}/check?date=2026-03-17&startTime=09:00&endTime=10:30&excludeBookingId={booking.Id}");
        var closed = await _api.Client.GetOkAsync<SlotCheckDto>($"/api/resources/{resource.Id}/check?date=2026-03-21&startTime=09:00&endTime=10:00");

        Assert.False(clash.IsFree);
        Assert.Equal("booking_conflict", clash.Code);
        Assert.Equal(booking.Id, Assert.Single(clash.Conflicts).BookingId);
        Assert.True(free.IsFree);
        Assert.True(itself.IsFree);
        Assert.Equal("closed", closed.Code);
        Assert.Empty((await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}")).Items);
    }

    [Fact]
    public async Task An_unknown_resource_is_not_found()
    {
        var problem = await (await _api.Client.GetAsync("/api/resources/99999")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal("Resource 99999 was not found.", problem.GetProperty("detail").GetString());
    }
}
