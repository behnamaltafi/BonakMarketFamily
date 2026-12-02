using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using BonakMarket.ERP.Authentication;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class VaranegarCustomerProviderTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string Empty = "{\"value\":[]}";
    private const string Customer = """
        {"CustId":125,"CustCode":"00125","FirstName":"Test","LastName":"Customer","Mobile":"09120000000","NationalCode":"0123456789","DCRef":2,"CustActRef":3,"CityRef":4,"BedCredit":100.5,"AsnCredit":200,"IsParent":1,"ParentCustomerId":8,"ModifiedDate":"1405/09/11"}
        """;
    private const string Success = """
        [{"MessageType":0,"ExtraInfo1":"00125","ExtraInfo2":125}]
        """;

    [Test]
    public async Task Maps_customer_identity_and_scope_without_losing_leading_zeroes()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Envelope(Customer)));
        var result = await Provider(handler).GetCustomersAsync(ErpCustomerTestData.Connection(), 20, 10, Ct);
        var row = result.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.ExternalId, Is.EqualTo("125"));
            Assert.That(row.Code, Is.EqualTo("00125"));
            Assert.That(row.NationalCode, Is.EqualTo(ErpCustomerTestData.NationalCode));
            Assert.That(row.DistributionId, Is.EqualTo("2"));
            Assert.That(row.ActivityId, Is.EqualTo("3"));
            Assert.That(row.CityId, Is.EqualTo("4"));
            Assert.That(row.DebtCredit, Is.EqualTo(100.5m));
            Assert.That(row.DocumentCredit, Is.EqualTo(200m));
            Assert.That(row.IsParent, Is.True);
            Assert.That(row.ParentCustomerId, Is.EqualTo("8"));
            Assert.That(row.SourceModifiedDate, Is.EqualTo("1405/09/11"));
            Assert.That(handler.Requests.Single().AbsolutePath, Does.EndWith("/odata/ThirdPartyCustomerListOData"));
            Assert.That(handler.Requests.Single().Query, Does.Contain("$orderby=CustId").And.Contain("$skip=20").And.Contain("$top=10"));
        });
    }

    [TestCase("09120000000")]
    [TestCase("+989120000000")]
    [TestCase("00989120000000")]
    [TestCase("9120000000")]
    [TestCase("۰۹۱۲-۰۰۰-۰۰۰۰")]
    public async Task Mobile_lookup_normalizes_input_and_bounds_result(string mobile)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Envelope(Customer)));
        var rows = await Provider(handler).FindCustomerByMobileAsync(ErpCustomerTestData.Connection(), mobile, Ct);
        var query = Uri.UnescapeDataString(handler.Requests.Single().Query);
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(query, Does.Contain("Mobile eq '09120000000'").And.Contain("Mobile eq '+989120000000'").And.Contain("$top=2"));
        });
    }

    [Test]
    public async Task National_code_lookup_keeps_string_and_id_lookup_uses_number()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Envelope(Customer)));
        var provider = Provider(handler);
        var c = ErpCustomerTestData.Connection();
        await provider.FindCustomerByNationalCodeAsync(c, "۰۱۲۳۴۵۶۷۸۹", Ct);
        await provider.FindCustomerByIdAsync(c, "125", Ct);
        Assert.Multiple(() =>
        {
            Assert.That(Uri.UnescapeDataString(handler.Requests[0].Query), Does.Contain("NationalCode eq '0123456789'"));
            Assert.That(Uri.UnescapeDataString(handler.Requests[1].Query), Does.Contain("CustId eq 125"));
        });
    }

    [TestCase("mobile", "09120000000' or true", "invalid_customer_mobile")]
    [TestCase("mobile", "123", "invalid_customer_mobile")]
    [TestCase("national", "123", "invalid_customer_national_code")]
    [TestCase("national", "0123456789'", "invalid_customer_national_code")]
    [TestCase("id", "125 or 1", "invalid_external_id")]
    [TestCase("id", "0", "invalid_external_id")]
    public void Invalid_lookup_never_reaches_network(string field, string input, string code)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Empty));
        var provider = Provider(handler);
        var c = ErpCustomerTestData.Connection();
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
        {
            _ = field switch
            {
                "mobile" => await provider.FindCustomerByMobileAsync(c, input, Ct),
                "national" => await provider.FindCustomerByNationalCodeAsync(c, input, Ct),
                _ => await provider.FindCustomerByIdAsync(c, input, Ct)
            };
        });
        Assert.That(error.Code, Is.EqualTo(code));
        Assert.That(handler.Requests, Is.Empty);
    }

    [TestCase("mobile", "09121111111")]
    [TestCase("national", "1111111111")]
    [TestCase("id", "126")]
    public void A_server_ignoring_the_filter_is_not_treated_as_not_found(string field, string input)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Envelope(Customer)));
        var provider = Provider(handler);
        var c = ErpCustomerTestData.Connection();
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () =>
        {
            _ = field switch
            {
                "mobile" => await provider.FindCustomerByMobileAsync(c, input, Ct),
                "national" => await provider.FindCustomerByNationalCodeAsync(c, input, Ct),
                _ => await provider.FindCustomerByIdAsync(c, input, Ct)
            };
        });
        Assert.That(error.Code, Is.EqualTo("customer_filter_mismatch"));
    }

    [Test]
    public async Task Two_matching_candidates_are_returned_without_selecting_one()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Envelope(Customer + "," + Customer.Replace("\"CustId\":125", "\"CustId\":126"))));
        var rows = await Provider(handler).FindCustomerByMobileAsync(ErpCustomerTestData.Connection(), ErpCustomerTestData.Mobile, Ct);
        Assert.That(rows.Select(x => x.ExternalId), Is.EqualTo(new[] { "125", "126" }));
    }

    [Test]
    public async Task Empty_lookup_is_not_equivalent_to_transport_failure()
    {
        using var empty = new ErpTestHttpHandler(_ => Reply(Empty));
        using var unavailable = new ErpTestHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var c = ErpCustomerTestData.Connection();
        Assert.That(await Provider(empty).FindCustomerByIdAsync(c, "125", Ct), Is.Empty);
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () => await Provider(unavailable).FindCustomerByIdAsync(c, "125", Ct));
        Assert.That(error.Code, Is.EqualTo("http_503"));
    }

    [TestCase("https://other.example.test/odata/ThirdPartyCustomerListOData")]
    [TestCase("/thirdparty/odata/ThirdPartyProductInfoOData")]
    public void Customer_pagination_cannot_follow_another_origin_or_entity(string next)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply("{\"value\":[" + Customer + "],\"@odata.nextLink\":\"" + next + "\"}"));
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () => await Provider(handler)
            .FindCustomerByMobileAsync(ErpCustomerTestData.Connection(), ErpCustomerTestData.Mobile, Ct));
        Assert.That(error.Code, Is.EqualTo("unexpected_destination"));
        Assert.That(handler.Requests, Has.Count.EqualTo(1));
    }

    [TestCase(-1, 10)]
    [TestCase(0, 0)]
    [TestCase(0, 101)]
    public void Invalid_page_is_rejected_before_network(int skip, int take)
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Empty));
        Assert.That(Assert.ThrowsAsync<ErpIntegrationException>(async () =>
            await Provider(handler).GetCustomersAsync(ErpCustomerTestData.Connection(), skip, take, Ct)).Code,
            Is.EqualTo("invalid_page_or_timeout"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public void Write_is_disabled_by_default()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Success));
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () => await Provider(handler)
            .CreateCustomerAsync(ErpCustomerTestData.Connection(), ErpCustomerTestData.WriteRequest(), Ct));
        Assert.That(error.Code, Is.EqualTo("erp_customer_writes_disabled"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public void Duplicate_preflight_blocks_creation()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Envelope(Customer)));
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () => await Provider(handler)
            .CreateCustomerAsync(ErpCustomerTestData.Connection(true), ErpCustomerTestData.WriteRequest(), Ct));
        Assert.That(error.Code, Is.EqualTo("erp_customer_already_exists"));
        Assert.That(handler.Methods, Is.EqualTo(new[] { HttpMethod.Get }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Create_and_update_use_explicit_action_and_one_post(bool create)
    {
        using var handler = new ErpTestHttpHandler(request => request.Method == HttpMethod.Post
            ? Reply(Success) : Reply(create ? Empty : Envelope(Customer)));
        var provider = Provider(handler);
        var c = ErpCustomerTestData.Connection(true);
        var input = ErpCustomerTestData.WriteRequest();
        var result = create ? await provider.CreateCustomerAsync(c, input, Ct) : await provider.UpdateCustomerAsync(c, "125", input, Ct);
        using var body = JsonDocument.Parse(handler.Bodies.Last());
        var item = body.RootElement.EnumerateArray().Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ErpCustomerWriteStatus.Succeeded));
            Assert.That(result.ExternalId, Is.EqualTo("125"));
            Assert.That(handler.Methods.Count(m => m == HttpMethod.Post), Is.EqualTo(1));
            Assert.That(handler.Requests.Last().Query, Is.EqualTo(create ? "?ActionType=1" : "?ActionType=2"));
            Assert.That(item.GetProperty("ReferenceCode").GetString(), Is.EqualTo(input.ReferenceCode));
            Assert.That(item.GetProperty("Mobile").GetString(), Is.EqualTo(input.Mobile));
            Assert.That(item.TryGetProperty("CustId", out var id), Is.EqualTo(!create));
            if (!create) Assert.That(id.GetInt32(), Is.EqualTo(125));
        });
    }

    [TestCase("[{\"MessageType\":-1,\"ExtraInfo1\":\"00125\",\"ExtraInfo2\":125}]", ErpCustomerWriteStatus.RequiresReview)]
    [TestCase("[{\"MessageType\":1}]", ErpCustomerWriteStatus.Rejected)]
    [TestCase("[{\"MessageType\":0}]", ErpCustomerWriteStatus.RequiresReview)]
    [TestCase("[{\"MessageType\":0,\"ExtraInfo1\":\"00125\",\"ExtraInfo2\":125},{\"MessageType\":0,\"ExtraInfo1\":\"broken\"}]", ErpCustomerWriteStatus.RequiresReview)]
    [TestCase("[{\"MessageType\":1,\"ExtraInfo2\":\"not-an-id\"}]", ErpCustomerWriteStatus.RequiresReview)]
    [TestCase("[{\"MessageType\":0,\"ExtraInfo1\":\"a\",\"ExtraInfo2\":125},{\"MessageType\":0,\"ExtraInfo1\":\"b\",\"ExtraInfo2\":126}]", ErpCustomerWriteStatus.RequiresReview)]
    public async Task Business_results_are_not_assumed_to_be_success(string response, ErpCustomerWriteStatus expected)
    {
        using var handler = new ErpTestHttpHandler(r => Reply(r.Method == HttpMethod.Post ? response : Empty));
        var result = await Provider(handler).CreateCustomerAsync(ErpCustomerTestData.Connection(true), ErpCustomerTestData.WriteRequest(), Ct);
        Assert.That(result.Status, Is.EqualTo(expected));
        Assert.That(result.ExternalId, Is.Null);
        Assert.That(handler.Methods.Count(x => x == HttpMethod.Post), Is.EqualTo(1));
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.RequestTimeout)]
    public void Failed_post_has_uncertain_outcome_and_is_never_replayed(HttpStatusCode status)
    {
        using var handler = new ErpTestHttpHandler(r => r.Method == HttpMethod.Post ? new HttpResponseMessage(status) : Reply(Empty));
        var error = Assert.ThrowsAsync<ErpIntegrationException>(async () => await Provider(handler)
            .CreateCustomerAsync(ErpCustomerTestData.Connection(true), ErpCustomerTestData.WriteRequest(), Ct));
        Assert.That(error.Code, Is.EqualTo("customer_write_outcome_unknown"));
        Assert.That(handler.Methods.Count(x => x == HttpMethod.Post), Is.EqualTo(1));
    }

    [Test]
    public void Invalid_write_fields_fail_before_network()
    {
        using var handler = new ErpTestHttpHandler(_ => Reply(Success));
        var provider = Provider(handler);
        var input = ErpCustomerTestData.WriteRequest() with { ReferenceCode = "" };
        Assert.That(Assert.Throws<ErpIntegrationException>(() => provider.ValidateCustomerCreation(ErpCustomerTestData.Connection(true), input)).Code,
            Is.EqualTo("invalid_customer_write_field"));
        Assert.That(handler.Requests, Is.Empty);
    }

    private static VaranegarCustomerProvider Provider(ErpTestHttpHandler handler)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
        { ["BonakMarket:ERP:AllowedAuthorities:0"] = "erp.example.test" }).Build();
        var endpoints = new ErpEndpointPolicy(config);
        var transport = new ErpHttpTransport(new ErpTestHttpFactory(handler), endpoints);
        var http = new ErpHttpClient(transport, endpoints, new ErpAuthenticationResolver(new IErpAuthenticator[] { new NoAuthentication() }));
        return new VaranegarCustomerProvider(new VaranegarODataClient(http, endpoints), http, endpoints);
    }

    private static string Envelope(string rows) => "{\"value\":[" + rows + "]}";

    private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK)
    { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
