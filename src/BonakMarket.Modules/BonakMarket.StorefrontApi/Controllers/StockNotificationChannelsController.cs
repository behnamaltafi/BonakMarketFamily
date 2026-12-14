using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Localization;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Additive channel selection for the existing native stock subscription resource.</summary>
[Route("api/storefront/v1/stock-subscriptions/{productId:int}/channel")]
[StorefrontPermission(StorefrontPermissions.StockSubscriptions)]
[StorefrontPermission(StorefrontPermissions.Notifications)]
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class StockNotificationChannelsController(StockNotificationChannelFacade channels,
    CustomerSettings settings, ILocalizationService localization) : StorefrontController
{
    /// <summary>Reads the existing request and available channel choices.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(StockNotificationChannelStateDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 403)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    public async Task<ActionResult<StockNotificationChannelStateDto>> Get(int productId, CancellationToken ct)
    {
        if (settings.HideBackInStockSubscriptionsTab)
        {
            return Failure(403, "stock_subscriptions_disabled");
        }

        var (status, state) = await channels.GetAsync(productId, ct);
        if (status != StockChannelSelectionStatus.Success)
        {
            return Failure(status);
        }

        return Ok(state);
    }

    /// <summary>Creates or replaces one explicit channel. Delete by subscription ID to cancel.</summary>
    [HttpPut]
    [ProducesResponseType(typeof(StockSubscriptionChannelDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400)]
    [ProducesResponseType(typeof(ProblemDetails), 403)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    [ProducesResponseType(typeof(ProblemDetails), 422)]
    public async Task<ActionResult<StockSubscriptionChannelDto>> Set(int productId,
        [FromBody] StockSubscriptionChannelRequest input, CancellationToken ct)
    {
        if (settings.HideBackInStockSubscriptionsTab)
        {
            return Failure(403, "stock_subscriptions_disabled");
        }

        if (!StockNotificationChannelFacade.TryChannel(input?.Channel, out var channel))
        {
            return Failure(400, "stock_channel_invalid");
        }

        var (status, subscription) = await channels.SetAsync(productId, channel, ct);
        if (status != StockChannelSelectionStatus.Success)
        {
            return Failure(status);
        }

        return Ok(subscription);
    }

    private ObjectResult Failure(StockChannelSelectionStatus status) => status switch
    {
        StockChannelSelectionStatus.Unavailable => Failure(403, "stock_channel_unavailable"),
        StockChannelSelectionStatus.NotFound => Failure(404, "product_not_found"),
        StockChannelSelectionStatus.NotEligible => Failure(422, "subscription_not_allowed"),
        StockChannelSelectionStatus.LimitReached => Failure(422, "stock_subscription_limit"),
        StockChannelSelectionStatus.Conflict => Failure(409, "stock_subscription_conflict"),
        StockChannelSelectionStatus.EmailRequired => Failure(422, "email_required_for_stock_notification"),
        StockChannelSelectionStatus.VerifiedPhoneRequired => Failure(422, "stock_verified_phone_required"),
        _ => Failure(409, "stock_subscription_conflict")
    };

    private ObjectResult Failure(int status, string code)
        => Problem(statusCode: status, title: code,
            detail: localization.GetResource("Plugins.StorefrontApi.StockNotificationChannels." + code));
}
