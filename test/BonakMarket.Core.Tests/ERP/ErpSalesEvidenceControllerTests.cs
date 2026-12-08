using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Security;
using BonakMarket.Core.Web;
using BonakMarket.ERP.Controllers;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpSalesEvidenceControllerTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task Read_and_reconcile_require_order_permission_and_no_impersonation(bool read, bool impersonating)
    {
        var controller = Controller(read, true, impersonating);
        var result = await controller.Index(1, "company", "source", CancellationToken.None);
        Assert.That(result, Is.TypeOf<StatusCodeResult>().With.Property("StatusCode").EqualTo(403));
        result = await controller.Reconcile(1, "company", "source", CancellationToken.None);
        Assert.That(result, Is.TypeOf<StatusCodeResult>().With.Property("StatusCode").EqualTo(403));
    }

    [Test]
    public async Task Read_permission_alone_cannot_reconcile()
    {
        var controller = Controller(true, false, false);
        var result = await controller.Reconcile(1, "company", "source", CancellationToken.None);
        Assert.That(result, Is.TypeOf<StatusCodeResult>().With.Property("StatusCode").EqualTo(403));
    }

    [Test]
    public async Task Invalid_reconciliation_scope_is_rejected_before_service_calls()
    {
        var controller = Controller(true, true, false);
        Assert.That(await controller.Reconcile(0, "company", "source", CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.Reconcile(1, "company", "", CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
    }

    [Test]
    public void Admin_controller_inherits_antiforgery_and_declares_no_store()
    {
        var type = typeof(ErpSalesEvidenceController);
        Assert.That(type.IsDefined(typeof(AutoValidateAntiforgeryTokenAttribute), true), Is.True);
        Assert.That(type.GetCustomAttributes(true).Any(x => x.GetType().Name == "AuthorizeAdminAttribute"), Is.True);
        var cache = (ResponseCacheAttribute)Attribute.GetCustomAttribute(type, typeof(ResponseCacheAttribute));
        Assert.That(cache.NoStore, Is.True);
    }

    private static ErpSalesEvidenceController Controller(bool read, bool update, bool impersonating)
    {
        var permission = new Mock<IPermissionService>();
        permission.Setup(x => x.AuthorizeAsync(Permissions.Order.Read, It.IsAny<Customer>(), false)).ReturnsAsync(read);
        permission.Setup(x => x.AuthorizeAsync(Permissions.Order.Update, It.IsAny<Customer>(), false)).ReturnsAsync(update);
        var work = new Mock<IWorkContext>();
        work.SetupGet(x => x.CurrentImpersonator).Returns(impersonating ? new Customer { Id = 99 } : null);
        var common = new Mock<ICommonServices>();
        common.SetupGet(x => x.WorkContext).Returns(work.Object);
        return new ErpSalesEvidenceController(null, null, permission.Object) { Services = common.Object };
    }
}
