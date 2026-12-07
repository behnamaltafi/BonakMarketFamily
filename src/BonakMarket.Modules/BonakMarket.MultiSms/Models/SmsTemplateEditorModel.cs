namespace BonakMarket.MultiSms.Models;

[LocalizedDisplay("Plugins.Sms.MultiSms.Fields.")]
public sealed class SmsTemplateEditorModel
{
    public int Id { get; set; }
    [LocalizedDisplay("*Key")]
    public string Key { get; set; }
    [LocalizedDisplay("*Title")]
    public string Title { get; set; }
    [LocalizedDisplay("*IsActive")]
    public bool IsActive { get; set; } = true;
    [LocalizedDisplay("*IsOtp")]
    public bool IsOtp { get; set; }
    [LocalizedDisplay("*Parameters")]
    public string Parameters { get; set; }
    public BonakMarket.MultiSms.Services.SmsReadinessResult Readiness { get; set; }
    public List<SmsTemplateMappingEditor> Mappings { get; set; } = [];
}

[LocalizedDisplay("Plugins.Sms.MultiSms.Fields.")]
public sealed class SmsTemplateMappingEditor
{
    public string Provider { get; set; }
    [LocalizedDisplay("*ExternalTemplateId")]
    public string ExternalTemplateId { get; set; }
    /// <summary>Comma-separated provider slots, in the order of the logical parameters.</summary>
    [LocalizedDisplay("*Slots")]
    public string Slots { get; set; }
    public string[] ParameterSlots { get; set; } = [];
    public string ConfigurationIssue { get; set; }
}
