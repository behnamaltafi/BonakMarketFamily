using Autofac;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Caching;
using BonakMarket.Core;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Common.Configuration;
using BonakMarket.Core.Configuration;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Stores;
using BonakMarket.Data.Caching;
using BonakMarket.Engine;

namespace BonakMarket.Messaging.Services;

// Native ambient resolution is necessary for EntityWithAttributes and SmartDbContext.QuerySettings.
// Restore it after each sequential evaluation; never reuse an evaluator scope for a second item.
/// <summary>Isolates one native commerce evaluation from the scheduler request scope.</summary>
public sealed class ShoppingListEvaluationScope(ILifetimeScopeAccessor accessor)
{
    internal async Task<T> RunAsync<T>(int customerId, int storeId,
        Func<ILifetimeScope, SmartDbContext, Customer, Task<T>> evaluate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var previous = accessor.LifetimeScope;
        var work = new ShoppingListWorkContext();
        var scope = accessor.CreateLifetimeScope(builder =>
        {
            builder.RegisterInstance(work).As<IWorkContext>();
            builder.RegisterType<ShoppingListHttpContextAccessor>().As<IHttpContextAccessor>().InstancePerLifetimeScope();
            builder.RegisterType<RequestCache>().As<IRequestCache>().InstancePerLifetimeScope();
            builder.RegisterType<SettingFactory>().AsSelf().InstancePerLifetimeScope();
            builder.RegisterType<ShoppingListReadOnlySettings>().As<ISettingFactory>().InstancePerLifetimeScope();
            builder.RegisterInstance(DbQuerySettings.Default).AsSelf();
        });

        try
        {
            accessor.LifetimeScope = scope;
            var db = scope.Resolve<SmartDbContext>();
            // No writes from native services are allowed during evaluation.
            db.SavingChanges += (_, _) => throw new InvalidOperationException("Saved-list evaluation cannot save changes.");
            var store = await db.Stores.AsTracking().AsNoCaching().SingleOrDefaultAsync(x => x.Id == storeId, ct);
            if (store == null)
                return default;

            scope.Resolve<IStoreContext>().CurrentStore = store;
            var customer = await StockNotificationEligibility.EligibleCustomers(db).AsTracking().AsNoCaching()
                .IncludeCustomerRoles().SingleOrDefaultAsync(x => x.Id == customerId, ct);
            if (customer == null)
                return default;

            work.SetIdentity(customer, storeId);
            var currencySettings = scope.Resolve<CurrencySettings>();
            // CurrencyService otherwise repairs missing configuration via SaveSettingsAsync.
            var currencies = await db.Currencies.AsNoTracking().AsNoCaching()
                .Where(x => x.Id == currencySettings.PrimaryCurrencyId || x.Id == currencySettings.PrimaryExchangeCurrencyId)
                .ToListAsync(ct);
            var primary = currencies.SingleOrDefault(x => x.Id == currencySettings.PrimaryCurrencyId && x.Rate > 0);
            if (primary == null || !currencies.Any(x => x.Id == currencySettings.PrimaryExchangeCurrencyId && x.Rate > 0))
                throw new InvalidOperationException("Primary currency configuration is incomplete.");

            // Resolve language natively without DefaultWorkContextSource's preference-saving wrapper.
            var language = await scope.Resolve<ILanguageResolver>().ResolveLanguageAsync(customer, null);
            work.SetCurrencyAndLanguage(primary, language);
            work.SetTax(await scope.Resolve<IWorkContextSource>().ResolveTaxDisplayTypeAsync(customer, storeId));
            var result = await evaluate(scope, db, customer);
            if (db.ChangeTracker.HasChanges())
                throw new InvalidOperationException("Saved-list evaluation modified tracked state.");
            return result;
        }
        finally
        {
            try
            {
                await scope.DisposeAsync();
            }
            finally
            {
                accessor.LifetimeScope = previous;
            }
        }
    }
}
