using System.Diagnostics.Metrics;
using BonakMarket.Messaging.Contracts;

namespace BonakMarket.Messaging.Monitoring;

// Process-local telemetry. No customer IDs, message IDs, payloads, or dynamic
// routing names are attached as metric dimensions.
internal static class MessagingMetrics
{
    internal const string MeterName = "BonakMarket.Messaging";
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Claims = Meter.CreateCounter<long>("messaging.claims");
    private static readonly Counter<long> Outcomes = Meter.CreateCounter<long>("messaging.outcomes");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("messaging.attempt.duration", "ms");
    private static readonly Counter<long> Cleanup = Meter.CreateCounter<long>("messaging.retention.rows");
    private static readonly Counter<long> TickFailures = Meter.CreateCounter<long>("messaging.worker.tick_failures");
    private static readonly Counter<long> OrderSms = Meter.CreateCounter<long>("messaging.order_sms.outcomes");
    private static readonly Counter<long> StockSms = Meter.CreateCounter<long>("messaging.stock_sms.outcomes");

    internal static void Claimed(bool inbox) =>
        Claims.Add(1, new KeyValuePair<string, object>("queue", inbox ? "inbox" : "outbox"));

    internal static void Finished(bool inbox, string outcome, double elapsedMs)
    {
        var queue = new KeyValuePair<string, object>("queue", inbox ? "inbox" : "outbox");
        var result = new KeyValuePair<string, object>("outcome", outcome);
        Outcomes.Add(1, queue, result);
        Duration.Record(elapsedMs, queue, result);
    }

    internal static void Retention(int outgoing, int incoming, int history)
    {
        Cleanup.Add(outgoing, new KeyValuePair<string, object>("kind", "outbox"));
        Cleanup.Add(incoming, new KeyValuePair<string, object>("kind", "inbox"));
        Cleanup.Add(history, new KeyValuePair<string, object>("kind", "history"));
    }

    internal static void OrderSmsOutcome(string outcome)
        => OrderSms.Add(1, new KeyValuePair<string, object>("outcome", outcome));

    internal static void SmsOutcome(string destination, string outcome)
    {
        if (destination == MessageDestinations.StockSms)
        {
            StockSms.Add(1, new KeyValuePair<string, object>("outcome", outcome));
        }
        else
        {
            OrderSmsOutcome(outcome);
        }
    }

    internal static void TickFailed() => TickFailures.Add(1);
}
