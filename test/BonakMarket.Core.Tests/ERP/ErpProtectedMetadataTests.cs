using Microsoft.AspNetCore.DataProtection;
using BonakMarket.ERP.Services;
using NUnit.Framework;

namespace BonakMarket.Core.Tests.ERP;

[TestFixture]
public sealed class ErpProtectedMetadataTests
{
    [Test]
    public void Metadata_is_confidential_and_bound_to_entity_and_purpose()
    {
        var protection = new ErpProtectedMetadata(new EphemeralDataProtectionProvider());
        const string value = "synthetic-private-rate";
        var encrypted = protection.Protect(ErpProtectedMetadata.PricesPurpose, 42, value);
        Assert.That(encrypted, Does.Not.Contain(value));
        Assert.That(protection.Read<string>(ErpProtectedMetadata.PricesPurpose, 42, encrypted), Is.EqualTo(value));
        Assert.Throws<ErpIntegrationException>(() => protection.Read<string>(ErpProtectedMetadata.PricesPurpose, 43, encrypted));
        Assert.Throws<ErpIntegrationException>(() => protection.Read<string>(ErpProtectedMetadata.SalesPurpose, 42, encrypted));
        Assert.Throws<ErpIntegrationException>(() => protection.Read<string>(ErpProtectedMetadata.PricesPurpose, 42, "\"synthetic-private-rate\""));
        var changed = encrypted[..(encrypted.Length / 2)] + (encrypted[encrypted.Length / 2] == 'A' ? 'B' : 'A') + encrypted[(encrypted.Length / 2 + 1)..];
        Assert.Throws<ErpIntegrationException>(() => protection.Read<string>(ErpProtectedMetadata.PricesPurpose, 42, changed));
    }
}
