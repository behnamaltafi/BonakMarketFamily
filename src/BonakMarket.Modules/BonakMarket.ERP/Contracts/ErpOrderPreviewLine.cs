#nullable enable
using System.Text.Json.Serialization;

namespace BonakMarket.ERP.Contracts;

/// <summary>ERP-calculated order preview in source monetary units; not a price guarantee.</summary>
public sealed record ErpOrderPreviewLine([property: JsonRequired] int ProductId, [property: JsonRequired] decimal Quantity, [property: JsonRequired] decimal UnitPrice, [property: JsonRequired] decimal Amount,
    [property: JsonRequired] decimal Discount, [property: JsonRequired] decimal AmountAfterDiscount, [property: JsonRequired] decimal AddAmount, [property: JsonRequired] decimal NetAmount, [property: JsonRequired] bool IsPrize);
