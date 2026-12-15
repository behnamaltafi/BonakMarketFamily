#nullable enable
using Microsoft.EntityFrameworkCore;
using BonakMarket.Core.Common;
using BonakMarket.Core.Common.Services;
using BonakMarket.Core.Data;
using BonakMarket.Core.Identity;
using BonakMarket.StorefrontApi.Security;

namespace BonakMarket.StorefrontApi.Services;

public sealed class CheckoutAddressChecks(SmartDbContext db, StorefrontRequestContext request, IAddressService addresses)
{
    internal Task<Address?> OwnedAddress(int id, CancellationToken ct) =>
        db.Customers.AsNoTracking().Where(x => x.Id == request.Customer.Id).SelectMany(x => x.Addresses)
            .Include(x => x.Country).Include(x => x.StateProvince).FirstOrDefaultAsync(x => x.Id == id, ct);

    internal async Task<bool> ValidAddress(Address address, bool forShipping) =>
        address.Country?.TwoLetterIsoCode == "IR" && address.Country.Published &&
        (forShipping ? address.Country.AllowsShipping : address.Country.AllowsBilling) &&
        await addresses.IsAddressValidAsync(address);

    internal static string? AddressFingerprint(Address? address) => address == null ? null :
        CartSnapshotRevision.Create(new { address.Id, address.CountryId, address.StateProvinceId, address.City, address.CityId, address.Latitude, address.Longitude,
            address.Address1, address.Address2, address.ZipPostalCode, address.PhoneNumber, address.FirstName,
            address.LastName, address.Email, address.Company, address.FaxNumber, address.Salutation, address.Title });

    internal async Task<bool> AddressesCurrent(CheckoutDraft draft, CancellationToken ct)
    {
        if (draft.BillingAddressId.HasValue)
        {
            if (!await IsCurrentAsync(draft.BillingAddressId.Value, draft.BillingFingerprint, false, ct))
                return false;
        }
        if (draft.ShippingAddressId.HasValue)
        {
            if (!await IsCurrentAsync(draft.ShippingAddressId.Value, draft.ShippingFingerprint, true, ct))
                return false;
        }
        return true;
    }

    private async Task<bool> IsCurrentAsync(int id, string? fingerprint, bool forShipping, CancellationToken ct)
    {
        var address = await OwnedAddress(id, ct);
        return address != null && AddressFingerprint(address) == fingerprint && await ValidAddress(address, forShipping);
    }
}
