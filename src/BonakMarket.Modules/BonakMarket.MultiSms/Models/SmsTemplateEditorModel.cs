namespace BonakMarket.MultiSms.Models;

public sealed class SmsTemplateEditorModel
{
    public int Id { get; set; }
    public string Key { get; set; }
    public string Title { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsOtp { get; set; }
    public string Parameters { get; set; }
    public BonakMarket.MultiSms.Services.SmsReadinessResult Readiness { get; set; }
    public List<SmsTemplateMappingEditor> Mappings { get; set; } = [];
}
