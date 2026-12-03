using BonakMarket.Data.Hooks;

namespace BonakMarket.Core.Catalog;

internal static class CatalogNameNormalization
{
    internal static void Apply(IHookedEntity entry, string propertyName)
    {
        if (entry.InitialState != BonakMarket.Data.EntityState.Added && !entry.IsPropertyModified(propertyName))
        {
            return;
        }

        var property = entry.Entry.Property(propertyName);
        if (property.CurrentValue is string value)
        {
            var normalized = value.NormalizePersianText();
            if (!string.Equals(value, normalized, StringComparison.Ordinal))
            {
                property.CurrentValue = normalized;
            }
        }
    }
}
