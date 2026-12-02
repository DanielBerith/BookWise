using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using BookWise.Domain.Resources;
using BookWise.Domain.Series;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookWise.Infrastructure.Persistence.Configurations;

internal sealed class ResourceTypeConfiguration : IEntityTypeConfiguration<ResourceType>
{
    public void Configure(EntityTypeBuilder<ResourceType> builder)
    {
        builder.ToTable("ResourceTypes");
        builder.Property(t => t.Code).HasMaxLength(ResourceType.CodeMaxLength).IsRequired();
        builder.Property(t => t.Name).HasMaxLength(ResourceType.NameMaxLength).IsRequired();
        builder.HasIndex(t => t.Code).IsUnique();
    }
}

internal sealed class ResourceConfiguration : IEntityTypeConfiguration<Resource>
{
    public void Configure(EntityTypeBuilder<Resource> builder)
    {
        builder.ToTable("Resources");
        builder.Property(r => r.Code).HasMaxLength(Resource.CodeMaxLength).IsRequired();
        builder.Property(r => r.Name).HasMaxLength(Resource.NameMaxLength).IsRequired();
        builder.Property(r => r.Location).HasMaxLength(Resource.LocationMaxLength);
        builder.Property(r => r.OpeningHours).HasJsonConversion().HasMaxLength(1000).IsRequired();
        builder.HasOne<ResourceType>().WithMany().HasForeignKey(r => r.ResourceTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.Code).IsUnique();
        builder.HasIndex(r => new { r.ResourceTypeId, r.IsActive });
    }
}

internal sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> builder)
    {
        builder.ToTable("Bookings");
        builder.Property(b => b.Title).HasMaxLength(Booking.TitleMaxLength).IsRequired();
        builder.Property(b => b.Notes).HasMaxLength(Booking.NotesMaxLength);
        builder.Property(b => b.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(b => b.BookedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.Property(b => b.CancelledBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.Property(b => b.CancellationReason).HasMaxLength(Booking.ReasonMaxLength);
        builder.HasOne<Resource>().WithMany().HasForeignKey(b => b.ResourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BookingSeries>("Series").WithMany().HasForeignKey(b => b.SeriesId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(b => new { b.ResourceId, b.Status, b.Start });
        builder.HasIndex(b => b.SeriesId);
        builder.HasIndex(b => b.Start);
    }
}

internal sealed class BookingSeriesConfiguration : IEntityTypeConfiguration<BookingSeries>
{
    public void Configure(EntityTypeBuilder<BookingSeries> builder)
    {
        builder.ToTable("BookingSeries");
        builder.Property(s => s.Title).HasMaxLength(Booking.TitleMaxLength).IsRequired();
        builder.Property(s => s.Notes).HasMaxLength(Booking.NotesMaxLength);
        builder.Property(s => s.Frequency).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Days).HasJsonConversion().HasMaxLength(200).IsRequired();
        builder.Property(s => s.Occurrences).HasJsonConversion().IsRequired();
        builder.Property(s => s.BookedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.Property(s => s.CancelledBy).HasMaxLength(AuditEntry.ActorMaxLength);
        builder.Property(s => s.CancellationReason).HasMaxLength(Booking.ReasonMaxLength);
        builder.HasOne<Resource>().WithMany().HasForeignKey(s => s.ResourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(s => new { s.ResourceId, s.Status });
    }
}

internal sealed class ConflictRejectionConfiguration : IEntityTypeConfiguration<ConflictRejection>
{
    public void Configure(EntityTypeBuilder<ConflictRejection> builder)
    {
        builder.ToTable("ConflictRejections");
        builder.Property(r => r.Title).HasMaxLength(Booking.TitleMaxLength).IsRequired();
        builder.Property(r => r.RequestedBy).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.Property(r => r.ConflictingBookingIds).HasJsonConversion().HasMaxLength(1000).IsRequired();
        builder.Property(r => r.Message).HasMaxLength(ConflictRejection.MessageMaxLength).IsRequired();
        builder.HasOne<Resource>().WithMany().HasForeignKey(r => r.ResourceId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BookingSeries>("Series").WithMany().HasForeignKey(r => r.SeriesId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => new { r.ResourceId, r.Start });
        builder.HasIndex(r => r.SeriesId);
    }
}

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(a => a.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsRequired();
        builder.Property(a => a.EntityId).HasMaxLength(50).IsRequired();
        builder.Property(a => a.Action).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Summary).HasMaxLength(AuditEntry.SummaryMaxLength).IsRequired();
        builder.Property(a => a.Changes).IsRequired();
        builder.Property(a => a.Actor).HasMaxLength(AuditEntry.ActorMaxLength).IsRequired();
        builder.HasIndex(a => new { a.EntityType, a.EntityId });
        builder.HasIndex(a => a.OccurredAt);
    }
}
