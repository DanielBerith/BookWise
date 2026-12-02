using BookWise.Application.Abstractions;
using BookWise.Application.Common;
using BookWise.Domain.Resources;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.ResourceTypes;

public sealed record ResourceTypeDto(int Id, string Code, string Name, int ResourceCount, DateTimeOffset CreatedAt);

public sealed record CreateResourceTypeRequest(string? Code, string? Name);

public sealed record RenameResourceTypeRequest(string? Name);

public sealed record ResourceTypeQuery(string? Search = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class ResourceTypeService(IAppDbContext db, TimeProvider timeProvider)
{
    public static ValidationResult Validate(CreateResourceTypeRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", ResourceType.CodeMaxLength)
        .Required(request.Name, "name", ResourceType.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameResourceTypeRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", ResourceType.NameMaxLength)
        .Build();

    public static ValidationResult Validate(ResourceTypeQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<ResourceTypeDto>> ListAsync(ResourceTypeQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var types = db.ResourceTypes.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            types = types.Where(t =>
                EF.Functions.Like(t.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(t.Name, pattern, SearchPattern.EscapeCharacter));
        }

        var page = await types.OrderBy(t => t.Code).ToPagedResultAsync(query, cancellationToken);
        var counts = await CountResourcesAsync(page.Items.Select(t => t.Id).ToList(), cancellationToken);
        return new PagedResult<ResourceTypeDto>(
            page.Items.Select(t => ToDto(t, counts.GetValueOrDefault(t.Id))).ToList(),
            page.Page,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<ResourceTypeDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var type = await db.ResourceTypes.AsNoTracking().FindRequiredAsync(id, ResourceType.EntityName, cancellationToken);
        return ToDto(type, await db.Resources.CountAsync(r => r.ResourceTypeId == id, cancellationToken));
    }

    public async Task<ResourceTypeDto> CreateAsync(CreateResourceTypeRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var type = new ResourceType(request.Code!, request.Name!, timeProvider.GetUtcNow());
        if (await db.ResourceTypes.AnyAsync(t => t.Code == type.Code, cancellationToken))
        {
            throw new ConflictException($"Resource type code {type.Code} is already in use.");
        }

        db.ResourceTypes.Add(type);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(type, 0);
    }

    public async Task<ResourceTypeDto> RenameAsync(int id, RenameResourceTypeRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var type = await db.ResourceTypes.FindRequiredAsync(id, ResourceType.EntityName, cancellationToken);
        type.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(type, await db.Resources.CountAsync(r => r.ResourceTypeId == id, cancellationToken));
    }

    private async Task<Dictionary<int, int>> CountResourcesAsync(IReadOnlyList<int> typeIds, CancellationToken cancellationToken) =>
        await db.Resources.AsNoTracking()
            .Where(r => typeIds.Contains(r.ResourceTypeId))
            .GroupBy(r => r.ResourceTypeId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);

    private static ResourceTypeDto ToDto(ResourceType type, int resourceCount) =>
        new(type.Id, type.Code, type.Name, resourceCount, type.CreatedAt);
}
