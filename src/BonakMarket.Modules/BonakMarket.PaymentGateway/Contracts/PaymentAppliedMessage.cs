#nullable enable

using System;

namespace BonakMarket.PaymentGateway.Contracts;

/// <summary>Version 1 of the durable notification that an independently verified payment was applied to an order.</summary>
public sealed record PaymentAppliedMessage(
    Guid PaymentId, int OrderId, Guid OrderGuid, int StoreId, long Amount, string CurrencyCode)
{
    /// <summary>Stable logical message name, independent of the CLR type.</summary>
    public const string MessageType = "payment.applied";

    /// <summary>Wire contract version.</summary>
    public const int Version = 1;
}
