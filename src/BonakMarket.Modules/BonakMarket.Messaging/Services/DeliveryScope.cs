using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;

namespace BonakMarket.Messaging.Services;

internal static class DeliveryScope
{
    // Delivery owns its transaction and must never commit a caller's business data.
    internal static void EnsureClean(SmartDbContext db)
    {
        if (db.Database.ProviderName != "Microsoft.EntityFrameworkCore.SqlServer" || db.Database.CurrentTransaction != null ||
            System.Transactions.Transaction.Current != null || db.ChangeTracker.Entries().Any())
        {
            throw new InvalidOperationException("Delivery requires a fresh SQL Server context and its own transaction.");
        }
    }

    internal static async Task SaveStagedAsync(SmartDbContext db, int expected, CancellationToken cancellationToken)
    {
        if (expected > 0 && await db.SaveChangesAsync(cancellationToken) != expected)
        {
            throw new InvalidOperationException("The expected inbox rows were not saved.");
        }
    }
}
