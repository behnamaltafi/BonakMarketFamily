using BonakMarket.Web.Modelling;
using System.ComponentModel.DataAnnotations;
namespace BonakMarket.Messaging.Models;

[LocalizedDisplay("Plugins.Messaging.Fields.")]
public sealed class MessagingConfigurationModel : ModelBase
{
    [LocalizedDisplay("*OutboxProcessingEnabled")]
    public bool OutboxProcessingEnabled { get; set; }

    [LocalizedDisplay("*InboxProcessingEnabled")]
    public bool InboxProcessingEnabled { get; set; }

    [LocalizedDisplay("*OutboxBatchSize")]
    [Range(1, 1000)]
    public int OutboxBatchSize { get; set; }

    [LocalizedDisplay("*InboxBatchSize")]
    [Range(1, 1000)]
    public int InboxBatchSize { get; set; }

    [LocalizedDisplay("*PollingIntervalSeconds")]
    [Range(1, 300)]
    public int PollingIntervalSeconds { get; set; }

    [LocalizedDisplay("*MaxConcurrentHandlers")]
    [Range(1, 32)]
    public int MaxConcurrentHandlers { get; set; }

    [LocalizedDisplay("*LockDurationSeconds")]
    [Range(31, 1800)]
    public int LockDurationSeconds { get; set; }

    [LocalizedDisplay("*HandlerTimeoutSeconds")]
    [Range(1, 600)]
    public int HandlerTimeoutSeconds { get; set; }

    [LocalizedDisplay("*EnableAutomaticRetry")]
    public bool EnableAutomaticRetry { get; set; }

    [LocalizedDisplay("*EnablePartitionOrdering")]
    public bool EnablePartitionOrdering { get; set; }
}
