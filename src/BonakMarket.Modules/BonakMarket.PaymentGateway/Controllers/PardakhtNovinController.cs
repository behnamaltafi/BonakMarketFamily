using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Collections;
using BonakMarket.Core.Identity;
using BonakMarket.PaymentGateway.Services;
using BonakMarket.Web.Models.DataGrid;
using BonakMarket.Core.Security;
using BonakMarket.Core.Stores;
using BonakMarket.Engine.Modularity;
using BonakMarket.PaymentGateway.Models;
using BonakMarket.PaymentGateway.Providers.PardakhtNovin;
using BonakMarket.Web.Controllers;

namespace BonakMarket.PaymentGateway.Controllers;

/// <summary>Native provider configuration; never displays or returns stored credentials.</summary>
[RequireHttps]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PardakhtNovinController(
    IProviderManager providerManager, PardakhtNovinConfigurationService configurations) : AdminController
{
    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Configure(CancellationToken cancellationToken)
        => View(await BuildModelAsync(cancellationToken));

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> Configure([FromForm] PardakhtNovinConfigurationModel model, CancellationToken cancellationToken)
    {
        var pin = model.NewCorporationPin;
        model.NewCorporationPin = null;
        bool valid = ModelState.IsValid;

        // A password must never be rendered from attempted ModelState values, even on failure.
        ModelState.Clear();
        var store = GetSelectedStore();
        if (!valid || store == null || model.StoreId != store.Id)
        {
            ModelState.AddModelError(string.Empty, T("Plugins.PaymentGateway.Configuration.StaleConfiguration").Value);
            return View(await BuildModelAsync(cancellationToken));
        }

        var result = await configurations.SaveAsync(store.Id, model.ExpectedConfigurationId, pin, cancellationToken);
        if (result == PardakhtNovinConfigurationStatus.Saved)
        {
            return RedirectToAction(nameof(Configure));
        }

        ModelState.AddModelError(string.Empty, T("Plugins.PaymentGateway.Configuration." + result).Value);
        return View(await BuildModelAsync(cancellationToken));
    }

    /// <summary>Read-only reconciliation worklist for the selected native admin store.</summary>
    [HttpGet, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Reconciliation([FromServices] IPermissionService permissions)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        ViewBag.HasStore = store != null && store.Id > 0;
        return View(new PaymentReconciliationRowModel());
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> ReconciliationData(GridCommand command,
        [FromServices] PaymentReconciliationQueries queries, [FromServices] IPermissionService permissions,
        CancellationToken cancellationToken)
    {
        if (!await permissions.AuthorizeAsync(Permissions.Order.Read))
        {
            return Forbid();
        }

        var store = GetSelectedStore();
        if (store == null || store.Id <= 0)
        {
            return BadRequest();
        }

        if (command == null || !ModelState.IsValid)
        {
            return BadRequest();
        }

        command.Page = Math.Clamp(command.Page, 1, 100000);
        command.PageSize = Math.Clamp(command.PageSize, 1, 100);
        // Fixed ordering: oldest unresolved attempts first. Ignore client sorting/filtering.
        cancellationToken.ThrowIfCancellationRequested();
        var page = await queries.Candidates(store.Id, DateTime.UtcNow)
            .OrderBy(x => x.UpdatedOnUtc).ThenBy(x => x.Id).ToPagedList(command).LoadAsync();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var row in page)
        {
            row.ReasonLabel = T("Plugins.PaymentGateway.Reconciliation.Reason." + row.Reason).Value;
        }

        return Json(new GridModel<PaymentReconciliationRowModel>(page) { Total = page.TotalCount });
    }

    private Store GetSelectedStore()
    {
        var allStores = Services.StoreContext.GetAllStores();
        if (allStores.Count == 1)
        {
            return allStores.First();
        }

        int storeId = Services.WorkContext.CurrentCustomer.GenericAttributes.AdminAreaStoreScopeConfiguration;
        return storeId > 0 ? allStores.FirstOrDefault(x => x.Id == storeId) : null;
    }

    private async Task<PardakhtNovinConfigurationModel> BuildModelAsync(CancellationToken cancellationToken)
    {
        ViewBag.Provider = providerManager.GetProvider(PardakhtNovinProvider.SystemName).Metadata;
        var store = GetSelectedStore();
        if (store == null || store.Id <= 0)
        {
            return new PardakhtNovinConfigurationModel
            {
                StatusResourceKey = "Plugins.PaymentGateway.Configuration.SelectStore"
            };
        }

        var model = new PardakhtNovinConfigurationModel { StoreId = store.Id, StoreName = store.Name };
        try
        {
            var config = await configurations.ReadAsync(store.Id, cancellationToken);
            model.ExpectedConfigurationId = config.MerchantConfigurationId;
            model.HasCredential = configurations.IsConfigured(config, store.Id);
            if (await configurations.HasPaymentHistoryAsync(store.Id, cancellationToken))
            {
                model.StatusResourceKey = "Plugins.PaymentGateway.Configuration.PaymentHistoryExists";
                return model;
            }
            if (await configurations.HasOtherStoreConfigurationAsync(store.Id, cancellationToken))
            {
                model.StatusResourceKey = "Plugins.PaymentGateway.Configuration.OtherStoreConfigured";
                return model;
            }

            model.CanSave = true;
            model.StatusResourceKey = model.HasCredential
                ? "Plugins.PaymentGateway.Configuration.CredentialStored"
                : "Plugins.PaymentGateway.Configuration.CredentialMissing";
            return model;
        }
        catch (InvalidOperationException)
        {
            model.StatusResourceKey = "Plugins.PaymentGateway.Configuration.InvalidConfiguration";
            return model;
        }
    }
}
