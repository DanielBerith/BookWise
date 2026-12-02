using BookWise.Application.Bookings;
using BookWise.Application.Conflicts;

namespace BookWise.Api.Endpoints;

public static class BookingEndpoints
{
    public static IEndpointRouteBuilder MapBookingEndpoints(this IEndpointRouteBuilder app)
    {
        var bookings = app.MapGroup("/api/bookings").WithTags("Bookings");

        bookings.MapGet("/", ([AsParameters] BookingQuery query, BookingService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        bookings.MapGet("/{id:int}", (int id, BookingService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        bookings.MapPost("/", async (CreateBookingRequest request, BookingService service, CancellationToken ct) =>
        {
            var booking = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/bookings/{booking.Id}", booking);
        });

        bookings.MapPut("/{id:int}", (int id, ChangeBookingRequest request, BookingService service, CancellationToken ct) =>
            service.ChangeAsync(id, request, ct));

        bookings.MapPost("/{id:int}/cancel", (int id, CancelBookingRequest? request, BookingService service, CancellationToken ct) =>
            service.CancelAsync(id, request ?? new CancelBookingRequest(), ct));

        var conflicts = app.MapGroup("/api/conflicts").WithTags("Conflicts");

        conflicts.MapGet("/", ([AsParameters] ConflictQuery query, ConflictService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        conflicts.MapGet("/{id:int}", (int id, ConflictService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        return app;
    }
}
