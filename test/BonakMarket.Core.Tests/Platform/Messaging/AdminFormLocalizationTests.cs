using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Messaging;
using BonakMarket.Identity.Configuration;
using BonakMarket.Identity.Controllers;
using BonakMarket.Identity.Models;
using BonakMarket.Messaging.Controllers;
using BonakMarket.Messaging.Models;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class AdminFormLocalizationTests
{
    [Test]
    public async Task Identity_invalid_configuration_remains_invalid_and_does_not_save()
    {
        var delivery = new Mock<ISmsDeliveryAvailability>();
        delivery.Setup(x => x.GetOtpTemplatesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<SmsOtpTemplateOption>)Array.Empty<SmsOtpTemplateOption>());
        var controller = new CustomerIdentityAdminController(delivery.Object);
        var settings = new CustomerIdentitySettings();
        var input = new IdentityConfigurationModel { OtpResendIntervalSeconds = 1 };
        const string field = nameof(IdentityConfigurationModel.OtpResendIntervalSeconds);
        controller.ModelState.SetModelValue(field, new ValueProviderResult("1"));
        controller.ModelState.AddModelError(field, "The field OtpResendIntervalSeconds must be between 30 and 300.");

        var result = await controller.Configure(input, settings, CancellationToken.None);

        Assert.That(result, Is.TypeOf<ViewResult>());
        Assert.That(controller.ModelState.IsValid, Is.False);
        Assert.That(controller.ModelState.ErrorCount, Is.EqualTo(1));
        Assert.That(controller.ModelState[field].AttemptedValue, Is.EqualTo("1"));
        Assert.That(controller.ModelState[field].Errors[0].ErrorMessage, Does.Match(@"[\u0600-\u06FF]"));
        Assert.That(controller.ModelState[field].Errors[0].ErrorMessage, Does.Contain("30").And.Contain("300"));
        Assert.That(settings.OtpResendIntervalSeconds, Is.EqualTo(60));
    }

    [Test]
    public async Task Messaging_invalid_range_uses_existing_model_limits_and_returns_view()
    {
        var controller = new MessagingAdminController(null, null, null, null, null, null)
        {
            T = (key, args) => new LocalizedString(key + " " + string.Join(" ", args))
        };
        var input = new MessagingConfigurationModel
        {
            OutboxBatchSize = 1001,
            LockDurationSeconds = 100,
            HandlerTimeoutSeconds = 30
        };
        const string field = nameof(MessagingConfigurationModel.OutboxBatchSize);
        controller.ModelState.AddModelError(field, "The field OutboxBatchSize must be between 1 and 1000.");

        var result = await controller.Configure(input);

        Assert.That(result, Is.TypeOf<ViewResult>());
        Assert.That(controller.ModelState.IsValid, Is.False);
        Assert.That(controller.ModelState.ErrorCount, Is.EqualTo(1));
        Assert.That(controller.ModelState[field].Errors[0].ErrorMessage,
            Is.EqualTo("Plugins.Messaging.Validation.Range 1 1000"));
    }
}
