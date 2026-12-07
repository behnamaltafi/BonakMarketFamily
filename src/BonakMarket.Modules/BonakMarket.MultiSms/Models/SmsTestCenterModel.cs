using BonakMarket.MultiSms.Services;

namespace BonakMarket.MultiSms.Models;

[LocalizedDisplay("Plugins.Sms.MultiSms.Fields.")]
public sealed class SmsTestCenterModel
{
    [LocalizedDisplay("*Mode")]
    public string Mode { get; set; } = "Template";
    [LocalizedDisplay("*TemplateKey")]
    public string TemplateKey { get; set; }
    [LocalizedDisplay("*Provider")]
    public string Provider { get; set; }
    [LocalizedDisplay("*Phone")]
    public string Phone { get; set; }
    [LocalizedDisplay("*Message")]
    public string Message { get; set; }
    [LocalizedDisplay("*Values")]
    public string[] Values { get; set; } = [];
    public IReadOnlyList<SmsTemplateListItem> Templates { get; set; } = [];
    public string[] Providers { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> DirectTemplateIssues { get; set; } = new();
    public Dictionary<string, string> FreeTextIssues { get; set; } = new();
    public SmsReadinessResult FreeTextReadiness { get; set; }
    public bool? Succeeded { get; set; }
    public string Result { get; set; }
}
