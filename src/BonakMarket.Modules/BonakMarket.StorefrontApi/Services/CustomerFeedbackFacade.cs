using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

/// <summary>Maps the shared feedback lifecycle to customer-only transport models.</summary>
public sealed class CustomerFeedbackFacade(CustomerFeedbackService service, StorefrontRequestContext request)
{
    public async Task<PageDto<FeedbackSummaryDto>> ListAsync(FeedbackSearchRequest filter, CancellationToken ct)
    {
        var page = await service.ListAsync(request.Customer, request.StoreId, false, filter.Page - 1, filter.PageSize,
            (CustomerFeedbackStatus?)filter.Status, orderId: filter.OrderId, ct: ct);
        return NativePaging.Map(page, page.Select(Map).ToList());
    }

    public async Task<FeedbackDetailDto> GetAsync(int id, PageRequest page, CancellationToken ct)
    {
        var detail = await service.GetAsync(request.Customer, request.StoreId, false, id, page.Page - 1, page.PageSize, ct);
        return new(Map(detail.Feedback), NativePaging.Map(detail.Messages, detail.Messages.Select(x =>
            new FeedbackMessageDto(x.Id, x.IsStaff, x.Message, x.CreatedOnUtc)).ToList()));
    }

    public async Task<FeedbackSummaryDto> CreateAsync(FeedbackCreateRequest input, CancellationToken ct) =>
        Map(await service.CreateAsync(request.Customer, request.StoreId, input.RequestKey, input.Subject,
            (CustomerFeedbackType)input.Type, input.OrderId, input.Message, ct));

    public async Task<FeedbackSummaryDto> ReplyAsync(int id, FeedbackReplyRequest input, CancellationToken ct) =>
        Map(await service.ReplyAsync(request.Customer, request.StoreId, false, id, input.Revision, input.Message, ct));

    public async Task<FeedbackSummaryDto> SetClosedAsync(int id, FeedbackStateRequest input, bool closed, CancellationToken ct) =>
        Map(await service.SetClosedAsync(request.Customer, request.StoreId, false, id, input.Revision, closed, ct));

    private static FeedbackSummaryDto Map(CustomerFeedback x) =>
        new(x.Id, x.Subject, (int)x.Type, (int)x.Status, x.OrderId, x.Revision, x.CreatedOnUtc, x.UpdatedOnUtc, x.ClosedOnUtc);
}
