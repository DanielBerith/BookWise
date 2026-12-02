using BookWise.Application.Abstractions;
using BookWise.Application.Common;
using BookWise.Domain.Auditing;
using BookWise.Domain.Bookings;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Conflicts;

public sealed record ConflictRejectionDto(
    int Id,
    int ResourceId,
    string ResourceCode,
    int? SeriesId,
    DateOnly Date,
    DateTime Start,
    DateTime End,
    string Title,
    string RequestedBy,
    IReadOnlyList<int> ConflictingBookingIds,
    string Message,
    DateTimeOffset RejectedAt)
{
    public static ConflictRejectionDto From(ConflictRejection rejection, string resourceCode) => new(
        rejection.Id,
        rejection.ResourceId,
        resourceCode,
        rejection.SeriesId,
        rejection.Date,
        rejection.Start,
        rejection.End,
        rejection.Title,
        rejection.RequestedBy,
        rejection.ConflictingBookingIds,
        rejection.Message,
        rejection.RejectedAt);
}

public sealed record ConflictQuery(
    int? ResourceId = null,
    int? SeriesId = null,
    string? RequestedBy = null,
    DateOnly? From = null,
    DateOnly? To = null,
    int? Page = null,
    int? PageSize = null) : IPagedQuery;

/// <summary>The booking requests turned down because they clashed with other bookings.</summary>
public sealed class ConflictService(IAppDbContext db)
{
    public static ValidationResult Validate(ConflictQuery query) => new ValidationBuilder()
        .Id(query.ResourceId, "resourceId", required: false)
        .Id(query.SeriesId, "seriesId", required: false)
        .Optional(query.RequestedBy, "requestedBy", AuditEntry.ActorMaxLength)
        .Date(query.From, "from")
        .Date(query.To, "to")
        .DateRange(query.From, query.To, "to", "from")
        .Paging(query)
        .Build();

    public async Task<PagedResult<ConflictRejectionDto>> ListAsync(ConflictQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var rejections = db.ConflictRejections.AsNoTracking();
        if (query.ResourceId is { } resourceId)
        {
            rejections = rejections.Where(r => r.ResourceId == resourceId);
        }

        if (query.SeriesId is { } seriesId)
        {
            rejections = rejections.Where(r => r.SeriesId == seriesId);
        }

        if (!string.IsNullOrWhiteSpace(query.RequestedBy))
        {
            var requestedBy = SearchPattern.Exact(query.RequestedBy);
            rejections = rejections.Where(r => EF.Functions.Like(r.RequestedBy, requestedBy, SearchPattern.EscapeCharacter));
        }

        if (query.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            rejections = rejections.Where(r => r.Start >= start);
        }

        if (query.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
            rejections = rejections.Where(r => r.Start < end);
        }

        var page = await rejections.OrderByDescending(r => r.Id).ToPagedResultAsync(query, cancellationToken);
        var codes = await ResourceCodes.ForAsync(db, page.Items.Select(r => r.ResourceId), cancellationToken);
        return new PagedResult<ConflictRejectionDto>(
            page.Items.Select(r => ConflictRejectionDto.From(r, codes[r.ResourceId])).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<ConflictRejectionDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var rejection = await db.ConflictRejections.AsNoTracking().FindRequiredAsync(id, ConflictRejection.EntityName, cancellationToken);
        var codes = await ResourceCodes.ForAsync(db, [rejection.ResourceId], cancellationToken);
        return ConflictRejectionDto.From(rejection, codes[rejection.ResourceId]);
    }
}
