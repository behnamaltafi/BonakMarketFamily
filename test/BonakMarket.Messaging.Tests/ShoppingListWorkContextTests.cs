using System;
using System.Threading.Tasks;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Tax;
using BonakMarket.Core.Common;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;
using BonakMarket.Messaging.Services;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class ShoppingListWorkContextTests
{
    [Test]
    public async Task Fixed_context_rejects_mutation_and_cross_customer_or_store_resolution()
    {
        var context = new ShoppingListWorkContext();
        Assert.That(context.IsInitialized, Is.False);
        Assert.Throws<InvalidOperationException>(() => _ = context.CurrentCustomer);

        var customer = new Customer { Id = 7 };
        var currency = new Currency { Id = 2, CurrencyCode = "IRR" };
        var language = new Language { Id = 3 };
        context.SetIdentity(customer, 11);
        context.SetCurrencyAndLanguage(currency, language);
        context.SetTax(TaxDisplayType.IncludingTax);
        await context.InitializeAsync();

        Assert.That(context.CurrentCustomer, Is.SameAs(customer));
        Assert.That(context.WorkingCurrency, Is.SameAs(currency));
        Assert.That(context.WorkingLanguage, Is.SameAs(language));
        Assert.That(await context.GetTaxDisplayTypeAsync(customer, 11), Is.EqualTo(TaxDisplayType.IncludingTax));
        Assert.Throws<InvalidOperationException>(() => context.CurrentCustomer = new Customer { Id = 8 });
        Assert.Throws<InvalidOperationException>(() => context.WorkingCurrency = currency);
        Assert.Throws<InvalidOperationException>(() => context.WorkingLanguage = language);
        Assert.Throws<InvalidOperationException>(() => context.TaxDisplayType = TaxDisplayType.ExcludingTax);
        Assert.Throws<InvalidOperationException>(() => context.IsAdminArea = true);
        Assert.Throws<InvalidOperationException>(() => context.GetTaxDisplayTypeAsync(customer, 12));
        Assert.Throws<InvalidOperationException>(() => context.GetTaxDisplayTypeAsync(new Customer { Id = 8 }, 11));
    }

    [Test]
    public void Next_check_is_due_on_the_next_cron_boundary()
    {
        var now = new DateTime(2026, 12, 14, 23, 0, 25, DateTimeKind.Utc);
        Assert.That(ShoppingListNotificationBatchProcessor.NextDueUtc(now),
            Is.EqualTo(new DateTime(2026, 12, 14, 23, 30, 0, DateTimeKind.Utc)));
        Assert.That(ShoppingListNotificationBatchProcessor.NextDueUtc(now.AddMinutes(30)),
            Is.EqualTo(new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc)));
    }
}
