namespace BonakMarket.MultiSms.Models;

public sealed class SmsTemplateMappingEditor
{
    public string Provider { get; set; }
    public string ExternalTemplateId { get; set; }
    /// <summary>Comma-separated provider slots, in the order of the logical parameters.</summary>
    public string Slots { get; set; }
    public string[] ParameterSlots { get; set; } = [];
    public string ConfigurationIssue { get; set; }
}
