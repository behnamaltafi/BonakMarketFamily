using System;
using System.Data.Common;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Autofac;
using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Security;
using BonakMarket.Engine;
using BonakMarket.Search.Elasticsearch.Admin;
using BonakMarket.Search.Elasticsearch.Configuration;
using BonakMarket.Search.Elasticsearch.Indexing.Rebuild;
using BonakMarket.Search.Elasticsearch.Models;
using BonakMarket.Search.Elasticsearch.Search.Synonyms;
using BonakMarket.Search.Elasticsearch.Search.Storefront;
using BonakMarket.Search.Elasticsearch.Security;
using BonakMarket.Web.Controllers;

namespace BonakMarket.Search.Elasticsearch.Controllers;

/// <summary>Tenant-wide, permission-protected administration of the optional search provider.</summary>
public sealed class ElasticsearchAdminController(ILifetimeScopeAccessor scopeAccessor, IPermissionService permissions) : AdminController
{
    private const string Root = "Plugins.Search.Elasticsearch.";

    [HttpGet, Permission(ElasticsearchPermissions.Read)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        await using var scope = scopeAccessor.CreateLifetimeScope();
        SearchAdminDashboardModel model;
        try { model = await scope.Resolve<SearchAdminService>().ReadDashboardAsync(ct); }
        catch (Exception ex) when (IsExpected(ex))
        {
            NotifyError(T(Root + "OperationFailed").Value);
            return View(new SearchAdminDashboardModel { Settings = new() });
        }
        model.CanConfigure = await permissions.AuthorizeAsync(ElasticsearchPermissions.Configure);
        model.CanOperate = await permissions.AuthorizeAsync(ElasticsearchPermissions.Operate);
        return View(model);
    }

    [HttpGet, Permission(ElasticsearchPermissions.Configure)]
    public async Task<IActionResult> Configure()
    {
        await using var scope = scopeAccessor.CreateLifetimeScope();
        var model = await scope.Resolve<BonakMarket.Core.Configuration.ISettingFactory>()
            .LoadSettingsAsync<BonakMarket.Search.Elasticsearch.Configuration.ElasticsearchSearchSettings>(0);
        return View(SearchAdminService.Map(model));
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Configure)]
    public async Task<IActionResult> Configure(SearchAdminSettingsModel model)
    {
        if (model == null)
            return BadRequest();
        if (!SearchReconciliationSchedule.IsValid(model.ReconciliationIntervalHours, model.ReconciliationMaxEvidenceAgeHours))
            ModelState.AddModelError("", T(Root + "InvalidReconciliationSchedule").Value);

        if (!ModelState.IsValid || (model.ReconciliationEnabled && !model.IncrementalProcessingEnabled))
        {
            ModelState.AddModelError("", T(Root + "InvalidSettings").Value);
            return View(model);
        }
        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            await scope.Resolve<SearchAdminService>().SaveSettingsAsync(model);
            NotifySuccess(T("Admin.Common.DataSuccessfullySaved").Value);
            return RedirectToAction(nameof(Configure));
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ModelState.AddModelError("", T(Root + "OperationFailed").Value);
            return View(model);
        }
    }

    /// <summary>Explicitly enable or disable optional customer search after deployment approval.</summary>
    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Configure)]
    public async Task<IActionResult> SetCustomerRouting(bool enabled, bool confirm, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirm)
            return BadRequest();
        if (!await permissions.AuthorizeAsync(ElasticsearchPermissions.Operate))
            return Forbid();

        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            bool changed = await scope.Resolve<SearchAdminService>().SetCustomerRoutingAsync(enabled, ct);
            if (changed)
                NotifySuccess(T(Root + (enabled ? "CustomerRoutingArmed" : "CustomerRoutingDisarmed")).Value);
            else
                NotifyWarning(T(Root + "ReadinessBlocked").Value);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ct.ThrowIfCancellationRequested();
            NotifyError(T(Root + "OperationFailed").Value);
        }

        return RedirectToAction(nameof(Index));
    }

    /// <summary>Inspect the confirmed alias and synchronization evidence without enabling customer search.</summary>
    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> CheckReadiness(CancellationToken ct)
    {
        await using var scope = scopeAccessor.CreateLifetimeScope();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            var generation = await scope.Resolve<ActiveProductGenerationSelector>().InspectAsync(null, budget.Token);
            ct.ThrowIfCancellationRequested();
            budget.Token.ThrowIfCancellationRequested();
            NotifyInfo(T(Root + (generation == null ? "ReadinessBlocked" : "ReadinessEvidenceFound")).Value);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            NotifyWarning(T(Root + "ReadinessBlocked").Value);
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            ct.ThrowIfCancellationRequested();
            NotifyWarning(T(Root + "ReadinessBlocked").Value);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> Probe(CancellationToken ct)
    {
        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            var state = await scope.Resolve<SearchAdminService>().CheckAsync(ct);
            NotifyInfo(T(Root + "Connectivity." + state).Value);
        }
        catch (Exception ex) when (IsExpected(ex)) { NotifyError(T(Root + "OperationFailed").Value); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> Start(CancellationToken ct)
    {
        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            await scope.Resolve<SearchBuildCoordinator>().StartAsync(1, 0, ct);
            NotifySuccess(T(Root + "OperationSucceeded").Value);
        }
        catch (Exception ex) when (IsExpected(ex)) { NotifyError(T(Root + "OperationFailed").Value); }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Reserve a fresh concrete generation without removing the old index.</summary>
    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> Rebuild(Guid generationId, bool confirm, CancellationToken ct)
    {
        if (!ModelState.IsValid || generationId == Guid.Empty || !confirm)
            return BadRequest();

        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            await scope.Resolve<SearchBuildCoordinator>().StartAsync(1, 0, ct, generationId);
            NotifySuccess(T(Root + "OperationSucceeded").Value);
        }
        catch (Exception ex) when (IsExpected(ex)) { NotifyError(T(Root + "OperationFailed").Value); }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Publish or reverse an explicitly selected, validated generation.</summary>
    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> PublishGeneration(Guid generationId, long sourceVersion,
        Guid targetGenerationId, bool confirm, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirm || generationId == Guid.Empty ||
            targetGenerationId == Guid.Empty || sourceVersion <= 0)
            return BadRequest();

        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            await scope.Resolve<SearchPublicationCoordinator>()
                .PublishAsync(generationId, sourceVersion, targetGenerationId, ct);
            NotifySuccess(T(Root + "OperationSucceeded").Value);
        }
        catch (Exception ex) when (IsExpected(ex)) { NotifyError(T(Root + "OperationFailed").Value); }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Resolve an undispatched or positively confirmed publication without resending it.</summary>
    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> RecoverPublication(Guid operationId, bool confirm, CancellationToken ct)
    {
        if (!ModelState.IsValid || !confirm || operationId == Guid.Empty)
            return BadRequest();

        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            await scope.Resolve<SearchPublicationCoordinator>().RecoverAsync(operationId, ct);
            NotifySuccess(T(Root + "OperationSucceeded").Value);
        }
        catch (Exception ex) when (IsExpected(ex)) { NotifyError(T(Root + "OperationFailed").Value); }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> ChangeBuild(Guid generationId, string command, bool confirm, CancellationToken ct)
    {
        if (!ModelState.IsValid || generationId == Guid.Empty ||
            (command != "pause" && command != "resume" && (command != "cancel" || !confirm)))
            return BadRequest();

        await using var scope = scopeAccessor.CreateLifetimeScope();
        try
        {
            var store = scope.Resolve<SearchBuildStore>();
            var changed = command == "cancel"
                ? await store.CancelAsync(generationId, ct)
                : await store.SetPausedAsync(generationId, command == "pause", ct);
            if (changed) NotifySuccess(T(Root + "OperationSucceeded").Value);
            else NotifyWarning(T(Root + "OperationFailed").Value);
        }
        catch (Exception ex) when (IsExpected(ex)) { NotifyError(T(Root + "OperationFailed").Value); }
        return RedirectToAction(nameof(Index));
    }

    [HttpGet, Permission(ElasticsearchPermissions.Configure)]
    public async Task<IActionResult> Synonyms(int storeId, int languageId, CancellationToken ct)
    {
        var model = new SynonymEditorModel { StoreId = storeId, LanguageId = languageId };
        await using var scope = scopeAccessor.CreateLifetimeScope();
        (model.Stores, model.Languages) = await scope.Resolve<SearchAdminService>().ChoicesAsync(ct);
        if (storeId > 0 && languageId > 0)
        {
            var document = await scope.Resolve<SynonymStore>().ReadEditorAsync(storeId, languageId, ct);
            if (document == null) ModelState.AddModelError("", T(Root + "InvalidScope").Value);
            else
            {
                model.Loaded = true;
                model.Revision = document.Revision;
                model.Enabled = document.Enabled;
                model.RulesText = SynonymEditorParser.Format(document.Rules);
            }
        }
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Configure)]
    [RequestSizeLimit(512 * 1024)]
    public async Task<IActionResult> Synonyms(SynonymEditorModel model, string command, CancellationToken ct)
    {
        if (model == null || (command != "preview" && command != "publish"))
            return BadRequest();

        // Resolve the actor in the authorized request scope, not from posted fields.
        var actor = Services.WorkContext.CurrentCustomer;
        await using var scope = scopeAccessor.CreateLifetimeScope();
        var service = scope.Resolve<SearchAdminService>();
        (model.Stores, model.Languages) = await service.ChoicesAsync(ct);
        var store = scope.Resolve<SynonymStore>();
        model.PreviewValid = false;
        model.Loaded = true;
        try
        {
            var current = await store.ReadEditorAsync(model.StoreId, model.LanguageId, ct);
            if (current == null || current.Revision != model.Revision)
            {
                model.Loaded = false;
                ModelState.AddModelError("", T(Root + "InvalidScope").Value);
            }
            else if (!ModelState.IsValid || !SynonymEditorParser.TryParse(model, out var rules))
                ModelState.AddModelError("", T(Root + "InvalidRules").Value);
            else if (command == "preview")
            {
                model.PreviewValid = true;
            }
            else if (command == "publish")
            {
                await store.PublishAsync(model.StoreId, model.LanguageId, model.Revision, model.Enabled, rules, actor, ct);
                NotifySuccess(T("Admin.Common.DataSuccessfullySaved").Value);
                return RedirectToAction(nameof(Synonyms), new { storeId = model.StoreId, languageId = model.LanguageId });
            }
            else return BadRequest();
        }
        catch (Exception ex) when (IsExpected(ex)) { ModelState.AddModelError("", T(Root + "OperationFailed").Value); }
        return View(model);
    }

    [HttpGet, Permission(ElasticsearchPermissions.Operate)]
    public async Task<IActionResult> Test(CancellationToken ct)
    {
        await using var scope = scopeAccessor.CreateLifetimeScope();
        var model = new SearchDiagnosticModel();
        (model.Stores, model.Languages) = await scope.Resolve<SearchAdminService>().ChoicesAsync(ct);
        return View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(ElasticsearchPermissions.Operate)]
    [RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Test(SearchDiagnosticModel model, CancellationToken ct)
    {
        if (model == null)
            return BadRequest();
        await using var scope = scopeAccessor.CreateLifetimeScope();
        var service = scope.Resolve<SearchAdminService>();
        (model.Stores, model.Languages) = await service.ChoicesAsync(ct);
        // Never reflect posted result fields back into diagnostics.
        model.Status = "Unsupported";
        model.Total = 0;
        model.ProductIds = null;
        model.Scores = null;
        if (ModelState.IsValid)
        {
            try { await service.RunDiagnosticAsync(model, ct); }
            catch (Exception ex) when (IsExpected(ex)) { model.Status = "Unavailable"; }
        }
        return View(model);
    }

    private static bool IsExpected(Exception ex) =>
        ex is ArgumentException or InvalidOperationException or DbException or HttpRequestException or TimeoutException;
}
