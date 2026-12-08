using System.Text.Json;

namespace BonakMarket.ERP.Providers.Varanegar;

internal sealed class VaranegarSalesWriteMessage
{
    public VaranegarSalesWriteMessage() { }

    public int? MessageType { get; set; }
    public int? ResultCode { get; set; }
    public JsonElement ExtraInfo1 { get; set; }
    public JsonElement ExtraInfo2 { get; set; }
    public JsonElement ExtraInfo3 { get; set; }
}
