using System;
using System.Linq;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Web;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.ERP.Controllers;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpCustomerMappingsControllerTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task History_and_profile_preview_deny_missing_read_permission_or_impersonation(bool read, bool impersonating)
    {
        var controller = Controller(read, false, impersonating);
        var history = await controller.History(1, null, 1, CancellationToken.None);
        var preview = await controller.ProfilePreview(1, "company", "source", Guid.NewGuid(), CancellationToken.None);
        Assert.That(history, Is.TypeOf<StatusCodeResult>().With.Property("StatusCode").EqualTo(403));
        Assert.That(preview, Is.TypeOf<StatusCodeResult>().With.Property("StatusCode").EqualTo(403));
    }

    [Test]
    public async Task Read_only_admin_cannot_mutate_relationship_or_retry()
    {
        var controller = Controller(true, false, false);
        var revision = Guid.NewGuid();
        var ct = CancellationToken.None;
        foreach (var result in new[]
        {
            await controller.Lookup(1, "company", "source", ct),
            await controller.Link(1, revision, "125", true, ct),
            await controller.Unlink(1, revision, true, ct),
            await controller.ConfirmNotCreated(1, revision, true, ct),
            await controller.CancelRetry(1, revision, ct)
        })
        {
            Assert.That(result, Is.TypeOf<StatusCodeResult>().With.Property("StatusCode").EqualTo(403));
        }
    }

    [Test]
    public async Task Invalid_input_is_rejected_before_service_calls()
    {
        var controller = Controller(true, true, false);
        var ct = CancellationToken.None;
        Assert.That(await controller.Link(1, Guid.NewGuid(), "125", false, ct), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.Unlink(1, Guid.Empty, true, ct), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.ProfilePreview(1, "company", "", Guid.NewGuid(), ct), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.Lookup(0, "company", "source", ct), Is.TypeOf<BadRequestObjectResult>());
    }

    [Test]
    public void Admin_controller_inherits_antiforgery_and_declares_no_store()
    {
        var type = typeof(ErpCustomerMappingsController);
        Assert.That(type.IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute), true), Is.True);
        Assert.That(type.GetCustomAttributes(true).Any(x => x.GetType().Name == "AuthorizeAdminAttribute"), Is.True);
        var cache = (ResponseCacheAttribute)Attribute.GetCustomAttribute(type, typeof(ResponseCacheAttribute));
        Assert.That(cache.NoStore, Is.True);
        Assert.That(cache.Location, Is.EqualTo(ResponseCacheLocation.None));
    }

    private static ErpCustomerMappingsController Controller(bool read, bool update, bool impersonating)
    {
        var permission = new Mock<IPermissionService>();
        permission.Setup(x => x.AuthorizeAsync(Permissions.Customer.Read, It.IsAny<Customer>(), false)).ReturnsAsync(read);
        permission.Setup(x => x.AuthorizeAsync(Permissions.Customer.Update, It.IsAny<Customer>(), false)).ReturnsAsync(update);
        var work = new Mock<IWorkContext>();
        work.SetupGet(x => x.CurrentImpersonator).Returns(impersonating ? new Customer { Id = 99 } : null);
        var common = new Mock<ICommonServices>();
        common.SetupGet(x => x.WorkContext).Returns(work.Object);
        // Null service is intentional: authorization/validation must return before accessing it.
        return new ErpCustomerMappingsController(null, permission.Object) { Services = common.Object };
    }
}
