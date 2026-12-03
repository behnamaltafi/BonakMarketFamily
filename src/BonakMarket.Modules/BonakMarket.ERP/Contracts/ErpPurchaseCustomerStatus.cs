namespace BonakMarket.ERP.Contracts;

/// <summary>ERP customer preparation only; Linked is not commercial or checkout approval.</summary>
public enum ErpPurchaseCustomerStatus
{
    Linked,
    CreationDataRequired,
    ProfileRequired,
    ReviewRequired,
    ConfigurationRequired,
    Busy,
    Unavailable,
    Blocked
}
