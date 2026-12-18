using BonakMarket.Web.Modelling;
using BonakMarket.Search.Elasticsearch.Configuration;

namespace BonakMarket.Search.Elasticsearch.Models;

/// <summary>Non-secret background processing settings; live activation is not editable yet.</summary>
[LocalizedDisplay("Plugins.Search.Elasticsearch.Fields.")]
public sealed class SearchAdminSettingsModel
{
    /// <summary>Allow scheduled processing of an explicitly reserved baseline.</summary>
    [LocalizedDisplay("*BuildProcessingEnabled")]
    public bool BuildProcessingEnabled { get; set; }

    /// <summary>Allow scheduled processing of changed product identities.</summary>
    [LocalizedDisplay("*IncrementalProcessingEnabled")]
    public bool IncrementalProcessingEnabled { get; set; }

    /// <summary>Stage supported tracked changes in the native outbox.</summary>
    [LocalizedDisplay("*ChangeCaptureEnabled")]
    public bool ChangeCaptureEnabled { get; set; }

    /// <summary>Allow bounded reconciliation during incremental processing.</summary>
    [LocalizedDisplay("*ReconciliationEnabled")]
    public bool ReconciliationEnabled { get; set; }

    /// <summary>Target idle time after a completed reconciliation; renewal may start earlier.</summary>
    [LocalizedDisplay("*ReconciliationIntervalHours")]
    public int ReconciliationIntervalHours { get; set; } = SearchReconciliationSchedule.DefaultIntervalHours;

    /// <summary>Maximum accepted age of a completed reconciliation's start boundary.</summary>
    [LocalizedDisplay("*ReconciliationMaxEvidenceAgeHours")]
    public int ReconciliationMaxEvidenceAgeHours { get; set; } = SearchReconciliationSchedule.DefaultMaxEvidenceAgeHours;
}
