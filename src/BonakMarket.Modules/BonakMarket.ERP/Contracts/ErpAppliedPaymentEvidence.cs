#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Immutable identity and verified amount of a native applied payment. No bank tokens or credentials.</summary>
public sealed record ErpAppliedPaymentEvidence(Guid PaymentId, Guid OrderGuid, Guid MerchantAccountId, long AmountRial,
    DateOnly BusinessDate, string PolicyFingerprint);
