using System.Net;
using System.Text;
using BookWise.IntegrationTests.Infrastructure;
using static BookWise.IntegrationTests.Infrastructure.TestApi;

namespace BookWise.IntegrationTests;

public class ProblemDetailsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly TestApi _api = factory.Api();

    [Fact]
    public async Task Unknown_records_return_404_problem_details()
    {
        var problem = await (await _api.Client.GetAsync("/api/bookings/424242")).ProblemAsync(HttpStatusCode.NotFound);

        Assert.Equal(404, problem.GetProperty("status").GetInt32());
        Assert.Equal("Not found.", problem.GetProperty("title").GetString());
        Assert.Equal("Booking 424242 was not found.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Invalid_input_returns_400_with_field_errors()
    {
        var problem = await (await _api.Client.GetAsync("/api/bookings?search=" + new string('x', 101))).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal("One or more validation errors occurred.", problem.GetProperty("title").GetString());
        Assert.Equal(["Must be at most 100 characters."], problem.FieldErrors("search"));
    }

    [Fact]
    public async Task Unreadable_bodies_and_query_values_return_400()
    {
        using var content = new StringContent("{ not json", Encoding.UTF8, "application/json");
        var body = await (await _api.Client.PostAsync("/api/bookings", content)).ProblemAsync(HttpStatusCode.BadRequest);
        var query = await (await _api.Client.GetAsync("/api/bookings?status=Lost")).ProblemAsync(HttpStatusCode.BadRequest);

        Assert.Equal("The request could not be read.", body.GetProperty("title").GetString());
        Assert.Equal("The request could not be read.", query.GetProperty("title").GetString());
        Assert.Contains("Lost", query.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Broken_business_rules_return_422_with_a_code()
    {
        var resource = await _api.NewResourceAsync();

        var problem = await (await _api.PostBookingAsync(resource.Id, Saturday, "09:00", "10:00")).ProblemAsync(HttpStatusCode.UnprocessableEntity);

        Assert.Equal("A business rule was broken.", problem.GetProperty("title").GetString());
        Assert.Equal("closed", problem.Code());
    }

    [Fact]
    public async Task Clashes_return_409_with_the_conflicts()
    {
        var resource = await _api.NewResourceAsync();
        await _api.BookAsync(resource.Id, Tuesday, "09:00", "10:00");

        var problem = await (await _api.PostBookingAsync(resource.Id, Tuesday, "09:00", "10:00")).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("The time clashes with other bookings.", problem.GetProperty("title").GetString());
        Assert.Equal("booking_conflict", problem.Code());
        Assert.True(problem.GetProperty("rejectionId").GetInt32() > 0);
        Assert.Equal(1, problem.GetProperty("conflicts").GetArrayLength());
    }

    [Fact]
    public async Task Duplicates_return_409_without_a_code()
    {
        var type = await _api.CreateTypeAsync();

        var problem = await (await _api.Client.PostJsonAsync("/api/resource-types", new { code = type.Code, name = "Again" })).ProblemAsync(HttpStatusCode.Conflict);

        Assert.Equal("Conflict.", problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty("code", out _));
    }
}
