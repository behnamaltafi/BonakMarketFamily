using System.Threading;
using BonakMarket.MultiSms.Configuration;

namespace BonakMarket.MultiSms.Services;

// Fixed diagnostics only. Never persist arbitrary provider response text.
public enum SmsFailureReason
{
    None,
    ProviderUnavailable,
    CredentialsMissing,
    CredentialsNotEncrypted,
    CredentialsDecryptionFailed,
    MissingConfirmation,
    InvalidResponse,
    IncompleteConfirmation,
    MissingMapping,
    InvalidMapping
}
