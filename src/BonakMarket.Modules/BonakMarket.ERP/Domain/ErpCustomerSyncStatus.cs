namespace BonakMarket.ERP.Domain;

/// <summary>Persistent state of the relationship, not the ERP customer's commercial status.</summary>
public enum ErpCustomerSyncStatus
{
    PendingLookup = 0,
    NotFound = 1,
    Linked = 2,
    PendingCreation = 3,
    Failed = 4,
    RequiresReview = 5
}
