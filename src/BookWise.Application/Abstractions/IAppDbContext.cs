using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;
using BookWise.Domain.Series;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<ResourceType> ResourceTypes { get; }

    DbSet<Resource> Resources { get; }

    DbSet<Booking> Bookings { get; }

    DbSet<BookingSeries> Series { get; }

    DbSet<ConflictRejection> ConflictRejections { get; }

    DbSet<AuditEntry> AuditEntries { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets every loaded and pending change, so that an operation can start again from the database.</summary>
    void DiscardChanges();
}
