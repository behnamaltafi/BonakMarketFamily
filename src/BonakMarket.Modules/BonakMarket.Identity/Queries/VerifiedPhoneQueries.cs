using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Identity.Domain;

namespace BonakMarket.Identity.Queries;

internal static class VerifiedPhoneQueries
{
    internal static Task<string> ReadAsync(SmartDbContext db, int customerId, CancellationToken ct = default)
        => db.Set<SmsLoginPhone>().AsNoTracking().Where(x => x.CustomerId == customerId)
            .Select(x => x.Phone).FirstOrDefaultAsync(ct);
}
