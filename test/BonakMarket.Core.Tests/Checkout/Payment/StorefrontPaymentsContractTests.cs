using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Controllers;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;
using BonakMarket.StorefrontApi.Swagger;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public class StorefrontPaymentsContractTests
{
    [Test]
    public void Payment_routes_reuse_storefront_auth_and_swagger_metadata()
    {
        var type = typeof(StorefrontPaymentsController);
        Assert.That(typeof(StorefrontController).IsAssignableFrom(type), Is.True);
        Assert.That(type.GetCustomAttributes<StorefrontPermissionAttribute>()
            .Select(x => x.Permission), Does.Contain(StorefrontPermissions.Orders));
        Assert.That(type.GetCustomAttribute<ApiExplorerSettingsAttribute>(true)?.GroupName, Is.EqualTo("storefront"));
        foreach (var method in new[] { type.GetMethod("List"), type.GetMethod("Get"), type.GetMethod("Start") })
        {
            Assert.That(method, Is.Not.Null);
            Assert.That(method.IsDefined(typeof(PublicCatalogAttribute), true), Is.False);
            var route = method.GetCustomAttributes().OfType<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Single();
            Assert.That(StorefrontSwaggerConfiguration.IsStorefrontPath(route.Template), Is.True);
        }

        var start = type.GetMethod("Start");
        Assert.That(start.GetCustomAttributes<StorefrontPermissionAttribute>().Select(x => x.Permission),
            Does.Contain(StorefrontPermissions.Checkout));
        Assert.That(start.GetParameters().Single(x => x.Name == "key").GetCustomAttribute<FromHeaderAttribute>().Name,
            Is.EqualTo("Idempotency-Key"));
        Assert.That(start.GetParameters().Any(x => x.IsDefined(typeof(FromBodyAttribute))), Is.False);
    }

    [Test]
    public void Response_contract_excludes_bank_credentials_and_internal_identifiers()
    {
        var payment = new StorefrontPaymentDto(Guid.NewGuid(), 42, "Payments.PardakhtNovin", 1000, "IRR",
            "unknown", "not_applied", new OrderStatusDto(10, "pending", "Pending"), false, true,
            DateTime.UtcNow, DateTime.UtcNow, null);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payment, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.That(doc.RootElement.EnumerateObject().Select(x => x.Name), Is.EquivalentTo(new[]
        {
            "paymentId", "orderId", "provider", "amount", "currencyCode", "status", "applicationStatus",
            "orderPaymentStatus", "isOrderPaid", "requiresReconciliation", "createdOnUtc", "updatedOnUtc", "redirectUrl", "nextAction"
        }));
    }

    [Test]
    public void Storefront_payment_endpoints_are_registered_but_all_bank_releases_remain_closed()
    {
        var services = new ServiceCollection();
        new BonakMarket.PaymentGateway.Startup().ConfigureServices(services, null);
        Assert.That(services.Single(x => x.ServiceType == typeof(StorefrontPaymentQueries)).Lifetime,
            Is.EqualTo(ServiceLifetime.Scoped));
        Assert.That(services.Single(x => x.ServiceType == typeof(StorefrontPaymentEndpoints)).Lifetime,
            Is.EqualTo(ServiceLifetime.Scoped));
        Assert.That(services.Single(x => x.ServiceType == typeof(OnlinePaymentEndpointWorker)).Lifetime,
            Is.EqualTo(ServiceLifetime.Scoped));
        Assert.That(services.Any(x => x.ServiceType == typeof(OnlinePaymentSettlementService)), Is.False);
        Assert.That(OnlineCheckoutPolicy.AnyReleased, Is.False);
    }
}
