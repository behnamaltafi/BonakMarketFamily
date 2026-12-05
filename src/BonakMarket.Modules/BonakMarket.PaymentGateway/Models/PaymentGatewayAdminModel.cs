using System.Collections.Generic;
using BonakMarket.Web.Modelling;

namespace BonakMarket.PaymentGateway.Models;

/// <summary>Shared dashboard with a server-rendered provider tab and no secret values.</summary>
[LocalizedDisplay("Plugins.PaymentGateway.Fields.")]
public sealed class PaymentGatewayAdminModel : ModelBase
{
    [LocalizedDisplay("*StoreId")]
    public int StoreId { get; set; }
    [LocalizedDisplay("*StoreName")]
    public string StoreName { get; set; }
    [LocalizedDisplay("*ProviderKey")]
    public string SelectedProvider { get; set; }
    [LocalizedDisplay("*Providers")]
    public IReadOnlyList<GatewayConfigurationCardModel> Providers { get; set; } = [];
    [LocalizedDisplay("*AttemptsLastDay")]
    public int AttemptsLastDay { get; set; }
    [LocalizedDisplay("*AppliedLastDay")]
    public int AppliedLastDay { get; set; }
    [LocalizedDisplay("*AwaitingPayment")]
    public int AwaitingPayment { get; set; }
    [LocalizedDisplay("*RequiresReview")]
    public int RequiresReview { get; set; }
    [LocalizedDisplay("*CanReconcile")]
    public bool CanReconcile { get; set; }
}
