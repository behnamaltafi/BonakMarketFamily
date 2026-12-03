using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BonakMarket.ERP.Domain;
using BonakMarket.ERP.Infrastructure;
using BonakMarket.ERP.Services;

namespace BonakMarket.ERP.Authentication;

public sealed class VaranegarAuthenticator(ErpHttpTransport transport, ErpEndpointPolicy endpoints, ErpSecrets secrets, ErpTokenCache cache) : IErpAuthenticator
{
    public string SystemName => "VaranegarLogin";
    public string DefaultSettingsJson => ErpSettingsJson.Write(new VaranegarAuthenticationSettings());
    public void Validate(ErpConnection c)
    {
        var s = ErpSettingsJson.Read<VaranegarAuthenticationSettings>(c.AuthenticationSettingsJson);
        endpoints.Relative(endpoints.ValidateBase(c.BaseUrl), s.LoginPath);
        if (!string.IsNullOrWhiteSpace(s.AuthorizationScheme) && !Regex.IsMatch(s.AuthorizationScheme, "^[A-Za-z][A-Za-z0-9_-]{0,39}$"))
            throw new ErpIntegrationException("invalid_authorization_scheme");
        if (!c.LegacyLoginPayload)
        {
            var fields = LoginFields(s);
            if (fields.Any(x => x.Length > 80 || x.Any(char.IsControl)) ||
                fields.Distinct(StringComparer.OrdinalIgnoreCase).Count() != fields.Length)
            {
                throw new ErpIntegrationException("invalid_login_field");
            }

            var year = s.GetAccYear();
            var center = s.GetCenterId();
            if (c.Enabled && (!year.HasValue || !center.HasValue))
            {
                throw new ErpIntegrationException("login_context_not_configured");
            }
        }
        if (c.Enabled && string.IsNullOrWhiteSpace(c.EncryptedAuthenticationSettings))
            throw new ErpIntegrationException("login_not_configured");
    }

    public async Task AuthenticateAsync(ErpConnection c, HttpRequestMessage request, CancellationToken ct)
    {
        Validate(c);
        if (string.IsNullOrWhiteSpace(c.EncryptedAuthenticationSettings)) throw new ErpIntegrationException("login_not_configured");
        var token = await cache.GetAsync(c, () => LoginAsync(c, ct), ct);
        if (!request.Headers.TryAddWithoutValidation("Authorization", token.Authorization))
            throw new ErpIntegrationException("invalid_authorization");
    }
    public Task InvalidateAsync(ErpConnection c, HttpRequestMessage rejectedRequest, CancellationToken ct)
        => rejectedRequest.Headers.TryGetValues("Authorization", out var values)
            ? cache.InvalidateAsync(c, values.FirstOrDefault(), ct) : Task.CompletedTask;
    private async Task<ErpAccessToken> LoginAsync(ErpConnection c, CancellationToken ct)
    {
        var s = ErpSettingsJson.Read<VaranegarAuthenticationSettings>(c.AuthenticationSettingsJson);
        string body;
        try
        {
            var plain = secrets.Unprotect(c.EncryptedAuthenticationSettings);
            if (c.LegacyLoginPayload) body = plain;
            else
            {
                var credentials = ErpSettingsJson.Read<ErpUsernamePassword>(plain);
                if (string.IsNullOrWhiteSpace(credentials.Username) || string.IsNullOrEmpty(credentials.Password))
                    throw new ErpIntegrationException("login_not_configured");
                var year = s.GetAccYear();
                var center = s.GetCenterId();
                if (!year.HasValue || !center.HasValue)
                {
                    throw new ErpIntegrationException("login_context_not_configured");
                }

                var loginRequest = new VaranegarLoginRequest
                {
                    Username = credentials.Username,
                    Password = credentials.Password,
                    RememberMe = s.RememberMe,
                    AccYear = year.Value,
                    CenterId = center.Value
                };
                body = SerializeLogin(loginRequest, s);
            }
        }
        catch (System.Security.Cryptography.CryptographicException) { throw new ErpIntegrationException("credential_decryption_failed"); }
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoints.Relative(endpoints.ValidateBase(c.BaseUrl), s.LoginPath))
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var doc = await transport.SendAsync(c, request, ct);
        VaranegarLoginResponse login;
        try { login = doc.RootElement.Deserialize<VaranegarLoginResponse>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
        catch (JsonException) { throw new ErpIntegrationException("invalid_login_response"); }
        if (login == null || string.IsNullOrWhiteSpace(login.Token) || login.ExpiresAt == null ||
            login.Token.Any(char.IsControl) || login.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new ErpIntegrationException("invalid_login_response");
        try
        {
            var authorization = string.IsNullOrWhiteSpace(s.AuthorizationScheme) ? login.Token
                : new AuthenticationHeaderValue(s.AuthorizationScheme, login.Token).ToString();
            return new ErpAccessToken(authorization, login.ExpiresAt.Value);
        }
        catch (FormatException) { throw new ErpIntegrationException("invalid_login_response"); }
    }
    private static string[] LoginFields(VaranegarAuthenticationSettings settings) =>
    [
        string.IsNullOrWhiteSpace(settings.UsernameField) ? "username" : settings.UsernameField,
        string.IsNullOrWhiteSpace(settings.PasswordField) ? "password" : settings.PasswordField,
        "rememberMe",
        string.IsNullOrWhiteSpace(settings.FiscalYearField) ? "accYear" : settings.FiscalYearField,
        string.IsNullOrWhiteSpace(settings.DistributionCenterField) ? "centerId" : settings.DistributionCenterField
    ];

    private static string SerializeLogin(VaranegarLoginRequest request, VaranegarAuthenticationSettings settings)
    {
        var fields = LoginFields(settings);
        if (fields.SequenceEqual(new[] { "username", "password", "rememberMe", "accYear", "centerId" }))
        {
            return JsonSerializer.Serialize(request);
        }

        // Compatibility only: preserve explicit wire-name overrides in older settings.
        // The year, center and remember flag must still be JSON numbers and a boolean.
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [fields[0]] = request.Username,
            [fields[1]] = request.Password,
            [fields[2]] = request.RememberMe,
            [fields[3]] = request.AccYear,
            [fields[4]] = request.CenterId
        });
    }
}
