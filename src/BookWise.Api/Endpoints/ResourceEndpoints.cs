using BookWise.Application.Resources;
using BookWise.Application.ResourceTypes;

namespace BookWise.Api.Endpoints;

public static class ResourceEndpoints
{
    public static IEndpointRouteBuilder MapResourceEndpoints(this IEndpointRouteBuilder app)
    {
        var types = app.MapGroup("/api/resource-types").WithTags("Resource types");

        types.MapGet("/", ([AsParameters] ResourceTypeQuery query, ResourceTypeService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        types.MapGet("/{id:int}", (int id, ResourceTypeService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        types.MapPost("/", async (CreateResourceTypeRequest request, ResourceTypeService service, CancellationToken ct) =>
        {
            var type = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/resource-types/{type.Id}", type);
        });

        types.MapPut("/{id:int}", (int id, RenameResourceTypeRequest request, ResourceTypeService service, CancellationToken ct) =>
            service.RenameAsync(id, request, ct));

        var resources = app.MapGroup("/api/resources").WithTags("Resources");

        resources.MapGet("/", ([AsParameters] ResourceQuery query, ResourceService service, CancellationToken ct) =>
            service.ListAsync(query, ct));

        resources.MapGet("/{id:int}", (int id, ResourceService service, CancellationToken ct) =>
            service.GetAsync(id, ct));

        resources.MapPost("/", async (CreateResourceRequest request, ResourceService service, CancellationToken ct) =>
        {
            var resource = await service.CreateAsync(request, ct);
            return TypedResults.Created($"/api/resources/{resource.Id}", resource);
        });

        resources.MapPut("/{id:int}", (int id, UpdateResourceRequest request, ResourceService service, CancellationToken ct) =>
            service.UpdateAsync(id, request, ct));

        resources.MapPut("/{id:int}/opening-hours", (int id, SetOpeningHoursRequest request, ResourceService service, CancellationToken ct) =>
            service.SetOpeningHoursAsync(id, request, ct));

        resources.MapPost("/{id:int}/deactivate", (int id, ResourceService service, CancellationToken ct) =>
            service.DeactivateAsync(id, ct));

        resources.MapPost("/{id:int}/activate", (int id, ResourceService service, CancellationToken ct) =>
            service.ActivateAsync(id, ct));

        resources.MapGet("/{id:int}/schedule", (int id, DateOnly? date, ResourceService service, CancellationToken ct) =>
            service.ScheduleAsync(id, date, ct));

        resources.MapGet("/{id:int}/check", (int id, [AsParameters] SlotCheckQuery query, ResourceService service, CancellationToken ct) =>
            service.CheckAsync(id, query, ct));

        return app;
    }
}
