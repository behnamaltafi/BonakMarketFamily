using BonakMarket.MultiSms.Domain;
using BonakMarket.MultiSms.Services;

namespace BonakMarket.MultiSms.Models;

public sealed class SmsHistoryDetailsModel
{
    public SmsMessage Message { get; set; }
    public string OtpCode { get; set; }
    public bool ShowOtpCodeHint { get; set; }
    public IReadOnlyList<SmsSendAttempt> Attempts { get; set; } = Array.Empty<SmsSendAttempt>();
}
