namespace BonakMarket.ERP.Contracts;

/// <summary>Provider business result; message text may contain personal data and must not be logged.</summary>
public sealed record ErpCustomerWriteMessage(int MessageType, string PropertyName, string ResultMessage);
