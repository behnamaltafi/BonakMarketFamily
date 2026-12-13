using System.Collections.Generic;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.Identity.Filters;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerApiValidationLocalizationTests
{
    [TestCase("The field Subject must be a string with a maximum length of 200.", "حداکثر 200 نویسه وارد کنید.")]
    [TestCase("The field Fingerprint must be a string with a minimum length of 64 and a maximum length of 64.", "دقیقاً 64 نویسه وارد کنید.")]
    [TestCase("The field Items must be a string or array type with a minimum length of 1.", "حداقل تعداد اقلام مجاز 1 است.")]
    [TestCase("The field Items must be a string or array type with a maximum length of 100.", "حداکثر تعداد اقلام مجاز 100 است.")]
    [TestCase("The Email field is not a valid e-mail address.", "آدرس ایمیل معتبر وارد کنید.")]
    [TestCase("The field Code must match the regular expression '^[0-9]{6}$'.", "کد تأیید شش‌رقمی وارد کنید.")]
    [TestCase("Invalid price range.", "بازه قیمت معتبر وارد کنید.")]
    [TestCase("FromDateUtc must be earlier than ToDateUtc.", "تاریخ شروع باید پیش از تاریخ پایان باشد.")]
    [TestCase("A non-empty request body is required.", "ارسال محتوای درخواست الزامی است.")]
    public void Known_messages_are_specific_and_persian(string original, string expected)
    {
        var result = Normalize(original);
        Assert.That(result.Errors["field"][0], Is.EqualTo(expected));
        Assert.That(result.Extensions["code"], Is.EqualTo("validation_failed"));
    }

    [TestCase("The value 'private-value' is not valid for Revision.")]
    [TestCase("The JSON value could not be converted to Internal.SecretType. Path: $.private-value")]
    [TestCase("Unexpected end of JSON. private-value")]
    [TestCase("Unknown provider failure: private-value")]
    public void Model_binding_does_not_expose_input_or_internal_types(string original)
    {
        var message = Normalize(original).Errors["field"][0];
        Assert.That(message, Does.Match(@"[\u0600-\u06FF]"));
        Assert.That(message, Does.Not.Contain("private-value"));
        Assert.That(message, Does.Not.Contain("SecretType"));
    }

    private static ValidationProblemDetails Normalize(string message)
    {
        var problem = new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["field"] = new[] { message }
        }) { Status = 400 };
        var result = (ObjectResult)CustomerApiProblemFilter.Normalize(new BadRequestObjectResult(problem), new DefaultHttpContext());
        return (ValidationProblemDetails)result.Value;
    }
}
