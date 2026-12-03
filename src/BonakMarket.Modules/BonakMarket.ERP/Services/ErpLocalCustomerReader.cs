using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;

namespace BonakMarket.ERP.Services;

/// <summary>Reads native customer data through the optional verified-phone bridge.</summary>
public sealed class ErpLocalCustomerReader(SmartDbContext db, IEnumerable<IStorefrontSmsProfileService> profiles)
{
    internal async Task<ErpLocalCustomerIdentity> ReadAsync(int customerId, CancellationToken ct)
    {
        var customer = await db.Customers.IncludeCustomerRoles().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == customerId, ct);
        if (customer == null || !customer.Active || customer.Deleted || customer.IsSystemAccount || !customer.IsRegistered() || customer.IsAdmin() || customer.IsSuperAdmin())
            throw new ErpIntegrationException("local_customer_ineligible");

        var available = profiles.Take(2).ToArray();
        if (available.Length != 1) throw new ErpIntegrationException("verified_phone_service_unavailable");
        var profile = available[0];
        var phone = await profile.GetVerifiedPhoneAsync(customerId, ct);
        if (string.IsNullOrWhiteSpace(phone))
            throw new ErpIntegrationException("verified_phone_required");

        return new ErpLocalCustomerIdentity(customer.Id, phone, customer.NationalCode, customer.FirstName, customer.LastName,
            await profile.IsProfileIncompleteAsync(customerId, ct), customer.Email, customer.Company, customer.GuildId);
    }
}
