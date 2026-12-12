using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using BonakMarket.Identity.Controllers;
using BonakMarket.Json;
using BonakMarket.PaymentGateway.Controllers;
using BonakMarket.StorefrontApi.Controllers;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Serialization;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public class StorefrontJsonContractTests
{
    [TestCase("{\"revision\":1,\"billingAddressId\":3,\"shippingAddressId\":3}")]
    [TestCase("{\"Revision\":1,\"BillingAddressId\":3,\"ShippingAddressId\":3}")]
    public async Task Checkout_address_body_binds_both_casings(string body)
    {
        using var services = CreateServices();
        var context = CreateContext<CheckoutAddressesRequest>(typeof(CheckoutSessionsController), body);
        var formatter = SelectFormatter(services, context);
        Assert.That(formatter, Is.TypeOf<StorefrontJsonInputFormatter>());

        var result = await formatter.ReadAsync(context);

        Assert.That(result.HasError, Is.False);
        Assert.That(context.ModelState.IsValid, Is.True);
        Assert.That(result.Model, Is.TypeOf<CheckoutAddressesRequest>());
        var model = (CheckoutAddressesRequest)result.Model;
        Assert.That(model.Revision, Is.EqualTo(1));
        Assert.That(model.BillingAddressId, Is.EqualTo(3));
        Assert.That(model.ShippingAddressId, Is.EqualTo(3));
    }

    [Test]
    public async Task Nested_cart_variant_properties_bind_from_camel_case()
    {
        using var services = CreateServices();
        var context = CreateContext<AddCartItem>(typeof(CartController),
            "{\"productId\":37,\"quantity\":2,\"variants\":[{\"variantAttributeId\":4,\"valueId\":8}]}");
        var result = await SelectFormatter(services, context).ReadAsync(context);

        Assert.That(result.HasError, Is.False);
        var model = (AddCartItem)result.Model;
        Assert.That(model.ProductId, Is.EqualTo(37));
        Assert.That(model.Quantity, Is.EqualTo(2));
        Assert.That(model.Variants.Single().VariantAttributeId, Is.EqualTo(4));
        Assert.That(model.Variants.Single().ValueId, Is.EqualTo(8));
    }

    [Test]
    public void Registration_preserves_native_options_and_limits_formatter_to_storefront_controllers()
    {
        using var services = CreateServices();
        var mvc = services.GetRequiredService<IOptions<MvcOptions>>().Value;
        var native = services.GetRequiredService<IOptions<JsonOptions>>().Value;
        var formatter = mvc.InputFormatters.OfType<StorefrontJsonInputFormatter>().Single();

        Assert.That(mvc.InputFormatters[0], Is.SameAs(formatter));
        Assert.That(mvc.InputFormatters.Any(x => x.GetType() == typeof(SystemTextJsonInputFormatter)), Is.True);
        Assert.That(native.JsonSerializerOptions.PropertyNameCaseInsensitive, Is.False);
        Assert.That(native.JsonSerializerOptions.PropertyNamingPolicy, Is.Null);
        Assert.That(formatter.SerializerOptions.PropertyNamingPolicy, Is.SameAs(JsonNamingPolicy.CamelCase));
        Assert.That(formatter.SerializerOptions.PropertyNameCaseInsensitive, Is.True);
        Assert.That(formatter.SerializerOptions.Converters, Is.EqualTo(native.JsonSerializerOptions.Converters));
        Assert.That(formatter.CanRead(CreateContext<CheckoutAddressesRequest>(typeof(StorefrontPaymentsController), "{}")), Is.True);
        Assert.That(formatter.CanRead(CreateContext<CheckoutAddressesRequest>(typeof(SmsLoginApiController), "{}")), Is.False);
        Assert.That(formatter.CanRead(CreateContext<CheckoutAddressesRequest>(null, "{}")), Is.False);
        Assert.That(SelectFormatter(services,
            CreateContext<CheckoutAddressesRequest>(typeof(SmsLoginApiController), "{}")).GetType(),
            Is.EqualTo(typeof(SystemTextJsonInputFormatter)));
    }

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore().AddJsonOptions(options =>
            options.JsonSerializerOptions.ApplyFrom(SmartJsonOptions.Default));
        services.AddStorefrontJson();
        return services.BuildServiceProvider();
    }

    private static IInputFormatter SelectFormatter(ServiceProvider services, InputFormatterContext context)
        => services.GetRequiredService<IOptions<MvcOptions>>().Value.InputFormatters.First(x => x.CanRead(context));

    private static InputFormatterContext CreateContext<T>(Type controllerType, string body)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/json";
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        http.Request.ContentLength = http.Request.Body.Length;
        if (controllerType != null)
        {
            http.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(new ControllerActionDescriptor
                {
                    ControllerTypeInfo = controllerType.GetTypeInfo()
                }), controllerType.Name));
        }

        return new InputFormatterContext(http, "", new ModelStateDictionary(),
            new EmptyModelMetadataProvider().GetMetadataForType(typeof(T)),
            (stream, encoding) => new StreamReader(stream, encoding));
    }
}
