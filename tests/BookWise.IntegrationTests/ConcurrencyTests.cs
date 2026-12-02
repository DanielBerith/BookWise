using System.Net;
using BookWise.Application.Bookings;
using BookWise.Application.Conflicts;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class ConcurrencyTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Requests_for_the_same_time_at_once_book_it_only_once()
    {
        var resource = await _api.NewResourceAsync();
        var clients = Enumerable.Range(1, 8).Select(i => _api.As($"user{i}")).ToList();

        var responses = await Task.WhenAll(clients.Select(c => c.PostBookingAsync(resource.Id, Tuesday, "10:00", "11:00")));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Single((await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}")).Items);
        Assert.Equal(7, (await _api.ListAsync<ConflictRejectionDto>($"/api/conflicts?resourceId={resource.Id}")).TotalCount);
    }

    [Fact]
    public async Task Requests_that_only_clash_through_the_buffer_are_also_kept_apart()
    {
        var resource = await _api.NewResourceAsync(buffer: 30);
        var times = new[] { ("09:00", "10:00"), ("10:15", "11:00"), ("11:00", "12:00"), ("12:30", "13:00") };

        var responses = await Task.WhenAll(times.Select(t => _api.PostBookingAsync(resource.Id, Wednesday, t.Item1, t.Item2)));

        var bookings = (await _api.ListAsync<BookingDto>($"/api/bookings?resourceId={resource.Id}")).Items;
        for (var i = 1; i < bookings.Count; i++)
        {
            Assert.True(bookings[i].Start >= bookings[i - 1].End.AddMinutes(30), "Two bookings ended up inside each other's buffer.");
        }

        Assert.Equal(bookings.Count, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Contains(bookings, b => b.Start == At(Wednesday, "12:30"));
    }

    [Fact]
    public async Task Bookings_on_different_resources_do_not_hold_each_other_up()
    {
        var resources = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => _api.NewResourceAsync()));

        var responses = await Task.WhenAll(resources.Select(r => _api.PostBookingAsync(r.Id, Tuesday, "10:00", "11:00")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
    }
}
