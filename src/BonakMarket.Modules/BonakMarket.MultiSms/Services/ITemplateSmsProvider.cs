using System.Threading;
using BonakMarket.MultiSms.Configuration;

namespace BonakMarket.MultiSms.Services;

/// <summary>Provider capability for any approved service template, independent of message purpose.</summary>
public interface ITemplateSmsProvider
{
    bool IsTemplateAvailable(SmsGatewaySettings settings);
    bool IsValidMapping(string externalId, IEnumerable<string> slots);
    Task<string> SendTemplateAsync(string phone, SmsTemplatePayload template, SmsGatewaySettings settings, CancellationToken ct);
}
