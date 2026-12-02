using BookWise.Application.Audit;
using BookWise.Application.Common;
using BookWise.Application.Resources;
using BookWise.Application.Series;
using BookWise.Domain.Series;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class AuditApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private Task<PagedResult<AuditEntryDto>> HistoryAsync(string entityType, int id) =>
        _api.ListAsync<AuditEntryDto>($"/api/audit?entityType={entityType}&entityId={id}");

    [Fact]
    public async Task A_booking_is_audited_from_creation_to_cancellation()
    {
        var resource = await _api.NewResourceAsync();
        var booking = await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");
        await _api.PutBookingAsync(booking.Id, Wednesday, "14:00", "15:00");
        await _api.As("user2").PostCancelAsync(booking.Id, "No longer needed");

        var history = (await HistoryAsync("Booking", booking.Id)).Items;

        Assert.Equal(3, history.Count);
        Assert.Equal("Status changed from Confirmed to Cancelled", history[0].Summary);
        Assert.Equal("user2", history[0].Actor);
        Assert.Equal("No longer needed", history[0].Changes.GetProperty("CancellationReason").GetProperty("to").GetString());
        Assert.StartsWith("Changed ", history[1].Summary, StringComparison.Ordinal);
        Assert.Equal("2026-03-18T10:00:00", history[1].Changes.GetProperty("Start").GetProperty("from").GetString());
        Assert.Equal("2026-03-18T14:00:00", history[1].Changes.GetProperty("Start").GetProperty("to").GetString());
        Assert.Equal("Booking created", history[2].Summary);
        Assert.Equal("user1", history[2].Actor);
    }

    [Fact]
    public async Task Booking_a_resource_adds_no_entry_for_the_resource_itself()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Wednesday, "10:00", "11:00");
        await _api.BookAsync(resource.Id, Wednesday, "12:00", "13:00");

        var history = (await HistoryAsync("Resource", resource.Id)).Items;

        Assert.Equal("Resource created", Assert.Single(history).Summary);
    }

    [Fact]
    public async Task Opening_hours_changes_record_the_old_and_new_week()
    {
        var resource = await _api.NewResourceAsync();
        await _api.Client.PutJsonAsync($"/api/resources/{resource.Id}/opening-hours", new SetOpeningHoursRequest(Hours("09:00", "17:00", DayOfWeek.Monday)));

        var change = (await HistoryAsync("Resource", resource.Id)).Items[0];

        Assert.Equal("Changed OpeningHours", change.Summary);
        var hours = change.Changes.GetProperty("OpeningHours");
        Assert.Equal(5, hours.GetProperty("from").GetArrayLength());
        var monday = Assert.Single(hours.GetProperty("to").EnumerateArray());
        Assert.Equal("Monday", monday.GetProperty("day").GetString());
        Assert.Equal("09:00:00", monday.GetProperty("opens").GetString());
    }

    [Fact]
    public async Task Deactivating_a_resource_is_summarised()
    {
        var resource = await _api.NewResourceAsync();
        await _api.Client.PostAsync($"/api/resources/{resource.Id}/deactivate", null);

        Assert.Equal("Resource deactivated", (await HistoryAsync("Resource", resource.Id)).Items[0].Summary);
    }

    [Fact]
    public async Task Series_and_turned_down_requests_are_audited()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Wednesday.AddDays(7), "09:00", "10:00");
        var series = await _api.As("user4").CreateSeriesAsync(Series(resource.Id, RecurrenceFrequency.Weekly, Wednesday, Wednesday.AddDays(7)));
        await _api.As("user4").Client.PostJsonAsync($"/api/series/{series.Id}/cancel", new CancelSeriesRequest("Not needed"));

        var history = (await HistoryAsync("BookingSeries", series.Id)).Items;
        var rejections = await _api.ListAsync<AuditEntryDto>("/api/audit?entityType=ConflictRejection&actor=user4");

        Assert.Equal(["Status changed from Active to Cancelled", "BookingSeries created"], history.Select(e => e.Summary));
        Assert.Equal(2, history[1].Changes.GetProperty("Occurrences").GetArrayLength());
        Assert.Contains(rejections.Items, e => e.Summary == "ConflictRejection created");
    }
}
