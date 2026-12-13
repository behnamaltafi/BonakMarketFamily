using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Security;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Models;
using BonakMarket.ERP.Authentication;
using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Services;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.Web.Controllers;
using BonakMarket.Scheduling;
using BonakMarket.ERP.Tasks;

namespace BonakMarket.ERP.Controllers;

[Permission("configuration.setting")]
public sealed class ErpController(SmartDbContext db, ErpProviderResolver resolver, ErpSecrets secrets, ErpCatalogService catalog, ErpDraftProductService drafts, ErpAuthenticationResolver authentication, ErpEndpointPolicy endpoints, ErpOperationRouter router, ErpOperationRunner runner, ITaskStore tasks, ErpOperationLock operationLock) : AdminController
{
    public async Task<IActionResult> Index(CancellationToken ct)
        => View(new ErpIndexModel(await ConnectionListAsync(ct),
            await db.Set<ErpSyncRun>().AsNoTracking().Where(x => x.Operation == "Products" || x.Operation == "PublicPriceSync" || x.Operation == "DraftStockSync" || x.Operation == "LiveStockSync" || x.Operation == "ContractPriceSync").OrderByDescending(x => x.Id).Take(50).ToListAsync(ct)));

    public async Task<IActionResult> Operations(CancellationToken ct)
        => View(new OperationsModel(await db.Set<ErpOperationConfiguration>().AsNoTracking().OrderBy(x => x.CompanyCode).ThenBy(x => x.Operation).ToListAsync(ct),
            await ConnectionListAsync(ct),
            ErpOperations.ReadOperations));

    private Task<List<ErpConnectionListItem>> ConnectionListAsync(CancellationToken ct)
        => db.Set<ErpConnection>().AsNoTracking().OrderBy(x => x.CompanyCode)
            .Select(x => new ErpConnectionListItem(x.Id, x.CompanyCode, x.Code, x.Name, x.Provider, x.Enabled, x.SourceCode)).ToListAsync(ct);

    [HttpPost]
    public async Task<IActionResult> SaveOperation(OperationModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid) return BadRequest("invalid_operation");
        if ((model.Operation is "PublicPriceSync" or "DraftStockSync" or "LiveStockSync" or "ContractPriceSync") &&
            !await Services.Permissions.AuthorizeAsync(Permissions.Catalog.Product.Update))
            return StatusCode(403);
        var connection = await db.Set<ErpConnection>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == model.ConnectionId, ct);
        if (connection == null) return NotFound();
        var company = connection.CompanyCode;
        if (!string.Equals(model.CompanyCode.Trim(), company, StringComparison.OrdinalIgnoreCase))
            return BadRequest("connection_company_mismatch");
        try
        {
            await using var lease = await operationLock.AcquireAsync(ErpOperationLock.ProductsKey(company), ct);
            using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            // Re-read after the company lock so a concurrent inventory settings save cannot be bypassed.
            connection = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == model.ConnectionId, ct);
            if (connection == null) return NotFound();
            var route = await db.Set<ErpOperationConfiguration>().SingleOrDefaultAsync(x => x.CompanyCode == company && x.Operation == model.Operation, ct);
            var isNew = route == null;
            route ??= new ErpOperationConfiguration { CompanyCode = company, Operation = model.Operation };
            route.ConnectionId = connection.Id;
            route.Enabled = model.Enabled;
            route.ScheduleEnabled = model.ScheduleEnabled;
            route.IntervalMinutes = model.IntervalMinutes;
            route.BatchSize = model.BatchSize;
            route.NextOffset = 0;
            route.NextRunUtc = model.Enabled && model.ScheduleEnabled ? DateTime.UtcNow : null;
            route.LastSucceededUtc = null;
            route.Revision = Guid.NewGuid();
            try { router.Validate(route, connection); }
            catch (ErpIntegrationException ex) { return BadRequest(new { error = ex.Code }); }
            if (isNew) db.Set<ErpOperationConfiguration>().Add(route);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return RedirectToAction(nameof(Operations));
        }
        catch (ErpIntegrationException ex) { return Conflict(new { error = ex.Code }); }
    }

    [HttpPost]
    public async Task<IActionResult> PreviewOperation(string companyCode, string operation, CancellationToken ct)
    {
        try
        {
            var route = await router.ResolveAsync(companyCode, operation, ct);
            if (operation == "Customers")
            {
                var page = await resolver.Resolve<IErpCustomerProvider>(route.Connection.Provider).GetCustomersAsync(route.Connection, 0, 1, ct);
                return Json(new { success = true, sampleCount = page.Items.Count });
            }
            return Json(await catalog.PreviewAsync(route.Connection, operation, 0, 25, ct));
        }
        catch (ErpIntegrationException ex) { return BadRequest(new { error = ex.Code }); }
    }

    [HttpPost]
    public async Task<IActionResult> RegisterSchedule()
    {
        await ErpSynchronizationTask.EnsureRegisteredAsync(tasks);
        NotifySuccess(T("Plugins.ERP.SchedulerRegistered"));
        return RedirectToAction(nameof(Operations));
    }

    private void PopulateOptions(ConnectionModel model)
    {
        model.Providers = resolver.Names;
        model.AuthenticationTypes = authentication.Names;
    }

    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        if (id == 0)
        {
            var model = new ConnectionModel();
            PopulateOptions(model);
            model.ProviderSettingsJson = resolver.Resolve<IErpProviderConfiguration>(model.Provider).DefaultSettingsJson;
            model.AuthenticationSettingsJson = authentication.Resolve(model.AuthenticationType).DefaultSettingsJson;
            return View(model);
        }
        var c = await db.Set<ErpConnection>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        var existing = new ConnectionModel { Id = c.Id, ConfigurationVersion = c.ConfigurationVersion, CompanyCode = c.CompanyCode, SourceCode = c.SourceCode, Code = c.Code, Name = c.Name,
            Provider = c.Provider, BaseUrl = c.BaseUrl, Enabled = c.Enabled, TimeoutSeconds = c.TimeoutSeconds,
            ProviderSettingsJson = c.ProviderSettingsJson, AuthenticationType = c.AuthenticationType,
            AuthenticationSettingsJson = c.AuthenticationSettingsJson, HasCredentials = !string.IsNullOrEmpty(c.EncryptedAuthenticationSettings),
            LegacyLoginPayload = c.LegacyLoginPayload };
        PopulateOptions(existing);
        return View(existing);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(ConnectionModel model, CancellationToken ct)
    {
        LocalizeConnectionErrors();
        var current = model.Id == 0 ? new ErpConnection() : await db.Set<ErpConnection>().FirstOrDefaultAsync(x => x.Id == model.Id, ct);
        if (current == null) return NotFound();
        if (current.Id != 0 && current.ConfigurationVersion != model.ConfigurationVersion)
            return Conflict("connection_changed_reload");
        PopulateOptions(model);
        model.HasCredentials = !string.IsNullOrEmpty(current.EncryptedAuthenticationSettings);
        model.LegacyLoginPayload = current.LegacyLoginPayload;
        model.CompanyCode = model.CompanyCode?.Trim();
        model.SourceCode = model.SourceCode?.Trim();
        model.Code = model.Code?.Trim();
        model.Name = model.Name?.Trim();
        var candidate = new ErpConnection
        {
            Id = current.Id, CompanyCode = model.CompanyCode, SourceCode = model.SourceCode, Code = model.Code, Name = model.Name,
            Provider = model.Provider, BaseUrl = model.BaseUrl?.Trim(), Enabled = model.Enabled, TimeoutSeconds = model.TimeoutSeconds,
            AuthenticationType = model.AuthenticationType, ProviderSettingsJson = model.ProviderSettingsJson,
            AuthenticationSettingsJson = model.AuthenticationSettingsJson,
            EncryptedAuthenticationSettings = current.EncryptedAuthenticationSettings, LegacyLoginPayload = current.LegacyLoginPayload
        };
        // Never echo submitted secrets, including failed validation requests.
        var invalidCredentials = new[] { nameof(model.NewUsername), nameof(model.NewPassword) }
            .Any(key => ModelState.TryGetValue(key, out var state) && state.Errors.Count != 0);
        try
        {
            await ValidateConnectionAsync(current, candidate, model, invalidCredentials, ct);
        }
        catch (ErpIntegrationException ex) { ModelState.AddModelError("", LocalizeError(ex.Code)); }
        finally
        {
            model.NewUsername = null;
            model.NewPassword = null;
            ModelState.Remove(nameof(model.NewUsername));
            ModelState.Remove(nameof(model.NewPassword));
        }
        if (!ModelState.IsValid) return View(model);
        try
        {
            await using var lease = await operationLock.AcquireAsync(ErpOperationLock.ProductsKey(candidate.CompanyCode), ct);
            using var tx = await db.Database.BeginTransactionAsync(ct);
            // Connection options also control active catalog write routes. Do not let the
            // generic JSON editor bypass the native permission on the dedicated settings pages.
            var catalogOptIn = candidate.Provider == "Varanegar" &&
                HasCatalogOptIn(ErpSettingsJson.Read<VaranegarSettings>(candidate.ProviderSettingsJson));
            var activeCatalogRoute = current.Id != 0 && await db.Set<ErpOperationConfiguration>().AsNoTracking()
                .AnyAsync(x => x.ConnectionId == current.Id && x.Enabled &&
                    (x.Operation == "PublicPriceSync" || x.Operation == "DraftStockSync" ||
                        x.Operation == "LiveStockSync" || x.Operation == "ContractPriceSync"), ct);
            if ((catalogOptIn || activeCatalogRoute) &&
                !await Services.Permissions.AuthorizeAsync(Permissions.Catalog.Product.Update))
                return StatusCode(403);

            if (current.Id == 0) db.Set<ErpConnection>().Add(candidate);
            else
            {
                var version = await db.Set<ErpConnection>().AsNoTracking().Where(x => x.Id == current.Id)
                    .Select(x => x.ConfigurationVersion).SingleAsync(ct);
                if (version != current.ConfigurationVersion) return Conflict("connection_changed_reload");
                db.Entry(current).CurrentValues.SetValues(candidate);
            }
            await db.SaveChangesAsync(ct);
            // A changed connection must not resume a cursor from its old configuration.
            if (model.Id != 0)
            {
                var now = DateTime.UtcNow;
                var revision = Guid.NewGuid();
                await db.Set<ErpOperationConfiguration>().Where(x => x.ConnectionId == candidate.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextOffset, 0)
                        .SetProperty(x => x.LastSucceededUtc, (DateTime?)null)
                        .SetProperty(x => x.NextRunUtc, x => x.Enabled && x.ScheduleEnabled ? (DateTime?)now : null)
                        .SetProperty(x => x.Revision, revision), ct);
            }
            await tx.CommitAsync(ct);
        }
        catch (ErpIntegrationException ex) { return Conflict(new { error = ex.Code }); }
        return RedirectToAction(nameof(Index));
    }

    private async Task ValidateConnectionAsync(ErpConnection current, ErpConnection candidate, ConnectionModel model,
        bool invalidCredentials, CancellationToken ct)
    {
        if (invalidCredentials) throw new ErpIntegrationException("invalid_credentials");
        if (string.IsNullOrWhiteSpace(candidate.CompanyCode) || string.IsNullOrWhiteSpace(candidate.SourceCode) || string.IsNullOrWhiteSpace(candidate.Code) || string.IsNullOrWhiteSpace(candidate.Name))
            throw new ErpIntegrationException("invalid_connection_identity");
        var uri = endpoints.ValidateBase(candidate.BaseUrl);
        if (current.Id != 0 && (!string.Equals(current.CompanyCode, candidate.CompanyCode, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(current.Provider, candidate.Provider, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(current.SourceCode, candidate.SourceCode, StringComparison.OrdinalIgnoreCase)))
            throw new ErpIntegrationException("connection_identity_is_immutable");
        candidate.AuthenticationType = authentication.Resolve(candidate.AuthenticationType).SystemName;
        if (current.Id != 0)
        {
            candidate.CompanyCode = current.CompanyCode;
            candidate.SourceCode = current.SourceCode;
            candidate.Provider = current.Provider;
        }
        var replace = !string.IsNullOrWhiteSpace(model.NewUsername) || !string.IsNullOrEmpty(model.NewPassword);
        if (replace && (string.IsNullOrWhiteSpace(model.NewUsername) || string.IsNullOrEmpty(model.NewPassword) || model.ClearCredentials))
            throw new ErpIntegrationException("enter_both_username_and_password");
        if (candidate.AuthenticationType == "None" && replace)
            throw new ErpIntegrationException("credentials_not_needed");
        if (current.Id != 0 && model.HasCredentials &&
            (!string.Equals(endpoints.ValidateBase(current.BaseUrl).AbsoluteUri, uri.AbsoluteUri, StringComparison.Ordinal) ||
            !string.Equals(current.AuthenticationType, candidate.AuthenticationType, StringComparison.OrdinalIgnoreCase) ||
            (current.LegacyLoginPayload && current.AuthenticationSettingsJson != candidate.AuthenticationSettingsJson)) &&
            !replace && !model.ClearCredentials)
            throw new ErpIntegrationException("replace_credentials_when_changing_authentication");
        if (model.ClearCredentials || candidate.AuthenticationType == "None")
        {
            if (candidate.AuthenticationType == "None") candidate.AuthenticationSettingsJson = "{}";
            candidate.EncryptedAuthenticationSettings = null;
            candidate.LegacyLoginPayload = false;
        }
        else if (replace)
        {
            candidate.EncryptedAuthenticationSettings = secrets.Protect(ErpSettingsJson.Write(new ErpUsernamePassword
            { Username = model.NewUsername, Password = model.NewPassword }));
            candidate.LegacyLoginPayload = false;
        }
        resolver.Resolve<IErpProviderConfiguration>(candidate.Provider).Validate(candidate);
        var auth = authentication.Resolve(candidate.AuthenticationType);
        auth.Validate(candidate);
        if (await db.Set<ErpConnection>().AnyAsync(x => x.Id != candidate.Id && x.CompanyCode == candidate.CompanyCode && x.Code == candidate.Code, ct))
            throw new ErpIntegrationException("duplicate_connection_code");
    }

    [HttpGet]
    public async Task<IActionResult> InventorySettings(int id, CancellationToken ct)
    {
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (connection == null) return NotFound();
        if (connection.Provider != "Varanegar") return BadRequest("unsupported_provider_operation");
        var policy = ErpSettingsJson.Read<VaranegarSettings>(connection.ProviderSettingsJson).CatalogApplication;
        var routes = await InventoryRoutes(connection.CompanyCode).AsNoTracking().ToListAsync(ct);
        var draft = routes.SingleOrDefault(x => x.Operation == "DraftStockSync");
        var live = routes.SingleOrDefault(x => x.Operation == "LiveStockSync");
        var schedule = live?.Enabled == true ? live : draft ?? live;
        return View(new InventorySettingsModel
        {
            Id = id, ConfigurationVersion = connection.ConfigurationVersion,
            CompanyCode = connection.CompanyCode, SourceCode = connection.SourceCode, ConnectionName = connection.Name,
            DraftRevision = draft?.Revision, LiveRevision = live?.Revision,
            EnableDraft = draft?.Enabled == true && draft.ScheduleEnabled && draft.ConnectionId == id,
            EnableLive = live?.Enabled == true && live.ScheduleEnabled && live.ConnectionId == id,
            StockWarehouseId = policy.StockWarehouseId, StockInSmallestUnitVerified = policy.StockInSmallestUnitVerified,
            MaxSnapshotAgeMinutes = policy.MaxSnapshotAgeMinutes, NativeSmallestUnitId = policy.NativeSmallestUnitId,
            ErpSmallestUnitName = policy.ErpSmallestUnitName, NativePackUnitId = policy.NativePackUnitId,
            ErpPackUnitName = policy.ErpPackUnitName,
            IntervalMinutes = schedule?.IntervalMinutes ?? 60, BatchSize = schedule?.BatchSize ?? 100,
            Routes = routes
        });
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Update)]
    public async Task<IActionResult> SaveInventorySettings(InventorySettingsModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid || model.Id <= 0) return BadRequest("invalid_inventory_settings");
        var initial = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == model.Id, ct);
        if (initial == null) return NotFound();
        if (initial.Provider != "Varanegar") return BadRequest("unsupported_provider_operation");
        try
        {
            await using var lease = await operationLock.AcquireAsync(ErpOperationLock.ProductsKey(initial.CompanyCode), ct);
            using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var connection = await db.Set<ErpConnection>().SingleAsync(x => x.Id == model.Id, ct);
            var routes = await InventoryRoutes(connection.CompanyCode).ToListAsync(ct);
            var draft = routes.SingleOrDefault(x => x.Operation == "DraftStockSync");
            var live = routes.SingleOrDefault(x => x.Operation == "LiveStockSync");
            if (connection.ConfigurationVersion != model.ConfigurationVersion ||
                draft?.Revision != model.DraftRevision || live?.Revision != model.LiveRevision)
                return Conflict("connection_changed_reload");

            // Turning off synchronization is always allowed without rewriting provider options.
            // Enabling validates the existing shared unit mapping and explicitly approved stock basis.
            if (model.EnableDraft || model.EnableLive)
            {
                if (!connection.Enabled) throw new ErpIntegrationException("connection_disabled");
                var providerSettings = ErpSettingsJson.Read<VaranegarSettings>(connection.ProviderSettingsJson);
                var policy = providerSettings.CatalogApplication;
                var before = ErpSettingsJson.Write(providerSettings);
                policy.EnableDraftStockSync |= model.EnableDraft;
                policy.EnableLiveStockSync |= model.EnableLive;
                policy.StockWarehouseId = model.StockWarehouseId;
                policy.StockInSmallestUnitVerified = model.StockInSmallestUnitVerified;
                policy.MaxSnapshotAgeMinutes = model.MaxSnapshotAgeMinutes;
                ErpCatalogApplicationPolicy.Validate(policy);
                ErpSettingsJson.ApplyProviderSettings(connection, before, providerSettings);
                resolver.Resolve<IErpProviderConfiguration>(connection.Provider).Validate(connection);
            }

            ApplyStockRoute(draft, "DraftStockSync", model.EnableDraft);
            ApplyStockRoute(live, "LiveStockSync", model.EnableLive);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            void ApplyStockRoute(ErpOperationConfiguration route, string operation, bool enabled)
            {
                if (route == null)
                {
                    if (!enabled) return;
                    route = new ErpOperationConfiguration { CompanyCode = connection.CompanyCode, Operation = operation };
                    db.Set<ErpOperationConfiguration>().Add(route);
                }
                if (enabled)
                {
                    route.ConnectionId = connection.Id;
                    route.IntervalMinutes = model.IntervalMinutes;
                    route.BatchSize = model.BatchSize;
                }
                route.Enabled = enabled;
                route.ScheduleEnabled = enabled;
                route.NextOffset = 0;
                route.LastSucceededUtc = null;
                route.NextRunUtc = enabled ? DateTime.UtcNow : null;
                route.Revision = Guid.NewGuid();
                if (enabled) router.Validate(route, connection);
            }
        }
        catch (ErpIntegrationException ex)
        {
            NotifyError(LocalizeError(ex.Code));
            return RedirectToAction(nameof(InventorySettings), new { id = model.Id });
        }
        NotifySuccess(T("Plugins.ERP.InventorySettings.Saved"));
        return RedirectToAction(nameof(InventorySettings), new { id = model.Id });
    }

    private IQueryable<ErpOperationConfiguration> InventoryRoutes(string companyCode)
        => db.Set<ErpOperationConfiguration>().Where(x => x.CompanyCode == companyCode &&
            (x.Operation == "DraftStockSync" || x.Operation == "LiveStockSync"));

    // Explicit read-only test of saved configuration, even when disabled.
    [HttpPost]
    public async Task<IActionResult> TestConnection(int id, string operation, CancellationToken ct)
    {
        var c = await db.Set<ErpConnection>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        c.Enabled = true; // detached instance only
        try
        {
            if (operation == "Customers")
                await resolver.Resolve<IErpCustomerProvider>(c.Provider).GetCustomersAsync(c, 0, 1, ct);
            else
                await catalog.PreviewAsync(c, operation ?? "Products", 0, 1, ct);
            return Json(new { success = true });
        }
        catch (ErpIntegrationException ex) { return BadRequest(new { error = ex.Code }); }
    }

    [HttpPost]
    public async Task<IActionResult> Preview(int id, string operation, int skip, int take, CancellationToken ct)
    {
        var c = await db.Set<ErpConnection>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        try { return Json(await catalog.PreviewAsync(c, operation, skip, take, ct)); }
        catch (ErpIntegrationException ex) { return BadRequest(new { error = ex.Code }); }
    }

    [HttpPost]
    public async Task<IActionResult> StageProducts(int id, int skip, int take, CancellationToken ct)
    {
        var c = await db.Set<ErpConnection>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        try { var count = await runner.StageProductsAsync(c.CompanyCode, c.Id, skip, take, ct); NotifySuccess(T("Plugins.ERP.ProductsStaged", count)); }
        catch (ErpIntegrationException ex) { NotifyError(LocalizeError(ex.Code)); }
        return RedirectToAction(nameof(Catalog), new { id });
    }

    public async Task<IActionResult> Catalog(int id, int skip, CancellationToken ct)
    {
        if (skip < 0) return BadRequest();
        var connection = await db.Set<ErpConnection>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (connection == null) return NotFound();
        var rows = await db.Set<ErpCatalogProduct>().AsNoTracking().Where(x => x.CompanyCode == connection.CompanyCode && x.SourceCode == connection.SourceCode)
            .OrderBy(x => x.Id).Skip(skip).Take(100).ToListAsync(ct);
        var templates = await db.Set<ProductTemplate>().AsNoTracking().OrderBy(x => x.DisplayOrder)
            .Select(x => new ProductTemplateOption(x.Id, x.Name)).ToListAsync(ct);
        return View(new CatalogModel(id, skip, rows, templates));
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Create)]
    public async Task<IActionResult> CreateDraft(int id, int templateId, CancellationToken ct)
    {
        try
        {
            var result = await drafts.CreateAsync(id, templateId, ct);
            NotifySuccess(T("Plugins.ERP.DraftCreated"));
            return RedirectToAction(nameof(Catalog), new { id = result.ConnectionId });
        }
        catch (ErpIntegrationException ex) { return BadRequest(new { error = ex.Code }); }
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Update)]
    public async Task<IActionResult> LinkProduct(int id, int productId, CancellationToken ct)
    {
        using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var row = await db.Set<ErpCatalogProduct>().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (row == null) return NotFound();
        if (productId <= 0 || !await db.Products.AnyAsync(x => x.Id == productId && !x.Deleted && x.ProductTypeId == (int)ProductType.SimpleProduct, ct))
            return BadRequest("invalid_product");
        if (row.ProductId.HasValue && row.ProductId != productId)
            return Conflict("mapping_already_exists");
        if (await db.Set<ErpCatalogProduct>().AnyAsync(x => x.ProductId == productId && x.Id != id, ct))
            return Conflict("product_already_mapped");
        row.ProductId = productId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return RedirectToAction(nameof(Catalog), new { id = row.ConnectionId });
    }

    internal static bool HasCatalogOptIn(VaranegarSettings settings)
        => settings.CatalogApplication?.EnablePublicPriceSync == true ||
            settings.CatalogApplication?.EnableDraftStockSync == true ||
            settings.CatalogApplication?.EnableLiveStockSync == true ||
            settings.ContractPricing?.Enabled == true;

    private string LocalizeError(string code) => ErpErrorMessages.Describe(T, code);
    // Display the original validation constraints without revalidating or exposing input.
    private void LocalizeConnectionErrors()
    {
        foreach (var entry in ModelState.Where(x => x.Value.Errors.Count > 0))
        {
            var property = typeof(ConnectionModel).GetProperty(entry.Key);
            var range = property?.GetCustomAttributes(typeof(RangeAttribute), true).OfType<RangeAttribute>().FirstOrDefault();
            var length = property?.GetCustomAttributes(typeof(MaxLengthAttribute), true).OfType<MaxLengthAttribute>().FirstOrDefault();
            var required = property?.IsDefined(typeof(RequiredAttribute), true) == true;
            var message = required && string.IsNullOrWhiteSpace(entry.Value.AttemptedValue)
                ? T("Plugins.ERP.Validation.Required").ToString()
                : range != null
                    ? T("Plugins.ERP.Validation.Range", range.Minimum, range.Maximum).ToString()
                    : length != null
                        ? T("Plugins.ERP.Validation.MaxLength", length.Length).ToString()
                        : T("Plugins.ERP.Validation.InvalidValue").ToString();

            for (int i = 0; i < entry.Value.Errors.Count; i++)
                entry.Value.Errors[i] = new ModelError(message);
        }
    }

}
