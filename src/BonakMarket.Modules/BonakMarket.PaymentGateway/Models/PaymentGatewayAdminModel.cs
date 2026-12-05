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
    [LocalizedDisplay("*CanReconcile")]
    public bool CanReconcile { get; set; }
}
