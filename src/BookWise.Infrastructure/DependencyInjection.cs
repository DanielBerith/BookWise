using BookWise.Application.Abstractions;
using BookWise.Infrastructure.Events;
using BookWise.Infrastructure.Persistence;
using BookWise.Infrastructure.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BookWise.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "BookWise";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.SectionName));
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddScoped<ICurrentUser, SystemUser>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<DataSeeder>();
        return services;
    }
}
