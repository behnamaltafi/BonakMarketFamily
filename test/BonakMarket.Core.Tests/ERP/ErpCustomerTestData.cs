using BonakMarket.ERP.Contracts;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Providers.Varanegar;
using BonakMarket.ERP.Services;

namespace BonakMarket.Core.Tests.ERP;

internal static class ErpCustomerTestData
{
    internal const string Mobile = "09120000000";
    // Synthetic checksum-valid value, not taken from a real customer.
    internal const string NationalCode = "0123456789";

    internal static ErpConnection Connection(bool writes = false) => new()
    {
        CompanyCode = "test-company",
        SourceCode = "test-source",
        Code = "test-connection",
        Name = "Synthetic ERP",
        Provider = "Varanegar",
        BaseUrl = "https://erp.example.test/thirdparty/",
        Enabled = true,
        AuthenticationType = "None",
        ProviderSettingsJson = ErpSettingsJson.Write(new VaranegarSettings { EnableCustomerWrites = writes })
    };

    internal static ErpCustomerWriteRequest WriteRequest() => new()
    {
        ReferenceCode = "TEST-CUSTOMER-1",
        FirstName = "Test",
        LastName = "Customer",
        StoreName = "Test store",
        TypeName = "Test type",
        RegistrationTypeName = "Test registration",
        CategoryName = "Test category",
        ActivityName = "Test activity",
        LevelName = "Test level",
        CityName = "Test city",
        Mobile = Mobile,
        NationalCode = NationalCode
    };
}
