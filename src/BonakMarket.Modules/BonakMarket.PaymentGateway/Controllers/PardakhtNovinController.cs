using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Security;
using BonakMarket.Web.Controllers;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Read-only compatibility redirects for old admin bookmarks. All writes use the unified controller.</summary>
[RequireHttps]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PardakhtNovinController : AdminController
{
    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public IActionResult Configure()
        => RedirectToAction("Configure", "PaymentGatewayAdmin", new { area = "Admin", provider = "pna" });

    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public IActionResult Reconciliation(string provider = "all")
        => RedirectToAction("Reconciliation", "PaymentGatewayAdmin", new { area = "Admin", provider });
}
