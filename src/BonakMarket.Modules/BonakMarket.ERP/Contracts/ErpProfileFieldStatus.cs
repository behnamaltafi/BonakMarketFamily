namespace BonakMarket.ERP.Contracts;

/// <summary>Preview decision only; no value is persisted or automatically accepted.</summary>
public enum ErpProfileFieldStatus
{
    NoSourceValue,
    Suggested,
    Unchanged,
    Conflict,
    RequiresReview,
    Invalid
}
