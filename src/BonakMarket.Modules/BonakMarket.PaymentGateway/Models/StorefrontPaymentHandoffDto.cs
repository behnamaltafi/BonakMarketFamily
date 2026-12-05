#nullable enable

using System.Collections.Generic;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>One initial browser handoff; POST fields are intended only for the fixed PSP URL.</summary>
public sealed record StorefrontPaymentHandoffDto(string Method, string Url,
    IReadOnlyDictionary<string, string>? FormFields = null);
