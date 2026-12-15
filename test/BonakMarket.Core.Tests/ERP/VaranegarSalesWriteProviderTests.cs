using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using BonakMarket.ERP.Authentication;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public class VaranegarSalesWriteProviderTests
{
    private static ErpConnection Connection(bool enabled = true) => new()
    {
        BaseUrl = "https://erp.example.test/thirdparty/",
        Enabled = true,
        AuthenticationType = "None",
        ProviderSettingsJson = ErpSettingsJson.Write(new VaranegarSettings { EnableOrderWrites = enabled, SalesCurrencyCode = "IRR" })
    };

    private static ErpOrderRequest Order() => new(Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
        "BM-100", new DateOnly(2024, 3, 20), 123, new[] { new ErpOrderLine(55, 2.5m) });

    private static VaranegarSalesWriteProvider Provider(ErpTestHttpHandler handler)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["BonakMarket:ERP:AllowedAuthorities:0"] = "erp.example.test"
        }).Build();
        var endpoints = new ErpEndpointPolicy(configuration);
        var transport = new ErpHttpTransport(new ErpTestHttpFactory(handler), endpoints);
        var http = new ErpHttpClient(transport, endpoints, new ErpAuthenticationResolver(new IErpAuthenticator[] { new NoAuthentication() }));
        return new VaranegarSalesWriteProvider(http, endpoints);
    }

    private static HttpResponseMessage Reply(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    [Test]
    public void Disabled_order_write_never_calls_http()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("[]"));
        Assert.That(Assert.Throws<ErpIntegrationException>(() => Provider(handler).PrepareOrder(Connection(false), Order(), false)).Code,
            Is.EqualTo("sales_writes_disabled"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Order_uses_stable_reference_and_persian_date()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            [{"MessageType":0,"ExtraInfo1":"20","ExtraInfo2":"21","ExtraInfo3":"Order"}]
            """));
        var result = await Provider(handler).PrepareOrder(Connection(), Order(), false)(CancellationToken.None);
        Assert.That(result.ReportedSuccess, Is.True);
        Assert.That(result.Documents[0].Id, Is.EqualTo(21));
        Assert.That(handler.Requests[0].Query, Is.EqualTo("?ActionType=1"));
        using var body = JsonDocument.Parse(handler.Bodies[0]);
        var item = body.RootElement[0];
        Assert.That(item.GetProperty("ReferenceKey").GetGuid(), Is.EqualTo(Order().ReferenceKey));
        Assert.That(item.GetProperty("OrderDate").GetString(), Is.EqualTo("1403/01/01"));
        Assert.That(item.GetProperty("Quantity").GetDecimal(), Is.EqualTo(2.5m));
        Assert.That(item.TryGetProperty("UnitPrice", out _), Is.False);
    }

    [Test]
    public async Task Warning_is_not_success()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            [{"MessageType":-1,"ExtraInfo1":"20","ExtraInfo2":"21","ExtraInfo3":"Order"}]
            """));
        var result = await Provider(handler).PrepareOrder(Connection(), Order(), false)(CancellationToken.None);
        Assert.That(result.ReportedSuccess, Is.False);
        Assert.That(result.Documents, Is.Empty);
    }

    [TestCase("[]")]
    [TestCase("[{\"MessageType\":0,\"ExtraInfo1\":\"20\",\"ExtraInfo2\":\"0\",\"ExtraInfo3\":\"Order\"}]")]
    [TestCase("[{\"MessageType\":0,\"ResultCode\":1,\"ExtraInfo1\":\"20\",\"ExtraInfo2\":\"21\",\"ExtraInfo3\":\"Order\"}]")]
    [TestCase("[{\"MessageType\":0,\"ExtraInfo1\":\"20\",\"ExtraInfo2\":\"21\",\"ExtraInfo3\":\"Order\"},{\"MessageType\":0}]")]
    public async Task Incomplete_or_failed_write_response_requires_review_without_replay(string json)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(json));
        var result = await Provider(handler).PrepareOrder(Connection(), Order(), false)(CancellationToken.None);
        Assert.That(result.ReportedSuccess, Is.False);
        Assert.That(result.Documents, Is.Empty);
        Assert.That(result.ErrorCode, Is.EqualTo("sales_response_requires_review"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [TestCase("null")]
    [TestCase("[null]")]
    [TestCase("{\"value\":42}")]
    public void Invalid_sales_response_preserves_error_without_replay(string json)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(json));
        var submit = Provider(handler).PrepareOrder(Connection(), Order(), false);
        var ex = Assert.ThrowsAsync<ErpIntegrationException>(async () => await submit(CancellationToken.None));
        Assert.That(ex.Code, Is.EqualTo("invalid_sales_response"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void Failed_post_is_never_replayed()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("{}", HttpStatusCode.Unauthorized));
        var submit = Provider(handler).PrepareOrder(Connection(), Order(), false);
        var ex = Assert.ThrowsAsync<ErpIntegrationException>(async () => await submit(CancellationToken.None));
        Assert.That(ex.Code, Is.EqualTo("erp_write_outcome_unknown"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void Cancellation_requires_exactly_one_reference()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("[]"));
        Assert.That(Assert.Throws<ErpIntegrationException>(() => Provider(handler).PrepareCancel(Connection(), 21, Guid.NewGuid())).Code,
            Is.EqualTo("invalid_order_cancel_reference"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public void Invoice_rejects_missing_price_and_currency()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("[]"));
        Assert.That(Assert.Throws<ErpIntegrationException>(() => Provider(handler).PrepareOrder(Connection(), Order(), true)).Code,
            Is.EqualTo("sales_currency_unverified"));
        Assert.That(handler.Requests, Is.Empty);
    }
}
