using BookWise.Application.Series;

namespace BookWise.Api.Endpoints;

public static class SeriesEndpoints
{
    public static IEndpointRouteBuilder MapSeriesEndpoints(this IEndpointRouteBuilder app)
    {
        var series = app.MapGroup("/api/series").WithTags("Recurring bookings");

        series.MapGet("/", ([AsParameters] SeriesQuery query, SeriesService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        series.MapGet("/{id:int}", (int id, SeriesService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        series.MapPost("/preview", (CreateSeriesRequest request, SeriesService service, CancellationToken ct) =>
            service.PreviewAsync(request, ct));

        series.MapPost("/", async (CreateSeriesRequest request, SeriesService service, CancellationToken ct) =>
        {
            var created = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/series/{created.Id}", created);
        });

        series.MapPost("/{id:int}/cancel", (int id, CancelSeriesRequest? request, SeriesService service, CancellationToken ct) =>
            service.CancelAsync(id, request ?? new CancelSeriesRequest(), ct));

        return app;
    }
}
