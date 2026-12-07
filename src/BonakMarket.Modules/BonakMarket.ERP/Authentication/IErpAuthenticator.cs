#nullable enable

using System.Net.Http;
using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Authentication;

/// <summary>Authentication capability for an ERP connection.</summary>
public interface IErpAuthenticator
{
    /// <summary>Gets the stable authentication scheme identifier.</summary>
    string SystemName { get; }
    /// <summary>Gets the default scheme configuration as JSON.</summary>
    string DefaultSettingsJson { get; }
    /// <summary>Validates the configured authentication scheme.</summary>
    void Validate(ErpConnection connection);
    /// <summary>Applies the authentication credentials to the outgoing request.</summary>
    Task AuthenticateAsync(ErpConnection connection, HttpRequestMessage request, CancellationToken ct);
    /// <summary>Invalidates credentials associated with the rejected request.</summary>
    Task InvalidateAsync(ErpConnection connection, HttpRequestMessage rejectedRequest, CancellationToken ct);
}
