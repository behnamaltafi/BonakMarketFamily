using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Authenticated private conversations with store support.</summary>
[Route("api/storefront/v1/me/feedbacks")]
[StorefrontPermission(StorefrontPermissions.Feedback)]
public sealed class FeedbackController(CustomerFeedbackFacade feedback) : StorefrontController
{
    [HttpGet]
    public Task<ActionResult<PageDto<FeedbackSummaryDto>>> List([FromQuery] FeedbackSearchRequest filter, CancellationToken ct) =>
        ExecuteAsync(() => feedback.ListAsync(filter, ct));

    [HttpGet("{id:int}")]
    public Task<ActionResult<FeedbackDetailDto>> Get(int id, [FromQuery] PageRequest page, CancellationToken ct) =>
        ExecuteAsync(() => feedback.GetAsync(id, page, ct));

    [HttpPost]
    [ProducesResponseType(typeof(FeedbackSummaryDto), 201)]
    public Task<ActionResult<FeedbackSummaryDto>> Create([FromBody] FeedbackCreateRequest input, CancellationToken ct) =>
        ExecuteAsync(() => feedback.CreateAsync(input, ct), 201);

    [HttpPost("{id:int}/messages")]
    public Task<ActionResult<FeedbackSummaryDto>> Reply(int id, [FromBody] FeedbackReplyRequest input, CancellationToken ct) =>
        ExecuteAsync(() => feedback.ReplyAsync(id, input, ct));

    [HttpPost("{id:int}/close")]
    public Task<ActionResult<FeedbackSummaryDto>> Close(int id, [FromBody] FeedbackStateRequest input, CancellationToken ct) =>
        ExecuteAsync(() => feedback.SetClosedAsync(id, input, true, ct));

    [HttpPost("{id:int}/reopen")]
    public Task<ActionResult<FeedbackSummaryDto>> Reopen(int id, [FromBody] FeedbackStateRequest input, CancellationToken ct) =>
        ExecuteAsync(() => feedback.SetClosedAsync(id, input, false, ct));

    private async Task<ActionResult<T>> ExecuteAsync<T>(Func<Task<T>> execute, int status = 200)
    {
        try
        {
            return StatusCode(status, await execute());
        }
        catch (CustomerFeedbackException ex)
        {
            return ex.Error switch
            {
                CustomerFeedbackError.AccessDenied => Error(403, "permission_denied"),
                CustomerFeedbackError.NotFound => Error(404, "feedback_not_found"),
                CustomerFeedbackError.InvalidInput => Error(422, "invalid_feedback"),
                CustomerFeedbackError.Closed => Error(409, "feedback_closed"),
                CustomerFeedbackError.Conflict => Error(409, "feedback_conflict"),
                _ => throw new InvalidOperationException("Unknown feedback error.", ex)
            };
        }
    }
}
