#nullable enable

namespace BonakMarket.ERP.Contracts;

/// <summary>Invoice observed through the source-bound order reference; not payment evidence.</summary>
public sealed record ErpObservedInvoice(int Id, int Number, int ExternalOrderId);
