using BookWise.Application.Abstractions;
using BookWise.Application.Common;
using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using BookWise.Domain.Common;
using BookWise.Domain.Resources;
using BookWise.Domain.Series;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BookWise.Infrastructure.Persistence;

public sealed class AppDbContext : DbContext, IAppDbContext
{
    private const int SqliteUniqueConstraintFailed = 2067;

    private readonly TimeProvider _timeProvider;
    private readonly ICurrentUser _currentUser;
    private readonly IDomainEventDispatcher _dispatcher;

    public AppDbContext(
        DbContextOptions<AppDbContext> options,
        TimeProvider timeProvider,
        ICurrentUser currentUser,
        IDomainEventDispatcher dispatcher)
        : base(options)
    {
        _timeProvider = timeProvider;
        _currentUser = currentUser;
        _dispatcher = dispatcher;
    }

    public DbSet<ResourceType> ResourceTypes => Set<ResourceType>();

    public DbSet<Resource> Resources => Set<Resource>();

    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<BookingSeries> Series => Set<BookingSeries>();

    public DbSet<ConflictRejection> ConflictRejections => Set<ConflictRejection>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    /// <summary>
    /// Saves the changes, writes an audit entry for every inserted, updated or deleted entity in the
    /// same transaction, and then dispatches the domain events raised by the saved aggregates.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ChangeTracker.DetectChanges();
        IncrementVersions();
        var pendingAudit = AuditTrail.Capture(ChangeTracker, _currentUser.Name, _timeProvider.GetUtcNow());
        var raisingEvents = ChangeTracker.Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(a => a.HasDomainEvents)
            .ToList();

        int written;
        var succeeded = false;
        var transaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            written = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pendingAudit.Count > 0)
            {
                AuditEntries.AddRange(pendingAudit.Select(p => p.ToAuditEntry()));
                await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            succeeded = true;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(exception);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteUniqueConstraintFailed })
        {
            throw new ConflictException("A record with the same unique value already exists.", exception);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            if (!succeeded)
            {
                raisingEvents.ForEach(a => a.ClearDomainEvents());
            }
        }

        // Events are built after the commit, so new aggregates carry the ids the database gave them.
        var domainEvents = raisingEvents.SelectMany(a => a.DequeueDomainEvents()).ToList();
        await _dispatcher.DispatchAsync(domainEvents, cancellationToken);
        return written;
    }

    public void DiscardChanges() => ChangeTracker.Clear();

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new NotSupportedException("Use SaveChangesAsync so that audit entries and domain events are handled.");

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // SQLite cannot compare or order DateTimeOffset values; storing them as ticks keeps both working.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        var aggregateTypes = modelBuilder.Model.GetEntityTypes()
            .Where(t => typeof(AggregateRoot).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType)
            .ToList();
        foreach (var type in aggregateTypes)
        {
            modelBuilder.Entity(type).Property(nameof(AggregateRoot.Version)).IsConcurrencyToken();
        }
    }

    /// <summary>Bumps the version of every changed aggregate, so that two requests changing it at once cannot both succeed.</summary>
    private void IncrementVersions()
    {
        foreach (var entry in ChangeTracker.Entries<AggregateRoot>().Where(e => e.State == EntityState.Modified))
        {
            var version = entry.Property(a => a.Version);
            version.CurrentValue = version.OriginalValue + 1;
        }
    }
}
