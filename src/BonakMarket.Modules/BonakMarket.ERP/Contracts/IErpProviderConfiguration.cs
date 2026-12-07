#nullable enable

using BonakMarket.ERP.Domain;

namespace BonakMarket.ERP.Contracts;
/// <summary>Provider-specific configuration and validation capability.</summary>
public interface IErpProviderConfiguration : IErpProvider
{
    /// <summary>Gets the default provider configuration as JSON.</summary>
    string DefaultSettingsJson { get; }
    /// <summary>Validates the configured provider connection.</summary>
    void Validate(ErpConnection connection);
}
