using BookWise.Application.Availability;

namespace BookWise.Api.Endpoints;

public static class AvailabilityEndpoints
{
    public static IEndpointRouteBuilder MapAvailabilityEndpoints(this IEndpointRouteBuilder app)
    {
        var availability = app.MapGroup("/api/availability").WithTags("Availability");

        availability.MapGet("/", ([AsParameters] AvailabilityQuery query, AvailabilityService service, CancellationToken ct) =>
            service.SearchAsync(query, ct));

        availability.MapGet("/next", ([AsParameters] NextSlotQuery query, AvailabilityService service, CancellationToken ct) =>
            service.NextAsync(query, ct));

        return app;
    }
}
