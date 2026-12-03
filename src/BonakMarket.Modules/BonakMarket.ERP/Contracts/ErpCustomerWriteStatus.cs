namespace BonakMarket.ERP.Contracts;

/// <summary>Only a confirmed success may be used for a subsequent mapping.</summary>
public enum ErpCustomerWriteStatus
{
    Succeeded,
    Rejected,
    RequiresReview
}
