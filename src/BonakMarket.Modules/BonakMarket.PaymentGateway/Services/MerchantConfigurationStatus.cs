namespace BonakMarket.PaymentGateway.Services;

internal enum MerchantConfigurationStatus
{
    Saved,
    InvalidCredential,
    StaleConfiguration,
    PaymentHistoryExists,
    OtherStoreConfigured,
    InvalidConfiguration,
    UnsupportedDatabase
}
