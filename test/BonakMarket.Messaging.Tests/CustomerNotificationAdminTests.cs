using System.Linq;
using System.ComponentModel.DataAnnotations;
using BonakMarket.Messaging.Models;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using NUnit.Framework;
using BonakMarket.Core.Security;
using BonakMarket.Messaging.Controllers;
using BonakMarket.Web.Modelling.Settings;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class CustomerNotificationAdminTests
{
    [Test]
    public void Operational_controls_have_bounded_admin_validation()
    {
        var model = new MessagingConfigurationModel
        {
            ListNotificationDailyLimit = 0, ListNotificationCooldownHours = 25,
            ListNotificationRetentionDays = 1, ListNotificationBatchSize = 201,
            StockNotificationBatchSize = 501, NotificationPassSeconds = 121
        };
        var results = new System.Collections.Generic.List<ValidationResult>();
        Assert.That(Validator.TryValidateObject(model, new ValidationContext(model), results, true), Is.False);
        var invalid = results.SelectMany(x => x.MemberNames).ToArray();
        Assert.That(invalid, Does.Contain(nameof(model.ListNotificationDailyLimit)));
        Assert.That(invalid, Does.Contain(nameof(model.ListNotificationCooldownHours)));
        Assert.That(invalid, Does.Contain(nameof(model.ListNotificationRetentionDays)));
        Assert.That(invalid, Does.Contain(nameof(model.ListNotificationBatchSize)));
        Assert.That(invalid, Does.Contain(nameof(model.StockNotificationBatchSize)));
        Assert.That(invalid, Does.Contain(nameof(model.NotificationPassSeconds)));
        Assert.That(new MessagingConfigurationModel().ListNotificationCleanupEnabled, Is.False);
    }

    [Test]
    public void Policy_editor_uses_native_store_scope_permissions_and_antiforgery()
    {
        var actions = typeof(MessagingAdminController).GetMethods()
            .Where(x => x.Name == nameof(MessagingAdminController.NotificationPolicy)).ToArray();
        var get = actions.Single(x => x.IsDefined(typeof(HttpGetAttribute), true));
        var post = actions.Single(x => x.IsDefined(typeof(HttpPostAttribute), true));

        Assert.Multiple(() =>
        {
            Assert.That(get.GetCustomAttribute<LoadSettingAttribute>().HasStoreScope, Is.True);
            Assert.That(post.GetCustomAttribute<SaveSettingAttribute>().HasStoreScope, Is.True);
            Assert.That(get.IsDefined(typeof(PermissionAttribute), true), Is.True);
            Assert.That(post.IsDefined(typeof(PermissionAttribute), true), Is.True);
            Assert.That(post.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), Is.True);
        });
    }
}
