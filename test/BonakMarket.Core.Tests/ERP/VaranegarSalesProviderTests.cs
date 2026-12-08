using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using BonakMarket.ERP.Authentication;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public class VaranegarSalesProviderTests
{
    private static ErpConnection Connection() => new()
    {
        BaseUrl = "https://erp.example.test/thirdparty/",
        Enabled = true,
        AuthenticationType = "None"
    };

    private static VaranegarSalesProvider Provider(ErpTestHttpHandler handler)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        {
            ["BonakMarket:ERP:AllowedAuthorities:0"] = "erp.example.test"
        }).Build();
        var endpoints = new ErpEndpointPolicy(configuration);
        var transport = new ErpHttpTransport(new ErpTestHttpFactory(handler), endpoints);
        var http = new ErpHttpClient(transport, endpoints, new ErpAuthenticationResolver(new IErpAuthenticator[] { new NoAuthentication() }));
        return new VaranegarSalesProvider(new VaranegarODataClient(http, endpoints));
    }

    private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    [Test]
    public async Task Find_order_preserves_item_and_document_identity()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"OrderItemId":10,"OrderId":21,"CustRef":30,"GoodsRef":40,"OrderTotalQty":2.5,"PayableAmount":150}]}
            """));
        var result = await Provider(handler).GetOrdersAsync(Connection(), 0, 10, 21, CancellationToken.None);
        Assert.That(result.Items[0].ItemId, Is.EqualTo(10));
        Assert.That(result.Items[0].OrderId, Is.EqualTo(21));
        Assert.That(result.Items[0].Quantity, Is.EqualTo(2.5m));
        Assert.That(Uri.UnescapeDataString(handler.Requests[0].Query), Does.Contain("$filter=OrderId eq 21"));
        Assert.That(handler.Requests[0].AbsolutePath, Does.EndWith("/odata/ThirdPartyOrderItemFullOData"));
    }

    [Test]
    public void Mismatched_order_filter_fails_closed()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"OrderItemId":10,"OrderId":22}]}
            """));
        var ex = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetOrdersAsync(Connection(), 0, 10, 21, CancellationToken.None));
        Assert.That(ex.Code, Is.EqualTo("sales_filter_mismatch"));
    }

    [Test]
    public void Next_link_cannot_switch_sales_entity()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[],"@odata.nextLink":"/thirdparty/odata/ThirdPartyCustomerListOData"}
            """));
        var ex = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetOrdersAsync(Connection(), 0, 10, null, CancellationToken.None));
        Assert.That(ex.Code, Is.EqualTo("unexpected_destination"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Invoice_filter_uses_order_reference()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("""
            {"value":[{"Id":5,"SaleNo":12,"OrderRef":21,"SaleTotalAmount":125}]}
            """));
        var result = await Provider(handler).GetInvoicesAsync(Connection(), 0, 10, 21, CancellationToken.None);
        Assert.That(result.Items[0].Id, Is.EqualTo(5));
        Assert.That(result.Items[0].PayableAmount, Is.EqualTo(125m));
        Assert.That(Uri.UnescapeDataString(handler.Requests[0].Query), Does.Contain("$filter=OrderRef eq 21"));
    }
}
