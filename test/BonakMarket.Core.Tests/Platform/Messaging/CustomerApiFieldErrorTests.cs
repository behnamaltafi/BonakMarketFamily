using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BonakMarket.Identity.Filters;
using BonakMarket.Identity.Models;
using BonakMarket.StorefrontApi.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.Platform.Messaging;

/// <summary>Checks the canonical form contract against customer DTOs and their native validators.</summary>
[TestFixture]
public sealed class CustomerApiFieldErrorTests
{
    /// <summary>Both product filter errors become camelCase field paths without leaking legacy validation text.</summary>
    [Test]
    public void Price_validation_projects_both_fields()
    {
        var request = new ProductSearchRequest { MinPrice = 10, MaxPrice = 5 };
        var result = request.Validate(new ValidationContext(request)).Single();
        var errors = result.MemberNames.ToDictionary(x => x, _ => new[] { result.ErrorMessage });
        var problem = new ValidationProblemDetails(errors) { Status = 400 };
        var http = Context<ProductSearchRequest>("/api/storefront/v1/products", BindingSource.Query);
        var normalized = Normalize(http, problem);
        Assert.That(normalized, Is.TypeOf<ProblemDetails>());
        Assert.That(JsonSerializer.SerializeToElement(normalized).TryGetProperty("errors", out _), Is.False);
        Assert.That(problem.Errors.Keys, Is.EquivalentTo(new[] { "MinPrice", "MaxPrice" }));
        Assert.That(problem.Errors["MinPrice"].Single(), Is.EqualTo(result.ErrorMessage));
        var fields = JsonSerializer.SerializeToElement(normalized.Extensions["fieldErrors"]).EnumerateArray().ToArray();
        Assert.That(fields.Select(x => x.GetProperty("field").GetString()), Is.EquivalentTo(new[] { "minPrice", "maxPrice" }));
        Assert.That(fields.All(x => x.GetProperty("code").GetString() == "invalid_price_range"), Is.True);
    }

    /// <summary>Indexed inputs use the validation attributes of the nested property.</summary>
    [Test]
    public void Nested_choice_retains_index_and_range_code()
    {
        var choice = new VariantChoice { ValueId = 0 };
        var results = new List<ValidationResult>();
        Validator.TryValidateProperty(choice.ValueId,
            new ValidationContext(choice) { MemberName = nameof(choice.ValueId) }, results);
        var problem = new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["input.Variants[2].ValueId"] = [results.Single().ErrorMessage]
        }) { Status = 400 };
        AssertField(Normalize(Context<AddCartItem>("/api/storefront/v1/cart/items"), problem),
            "variants[2].valueId", "out_of_range");
    }

    /// <summary>Identity uses camelCase wire names and distinguishes fields from account-level issues.</summary>
    [TestCase("nationalCode", "invalid_national_code", "nationalCode", "invalid_national_code")]
    [TestCase("username", "username_must_match_verified_phone", "$", "username_must_match_verified_phone")]
    [TestCase("email", "private validator text", "email", "invalid_value")]
    public void Profile_issues_map_to_the_existing_request(string key, string error, string field, string code)
    {
        var problem = new ValidationProblemDetails(new Dictionary<string, string[]> { [key] = [error] }) { Status = 422 };
        AssertField(Normalize(Context<ProfileUpdateRequest>("/api/identity/v1/me/profile"), problem), field, code);
        Assert.That(problem.Errors[key].Single(), Is.EqualTo(error));
    }

    /// <summary>Business codes are mapped only to fields that the action accepts.</summary>
    [Test]
    public void Business_errors_respect_the_action_input()
    {
        var channel = Context<StockSubscriptionChannelRequest>("/api/storefront/v1/stock-subscriptions/5/channel");
        AssertField(Normalize(channel, new ProblemDetails { Status = 403, Title = "stock_channel_unavailable" }),
            "channel", "stock_channel_unavailable");
        var attributes = Context<CheckoutAttributesRequest>("/api/storefront/v1/checkout/sessions/1/attributes");
        AssertField(Normalize(attributes, new ProblemDetails { Status = 422, Title = "checkout_attributes_invalid" }),
            "choices", "checkout_attributes_invalid");
        var copy = Context<int>("/api/storefront/v1/saved-lists/1/items/2/cart", BindingSource.Path);
        var result = Normalize(copy, new ProblemDetails { Status = 400, Title = "invalid_variants" });
        Assert.That(result.Extensions.ContainsKey("fieldErrors"), Is.False);
    }

    /// <summary>Scalar binding aliases and explicit JSON names are the actual public field paths.</summary>
    [Test]
    public void Field_paths_respect_binding_and_json_aliases()
    {
        var header = Context<string>("/api/storefront/v1/checkout/sessions/1/confirm", BindingSource.Header);
        var parameter = header.GetEndpoint().Metadata.GetMetadata<ControllerActionDescriptor>().Parameters.Single();
        parameter.BindingInfo.BinderModelName = "Idempotency-Key";
        AssertField(Normalize(header, new ProblemDetails { Status = 400, Title = "invalid_idempotency_key" }),
            "Idempotency-Key", "invalid_idempotency_key");

        var body = Context<AliasedRequest>("/api/storefront/v1/test");
        var problem = new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["$.external_name"] = ["Invalid value."]
        }) { Status = 400 };
        AssertField(Normalize(body, problem), "external_name", "invalid_format");
    }

    private sealed class AliasedRequest
    {
        [JsonPropertyName("external_name")]
        public string Name { get; set; }
    }

    private static DefaultHttpContext Context<T>(string path, BindingSource source = null)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        var action = new ControllerActionDescriptor
        {
            Parameters = new List<ParameterDescriptor>
            {
                new() { Name = "input", ParameterType = typeof(T), BindingInfo = new BindingInfo { BindingSource = source ?? BindingSource.Body } }
            }
        };
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(action), path));
        return http;
    }

    private static ProblemDetails Normalize(HttpContext http, ProblemDetails problem)
    {
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new ObjectResult(problem) { StatusCode = problem.Status }, http);
        return (ProblemDetails)result.Value;
    }

    private static void AssertField(ProblemDetails problem, string expectedField, string expectedCode)
    {
        var field = JsonSerializer.SerializeToElement(problem.Extensions["fieldErrors"]).EnumerateArray().Single();
        Assert.That(field.GetProperty("field").GetString(), Is.EqualTo(expectedField));
        Assert.That(field.GetProperty("code").GetString(), Is.EqualTo(expectedCode));
        Assert.That(field.GetProperty("message").GetString(), Is.Not.Empty.And.Not.Contains("private validator text"));
    }
}
