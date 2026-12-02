using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;

namespace BonakMarket.ERP.Services;

// Use the existing optional Core bridge to the Identity module. Never trust a profile phone.
internal sealed class ErpLocalCustomerReader(SmartDbContext db, IEnumerable<IStorefrontSmsProfileService> profiles)
{
    internal async Task<ErpLocalCustomerIdentity> ReadAsync(int customerId, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().IncludeCustomerRoles()
            .SingleOrDefaultAsync(x => x.Id == customerId, ct);
        if (customer == null || !customer.Active || customer.Deleted || customer.IsSystemAccount || !customer.IsRegistered() || customer.IsAdmin())
            throw new ErpIntegrationException("local_customer_ineligible");

        var profile = profiles.SingleOrDefault() ?? throw new ErpIntegrationException("verified_phone_service_unavailable");
        var phone = await profile.GetVerifiedPhoneAsync(customerId, ct);
        if (string.IsNullOrWhiteSpace(phone))
            throw new ErpIntegrationException("verified_phone_required");

        return new ErpLocalCustomerIdentity(customer.Id, phone, customer.NationalCode, customer.FirstName, customer.LastName,
            await profile.IsProfileIncompleteAsync(customerId, ct));
    }
}
