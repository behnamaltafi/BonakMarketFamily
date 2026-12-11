using System.Threading;
using BonakMarket.MultiSms.Configuration;

namespace BonakMarket.MultiSms.Services;

public interface ISmsProvider
{
    string Name { get; }
    string GetMethod(bool templateMode, SmsGatewaySettings settings) => templateMode ? "Template" : "FreeText";
    bool IsAvailable(SmsGatewaySettings settings);
    string GetConfigurationIssue(SmsGatewaySettings settings, bool templateMode)
        => (templateMode ? this is ITemplateSmsProvider t && t.IsTemplateAvailable(settings) : IsAvailable(settings))
            ? null : "ProviderUnavailable";
    Task<string> SendAsync(string phone, string text, SmsGatewaySettings settings, CancellationToken cancelToken);
}
