using System.Text.Json;

namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class VaranegarCustomerWriteResponse
{
    public VaranegarCustomerWriteResponse() { }

    public string PropertyName { get; set; }
    public string ResultMessage { get; set; }
    public int? MessageType { get; set; }
    public string ExtraInfo1 { get; set; }
    public JsonElement ExtraInfo2 { get; set; }
}
