namespace BonakMarket.ERP.Contracts;

/// <summary>Outcome of an explicit write. A review result must not trigger an automatic replay.</summary>
public sealed record ErpCustomerWriteResult(
    ErpCustomerWriteStatus Status,
    string ExternalId,
    string Code,
    IReadOnlyList<ErpCustomerWriteMessage> Messages);
