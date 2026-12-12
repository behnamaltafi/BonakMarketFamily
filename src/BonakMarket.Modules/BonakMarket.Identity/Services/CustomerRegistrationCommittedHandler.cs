using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Logging;
using BonakMarket.Core.Localization;
using BonakMarket.Identity.Contracts;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Identity.Services;

/// <summary>Transactional native activity subscriber for the durable registration fact.</summary>
public sealed class CustomerRegistrationCommittedHandler(SmartDbContext db, IActivityLogger activity,
    ILocalizationService localization) : IMessageHandler<CustomerRegistrationCommittedMessage>
{
    public const string ConsumerName = "identity.registration-activity";

    public async Task HandleAsync(CustomerRegistrationCommittedMessage message, MessageEnvelope envelope, CancellationToken ct)
    {
        if (message == null || !message.MatchesEnvelope(envelope))
        {
            throw new PermanentMessageException();
        }
        if (db.Database.CurrentTransaction == null)
        {
            throw new InvalidOperationException("Registration activity requires the local inbox transaction.");
        }

        // Do not resurrect or disclose a customer deleted/anonymized before delivery.
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == message.CustomerId && x.CustomerGuid == message.CustomerGuid &&
                !x.Deleted && !x.IsSystemAccount, ct);
        if (customer == null)
        {
            return;
        }

        // Reuse the native activity type, its enabled policy and scoped persistence.
        // The inbox processor commits the activity and Processed together.
        activity.LogActivity(KnownActivityLogTypes.AddNewCustomer,
            localization.GetResource("ActivityLog.AddNewCustomer"), customer, customer.Id);
    }
}
