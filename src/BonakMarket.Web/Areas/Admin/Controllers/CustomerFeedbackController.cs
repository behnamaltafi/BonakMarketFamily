using Microsoft.AspNetCore.Mvc;
using BonakMarket.Web.Controllers;
using BonakMarket.Admin.Models.Customers;
using BonakMarket.Core.Messaging;
using BonakMarket.Core.Security;

namespace BonakMarket.Admin.Controllers;

/// <summary>Native admin queue for private customer support.</summary>
public sealed class CustomerFeedbackController(CustomerFeedbackService feedback) : AdminController
{
    private const int PageSize = 20;

    [HttpGet, Permission(Permissions.Customer.Feedback.Read)]
    public async Task<IActionResult> List(int page = 1, CustomerFeedbackStatus? status = null,
        int? customerId = null, int? orderId = null, CancellationToken ct = default)
    {
        if (Services.WorkContext.CurrentImpersonator != null)
        {
            return Forbid();
        }
        if (!ModelState.IsValid || page < 1 || page > 10000 || (status.HasValue && !Enum.IsDefined(status.Value)) ||
            customerId is <= 0 || orderId is <= 0)
        {
            return BadRequest();
        }

        int store = Services.StoreContext.CurrentStore.Id;
        try
        {
            var rows = await feedback.ListAsync(Services.WorkContext.CurrentCustomer, store, true, page - 1, PageSize,
                status, customerId, orderId, ct);
            return View(new FeedbackAdminListModel(store, status, customerId, orderId, rows.Select(Map).ToList(),
                page, rows.TotalPages));
        }
        catch (CustomerFeedbackException ex)
        {
            return Failure(ex);
        }
    }

    [HttpGet, Permission(Permissions.Customer.Feedback.Read)]
    public async Task<IActionResult> Detail(int id, int page = 1, CancellationToken ct = default)
    {
        if (Services.WorkContext.CurrentImpersonator != null)
        {
            return Forbid();
        }
        if (!ModelState.IsValid || page < 1 || page > 10000)
        {
            return BadRequest();
        }

        try
        {
            var detail = await feedback.GetAsync(Services.WorkContext.CurrentCustomer, Services.StoreContext.CurrentStore.Id,
                true, id, page - 1, PageSize, ct);
            var messages = detail.Messages.Select(x => new FeedbackAdminMessage(x.SenderId, x.IsStaff, x.Message,
                Services.DateTimeHelper.ConvertToUserTime(x.CreatedOnUtc, DateTimeKind.Utc))).ToList();
            var canUpdate = await Services.Permissions.AuthorizeAsync(Permissions.Customer.Feedback.Update);
            return View(new FeedbackAdminDetailModel(Map(detail.Feedback), messages, page, detail.Messages.TotalPages, canUpdate));
        }
        catch (CustomerFeedbackException ex)
        {
            return Failure(ex);
        }
    }

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Customer.Feedback.Update)]
    public Task<IActionResult> Reply(int id, FeedbackAdminReplyModel model, CancellationToken ct) =>
        WriteAsync(id, () => feedback.ReplyAsync(Services.WorkContext.CurrentCustomer, Services.StoreContext.CurrentStore.Id,
            true, id, model.Revision, model.Message, ct));

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Customer.Feedback.Update)]
    public Task<IActionResult> Close(int id, int revision, CancellationToken ct) =>
        WriteAsync(id, () => feedback.SetClosedAsync(Services.WorkContext.CurrentCustomer, Services.StoreContext.CurrentStore.Id,
            true, id, revision, true, ct));

    [HttpPost, ValidateAntiForgeryToken, Permission(Permissions.Customer.Feedback.Update)]
    public Task<IActionResult> Reopen(int id, int revision, CancellationToken ct) =>
        WriteAsync(id, () => feedback.SetClosedAsync(Services.WorkContext.CurrentCustomer, Services.StoreContext.CurrentStore.Id,
            true, id, revision, false, ct));

    private async Task<IActionResult> WriteAsync(int id, Func<Task<CustomerFeedback>> write)
    {
        if (Services.WorkContext.CurrentImpersonator != null)
        {
            return Forbid();
        }
        if (!ModelState.IsValid)
        {
            NotifyError(T("Admin.CustomerFeedback.Error.InvalidInput"));
            return RedirectToAction(nameof(Detail), new { id });
        }
        try
        {
            await write();
            return RedirectToAction(nameof(Detail), new { id });
        }
        catch (CustomerFeedbackException ex)
        {
            if (ex.Error is CustomerFeedbackError.AccessDenied or CustomerFeedbackError.NotFound)
            {
                return Failure(ex);
            }
            NotifyError(T("Admin.CustomerFeedback.Error." + ex.Error));
            return RedirectToAction(nameof(Detail), new { id });
        }
    }

    private IActionResult Failure(CustomerFeedbackException ex) => ex.Error switch
    {
        CustomerFeedbackError.AccessDenied => Forbid(),
        CustomerFeedbackError.NotFound => NotFound(),
        CustomerFeedbackError.InvalidInput => BadRequest(),
        _ => Conflict()
    };

    private FeedbackAdminRow Map(CustomerFeedback x) => new(x.Id, x.CustomerId, x.OrderId, x.Subject, x.Type, x.Status,
        x.Revision, Services.DateTimeHelper.ConvertToUserTime(x.UpdatedOnUtc, DateTimeKind.Utc));
}
