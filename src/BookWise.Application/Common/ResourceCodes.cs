using BookWise.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace BookWise.Application.Common;

internal static class ResourceCodes
{
    /// <summary>The codes of the given resources, by id, for showing alongside bookings.</summary>
    public static async Task<Dictionary<int, string>> ForAsync(IAppDbContext db, IEnumerable<int> resourceIds, CancellationToken cancellationToken)
    {
        var ids = resourceIds.Distinct().ToList();
        return await db.Resources.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.Code, cancellationToken);
    }
}
