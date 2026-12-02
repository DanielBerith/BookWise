using BookWise.Application.Audit;
using BookWise.Application.Availability;
using BookWise.Application.Bookings;
using BookWise.Application.Conflicts;
using BookWise.Application.Resources;
using BookWise.Application.ResourceTypes;
using BookWise.Application.Series;
using Microsoft.Extensions.DependencyInjection;

namespace BookWise.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ResourceTypeService>();
        services.AddScoped<ResourceService>();
        services.AddScoped<BookingService>();
        services.AddScoped<SeriesService>();
        services.AddScoped<ConflictService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<AuditService>();
        return services;
    }
}
