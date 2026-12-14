using Microsoft.AspNetCore.Mvc;
using BonakMarket.Core.Localization;
using BonakMarket.Core.Messaging;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Security;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Controllers;

/// <summary>Customer-controlled preferences, independent of the historical notification feed.</summary>
[Route("api/storefront/v1/notifications/preferences")]
[StorefrontPermission(StorefrontPermissions.Notifications)]
[StorefrontPermission(StorefrontPermissions.Orders)]
public sealed class NotificationPreferencesController(CustomerNotificationPreferenceFacade preferences,
    ILocalizationService localization) : StorefrontController
{
    /// <summary>Reads the supported rules and their stored and administrator-allowed states.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(NotificationPreferencesDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 403)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    public async Task<ActionResult<NotificationPreferencesDto>> Get(CancellationToken ct)
    {
        try
        {
            var rule = await preferences.GetOrderStatusAsync(ct);
            if (rule == null)
            {
                return Failure(403, "permission_denied");
            }

            var sms = await preferences.GetOrderSmsAsync(ct);
            if (sms == null)
            {
                return Failure(403, "permission_denied");
            }

            return Ok(new NotificationPreferencesDto([rule, sms]));
        }
        catch (CustomerNotificationPreferenceConflictException)
        {
            return Failure(409, "notification_preference_conflict");
        }
    }

    /// <summary>Replaces one supported rule using an explicit boolean; existing history is retained.</summary>
    [HttpPut("{category}/{channel}")]
    [ProducesResponseType(typeof(NotificationPreferenceDto), 200)]
    [ProducesResponseType(typeof(ProblemDetails), 400)]
    [ProducesResponseType(typeof(ProblemDetails), 403)]
    [ProducesResponseType(typeof(ProblemDetails), 404)]
    [ProducesResponseType(typeof(ProblemDetails), 409)]
    public async Task<ActionResult<NotificationPreferenceDto>> Set(string category, string channel,
        [FromBody] NotificationPreferenceRequest input, CancellationToken ct)
    {
        if (!CustomerNotificationPreferenceFacade.Supports(category, channel))
        {
            return Failure(404, "notification_preference_not_found");
        }

        if (input?.Enabled is not bool enabled)
        {
            return Failure(400, "notification_preference_enabled_required");
        }

        try
        {
            var rule = string.Equals(channel, "sms", StringComparison.Ordinal)
                ? await preferences.SetOrderSmsAsync(enabled, ct)
                : await preferences.SetOrderStatusAsync(enabled, ct);
            if (rule == null)
            {
                return Failure(403, "permission_denied");
            }

            return Ok(rule);
        }
        catch (CustomerNotificationPreferenceConflictException)
        {
            return Failure(409, "notification_preference_conflict");
        }
    }

    private ObjectResult Failure(int status, string code)
        => Problem(statusCode: status, title: code,
            detail: localization.GetResource("Plugins.StorefrontApi.NotificationPreferences." + code));
}
