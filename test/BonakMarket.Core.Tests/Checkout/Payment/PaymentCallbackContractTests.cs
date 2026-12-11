using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using NUnit.Framework;
using BonakMarket.PaymentGateway.Controllers;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.Core.Tests.Checkout.Payment;

[TestFixture]
public sealed class PaymentCallbackContractTests
{
    [TestCase("PardakhtNovin", "POST", "pardakhtnovin")]
    [TestCase("Zarinpal", "GET", "zarinpal")]
    [TestCase("Behpardakht", "POST", "behpardakht")]
    public void Callback_routes_are_anonymous_bounded_and_not_customer_API(string action, string verb, string segment)
    {
        var type = typeof(PaymentCallbackController);
        Assert.That(type.IsDefined(typeof(AllowAnonymousAttribute), true), Is.True);
        Assert.That(type.IsDefined(typeof(IgnoreAntiforgeryTokenAttribute), true), Is.True);
        Assert.That(type.IsDefined(typeof(RequestSizeLimitAttribute), true), Is.True);
        Assert.That(type.IsDefined(typeof(RequestFormLimitsAttribute), true), Is.True);
        Assert.That(type.GetCustomAttribute<ApiExplorerSettingsAttribute>()?.IgnoreApi, Is.True);
        Assert.That(type.GetCustomAttribute<ResponseCacheAttribute>()?.NoStore, Is.True);
        var route = type.GetMethod(action).GetCustomAttributes().OfType<HttpMethodAttribute>().Single();
        Assert.That(route.HttpMethods.Single(), Is.EqualTo(verb));
        Assert.That(route.Template, Is.EqualTo("payments/callback/" + segment + "/{paymentId:guid}"));
    }

    [Test]
    public async Task Malformed_callbacks_do_not_resolve_any_payment_service()
    {
        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        var controller = new PaymentCallbackController(null, null)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
        var id = Guid.Empty;
        foreach (var response in new[]
        {
            await controller.PardakhtNovin(id, CancellationToken.None),
            await controller.Zarinpal(id, CancellationToken.None),
            await controller.Behpardakht(id, CancellationToken.None)
        })
        {
            Assert.That(response, Is.TypeOf<BadRequestResult>());
        }
        Assert.That(http.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
        Assert.That(http.Response.Headers["Referrer-Policy"].ToString(), Is.EqualTo("no-referrer"));
        http.Request.Scheme = "http";
        Assert.That(await controller.Zarinpal(id, CancellationToken.None), Is.TypeOf<BadRequestResult>());
    }

    [Test]
    public async Task Global_switch_blocks_new_starts_and_unknown_callback_providers_do_not_create_a_scope()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["StorefrontApi:EnableOnlineCheckout"] = "false"
        }).Build();

        var service = new StorefrontPaymentEndpoints(null, configuration);
        Assert.That(service.CanStart, Is.False);
        var enabled = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["StorefrontApi:EnableOnlineCheckout"] = "true"
        }).Build();
        Assert.That(new StorefrontPaymentEndpoints(null, enabled).CanStart, Is.True);
        Assert.That((await service.StartAsync(1, 1, 1, Guid.NewGuid(), CancellationToken.None)).Outcome,
            Is.EqualTo(OnlinePaymentStartOutcome.ProviderDisabled));
        Assert.That(await service.ObserveAsync("Payments.Unknown", Guid.NewGuid(),
            new Uri("https://store.example.test/"), Array.Empty<KeyValuePair<string, StringValues>>(), CancellationToken.None),
            Is.EqualTo(OnlinePaymentCallbackOutcome.NotReady));
    }

    [TestCase(OnlineCheckoutPolicy.PardakhtNovin, "pardakhtnovin")]
    [TestCase(OnlineCheckoutPolicy.Zarinpal, "zarinpal")]
    [TestCase(OnlineCheckoutPolicy.Behpardakht, "behpardakht")]
    public void Callback_origin_requires_exact_store_host_port_path_base_and_payment_id(string provider, string segment)
    {
        var origin = new Uri("https://store.example.test:8443/shop/");
        var id = Guid.NewGuid();
        var expected = new Uri(origin, "payments/callback/" + segment + "/" + id.ToString("D"));
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, id, provider, expected), Is.True);
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, id, provider,
            new Uri(expected.AbsoluteUri.Replace("store.example.test", "attacker.example.test"))), Is.False);
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, id, provider,
            new Uri(expected.AbsoluteUri.Replace(":8443", ""))), Is.False);
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, id, provider,
            new Uri(expected.AbsoluteUri.Replace("/shop/", "/"))), Is.False);
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, Guid.NewGuid(), provider, expected), Is.False);
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, id, provider, new Uri(expected.AbsoluteUri + "?secret=1")), Is.False);
        Assert.That(OnlinePaymentCallbackOrigin.Matches(origin, id, provider,
            new Uri(expected.AbsoluteUri.Replace("https://", "http://"))), Is.False);
        Assert.That(new Uri(expected, "../../result").AbsoluteUri, Is.EqualTo("https://store.example.test:8443/shop/payments/result"));
    }
}
