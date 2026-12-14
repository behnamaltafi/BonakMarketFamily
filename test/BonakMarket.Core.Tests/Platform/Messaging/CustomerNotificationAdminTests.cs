using System.Linq;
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
