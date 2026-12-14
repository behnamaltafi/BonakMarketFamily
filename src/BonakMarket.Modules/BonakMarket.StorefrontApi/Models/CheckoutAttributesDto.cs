#nullable enable
namespace BonakMarket.StorefrontApi.Models;

/// <summary>Native option definitions and both revisions required for replacement.</summary>
public sealed record CheckoutAttributesDto(int Revision, string ConfigurationRevision, bool IsComplete,
    IReadOnlyList<CheckoutAttributeOptionDto> Attributes);
