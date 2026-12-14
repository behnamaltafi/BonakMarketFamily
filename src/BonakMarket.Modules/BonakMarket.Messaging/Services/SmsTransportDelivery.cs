using Microsoft.Extensions.Logging;
using BonakMarket.Core.Messaging;
using BonakMarket.Messaging.Monitoring;

namespace BonakMarket.Messaging.Services;

// Shared post-fence external boundary. A provider failure never reopens the
// already committed review disposition.
internal static class SmsTransportDelivery
{
    internal static async Task<bool> SendAsync(ISmsSender sender, SmsSendRequest request, SmsDispatchFence fence,
        int id, Guid owner, string destination, ILogger logger, CancellationToken ct)
    {
        try
        {
            var result = await sender.SendAsync(request, ct);
            if (result == null || string.IsNullOrWhiteSpace(result.Provider) ||
                string.IsNullOrWhiteSpace(result.MessageId))
            {
                MessagingMetrics.SmsOutcome(destination, "requires_review");
                return true;
            }

            using var finalize = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            bool accepted = await fence.AcceptAsync(id, owner, finalize.Token, destination);
            MessagingMetrics.SmsOutcome(destination, accepted ? "accepted" : "requires_review");
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning("SMS requires reconciliation. Row={RowId}; ErrorType={ErrorType}", id, ex.GetType().Name);
            MessagingMetrics.SmsOutcome(destination, "requires_review");
            return true;
        }
    }
}
