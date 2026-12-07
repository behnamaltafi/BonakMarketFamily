using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public sealed record CheckoutShippingOptionDto(int Id, string Provider, string Name, string Description, decimal Rate)
{
    /// <summary>Working currency of Rate; copy Rate and CurrencyCode into the shipping selection.</summary>
    public string CurrencyCode { get; init; }
}
