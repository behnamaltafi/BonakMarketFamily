using System;

namespace BonakMarket.PaymentGateway.Services;

/// <summary>Internal native settings snapshot. Never bind or render it in an admin view.</summary>
internal sealed record MerchantCredentialState(Guid AccountId, Guid ConfigurationId, string Ciphertext);
