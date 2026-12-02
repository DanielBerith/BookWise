using System.Net;
using BookWise.Application.Availability;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class AvailabilityApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Resources_with_room_are_listed_earliest_first()
    {
        var type = await _api.CreateTypeAsync();
        var busy = await _api.CreateResourceAsync(type.Id, capacity: 8, buffer: 15);
        var large = await _api.CreateResourceAsync(type.Id, capacity: 20, buffer: 0);
        await _api.CreateResourceAsync(type.Id, capacity: 2);
        var inactive = await _api.CreateResourceAsync(type.Id, capacity: 8);
        await _api.Client.PostAsync($"/api/resources/{inactive.Id}/deactivate", null);
        await _api.BookAsync(busy.Id, Tuesday, "08:00", "10:00");
        await _api.BookAsync(busy.Id, Tuesday, "12:00", "13:00");

        var result = await _api.Client.GetOkAsync<AvailabilityDto>($"/api/availability?resourceTypeId={type.Id}&date=2026-03-17&durationMinutes=60&attendees=4");

        Assert.Equal(type.Code, result.ResourceTypeCode);
        Assert.Equal(4, result.Attendees);
        Assert.Equal([large.Id, busy.Id], result.Resources.Select(r => r.ResourceId));
        Assert.Equal(At(Tuesday, "08:00"), result.Resources[0].FirstStart);
        var windows = result.Resources[1].Windows;
        Assert.Equal([(At(Tuesday, "10:15"), At(Tuesday, "11:45")), (At(Tuesday, "13:15"), At(Tuesday, "18:00"))], windows.Select(w => (w.From, w.To)));
        Assert.Equal(At(Tuesday, "10:45"), windows[0].LatestStart);
        Assert.Equal(90, windows[0].Minutes);
    }

    [Fact]
    public async Task Gaps_shorter_than_the_duration_are_not_offered()
    {
        var resource = await _api.NewResourceAsync(buffer: 0);
        await _api.BookAsync(resource.Id, Tuesday, "08:00", "12:00");
        await _api.BookAsync(resource.Id, Tuesday, "12:30", "18:00");

        var result = await _api.Client.GetOkAsync<AvailabilityDto>($"/api/availability?resourceTypeId={resource.ResourceTypeId}&date=2026-03-17&durationMinutes=60");

        Assert.Empty(result.Resources);
    }

    [Fact]
    public async Task Today_only_offers_times_still_to_come()
    {
        var resource = await _api.NewResourceAsync();

        var result = await _api.Client.GetOkAsync<AvailabilityDto>($"/api/availability?resourceTypeId={resource.ResourceTypeId}&date=2026-03-16&durationMinutes=30");

        Assert.Equal(At(Monday, "09:00"), Assert.Single(result.Resources).FirstStart);
    }

    [Fact]
    public async Task The_search_can_be_limited_to_part_of_the_day()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Tuesday, "13:00", "14:00");

        var result = await _api.Client.GetOkAsync<AvailabilityDto>($"/api/availability?resourceTypeId={resource.ResourceTypeId}&date=2026-03-17&durationMinutes=60&from=12:00&to=16:00");

        var window = Assert.Single(Assert.Single(result.Resources).Windows);
        Assert.Equal(At(Tuesday, "14:15"), window.From);
        Assert.Equal(At(Tuesday, "16:00"), window.To);
    }

    [Fact]
    public async Task Nothing_is_free_on_a_closed_day()
    {
        var resource = await _api.NewResourceAsync();

        var result = await _api.Client.GetOkAsync<AvailabilityDto>($"/api/availability?resourceTypeId={resource.ResourceTypeId}&date=2026-03-21&durationMinutes=60");

        Assert.Empty(result.Resources);
    }

    [Fact]
    public async Task The_next_slot_is_found_on_the_first_day_with_room()
    {
        var type = await _api.CreateTypeAsync();
        var desk = await _api.CreateResourceAsync(type.Id, capacity: 1, buffer: 0, hours: Weekdays("07:00", "19:00"));
        await _api.BookAsync(desk.Id, Monday, "09:00", "19:00");
        await _api.BookAsync(desk.Id, Tuesday, "07:00", "19:00");

        var next = await _api.Client.GetOkAsync<NextSlotDto>($"/api/availability/next?resourceTypeId={type.Id}&durationMinutes=480");

        Assert.True(next.Found);
        Assert.Equal(desk.Code, next.ResourceCode);
        Assert.Equal(At(Wednesday, "07:00"), next.Start);
        Assert.Equal(At(Wednesday, "15:00"), next.End);
        Assert.Equal(Monday, next.SearchedFrom);
        Assert.Equal(Monday.AddDays(13), next.SearchedUntil);
    }

    [Fact]
    public async Task The_next_slot_prefers_the_smallest_resource_that_fits()
    {
        var type = await _api.CreateTypeAsync();
        await _api.CreateResourceAsync(type.Id, capacity: 20);
        var small = await _api.CreateResourceAsync(type.Id, capacity: 6);

        var next = await _api.Client.GetOkAsync<NextSlotDto>($"/api/availability/next?resourceTypeId={type.Id}&durationMinutes=60&attendees=4&fromDate=2026-03-18");

        Assert.Equal(small.Id, next.ResourceId);
        Assert.Equal(At(Wednesday, "08:00"), next.Start);
    }

    [Fact]
    public async Task The_next_slot_search_stops_after_the_given_days()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Tuesday, "08:00", "18:00");

        var next = await _api.Client.GetOkAsync<NextSlotDto>($"/api/availability/next?resourceTypeId={resource.ResourceTypeId}&durationMinutes=60&fromDate=2026-03-17&days=1");

        Assert.False(next.Found);
        Assert.Null(next.Start);
        Assert.Equal(Tuesday, next.SearchedUntil);
    }

    [Fact]
    public async Task A_start_date_in_the_past_searches_from_today()
    {
        var resource = await _api.NewResourceAsync();

        var next = await _api.Client.GetOkAsync<NextSlotDto>($"/api/availability/next?resourceTypeId={resource.ResourceTypeId}&durationMinutes=60&fromDate=2026-03-01");

        Assert.Equal(Monday, next.SearchedFrom);
        Assert.Equal(At(Monday, "09:00"), next.Start);
    }

    [Fact]
    public async Task An_unknown_type_is_not_found_and_odd_durations_are_invalid()
    {
        await (await _api.Client.GetAsync("/api/availability?resourceTypeId=99999&date=2026-03-17&durationMinutes=60")).ProblemAsync(HttpStatusCode.NotFound);
        var problem = await (await _api.Client.GetAsync("/api/availability?resourceTypeId=1&date=2026-03-17&durationMinutes=50")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal(["Must be a multiple of 15."], problem.FieldErrors("durationMinutes"));
    }
}
