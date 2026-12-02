using BookWise.Application.Bookings;
using BookWise.Application.Conflicts;
using BookWise.Application.Resources;
using BookWise.Application.Series;
using BookWise.Domain.Bookings;
using BookWise.Domain.Series;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class SeedDataTests(SeededApiFactory factory) : IClassFixture<SeededApiFactory>
{
    private readonly TestApi _api = factory.Api();

    private async Task<IReadOnlyList<BookingDto>> BookingsAsync() =>
        (await _api.ListAsync<BookingDto>("/api/bookings?pageSize=100")).Items;

    [Fact]
    public async Task The_seed_has_a_free_resource_and_an_inactive_one()
    {
        var resources = (await _api.ListAsync<ResourceDto>("/api/resources?pageSize=100")).Items;
        var bookings = await BookingsAsync();

        Assert.Equal(7, resources.Count);
        Assert.False(Assert.Single(resources, r => r.Code == "ROOM-OLD").IsActive);
        var freeDesk = Assert.Single(resources, r => r.Code == "DESK-2");
        Assert.DoesNotContain(bookings, b => b.ResourceId == freeDesk.Id);
    }

    [Fact]
    public async Task The_seed_has_bookings_back_to_back_with_the_buffer_between_them()
    {
        var planning = Assert.Single(await BookingsAsync(), b => b.Title == "Weekly planning");
        var call = Assert.Single(await BookingsAsync(), b => b.Title == "Supplier call");

        Assert.Equal(planning.ResourceId, call.ResourceId);
        Assert.Equal(planning.End.AddMinutes(15), call.Start);
    }

    [Fact]
    public async Task The_seed_has_requests_turned_down_for_an_overlap_and_for_the_buffer()
    {
        var conflicts = (await _api.ListAsync<ConflictRejectionDto>("/api/conflicts?pageSize=100")).Items;
        var single = conflicts.Where(c => c.Title == "Budget review").OrderBy(c => c.Start).ToList();

        Assert.Equal(8, conflicts.Count);
        Assert.Equal(2, single.Count);
        Assert.StartsWith("The time overlaps", single[0].Message, StringComparison.Ordinal);
        Assert.StartsWith("The time is within the 15-minute buffer", single[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_seed_has_past_cancelled_moved_and_locked_bookings()
    {
        var bookings = await BookingsAsync();

        Assert.True(Assert.Single(bookings, b => b.Title == "Project kick-off").End < At(Monday, "09:00"));
        var interview = Assert.Single(bookings, b => b.Title == "Interview");
        Assert.Equal(BookingStatus.Cancelled, interview.Status);
        Assert.Equal("Candidate withdrew", interview.CancellationReason);
        Assert.Equal(At(Tuesday, "15:00"), Assert.Single(bookings, b => b.Title == "One-to-one").Start);
        var delivery = Assert.Single(bookings, b => b.Title == "Delivery run");
        Assert.False(delivery.CanChange);
        Assert.Equal("VAN-1", delivery.ResourceCode);
    }

    [Fact]
    public async Task The_seed_has_series_with_clashes_skipped_days_and_unavailable_days()
    {
        var series = (await _api.ListAsync<SeriesDto>("/api/series")).Items;

        var standUp = Assert.Single(series, s => s.Title == "Team stand-up");
        Assert.Equal((7, 1), (standUp.Booked, standUp.Conflicts));
        var desk = Assert.Single(series, s => s.Title == "Desk days");
        Assert.Equal(RecurrenceFrequency.Daily, desk.Frequency);
        Assert.Equal((9, 1, 2), (desk.Booked, desk.Conflicts, desk.Skipped));
        var training = Assert.Single(series, s => s.Title == "Training block");
        Assert.Equal((4, 4), (training.Booked, training.Unavailable));
        var retrospective = Assert.Single(series, s => s.Title == "Retrospective");
        Assert.Equal(SeriesStatus.Cancelled, retrospective.Status);
        Assert.All(retrospective.Occurrences, o => Assert.Equal(BookingStatus.Cancelled, o.BookingStatus));
    }

    [Fact]
    public async Task The_seed_has_an_all_or_nothing_series_that_was_turned_down()
    {
        var conflicts = (await _api.ListAsync<ConflictRejectionDto>("/api/conflicts?pageSize=100")).Items;

        var coaching = conflicts.Where(c => c.Title == "Coaching").ToList();
        Assert.Equal(4, coaching.Count);
        Assert.All(coaching, c => Assert.Null(c.SeriesId));
        Assert.DoesNotContain((await _api.ListAsync<SeriesDto>("/api/series")).Items, s => s.Title == "Coaching");
    }
}
