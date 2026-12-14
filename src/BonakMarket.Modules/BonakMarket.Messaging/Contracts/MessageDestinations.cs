namespace BonakMarket.Messaging.Contracts;

/// <summary>Stable destination names used in durable messages.</summary>
public static class MessageDestinations
{
    public const string Local = "local";

    /// <summary>External customer order SMS; never handled in a local inbox transaction.</summary>
    public const string OrderSms = "order-sms";

    /// <summary>External one-shot stock SMS destination.</summary>
    public const string StockSms = "stock-sms";
}
