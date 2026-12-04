namespace BonakMarket.PaymentGateway.Providers.PardakhtNovin;

internal enum PardakhtNovinConfigurationStatus
{
    Saved,
    InvalidCredential,
    StaleConfiguration,
    PaymentHistoryExists,
    OtherStoreConfigured,
    InvalidConfiguration,
    UnsupportedDatabase
}
