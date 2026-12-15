#nullable enable
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace BonakMarket.Identity.Models;

public sealed record CustomerAddressSettings(AddressLocation Country, IReadOnlyDictionary<string, AddressField> Fields,
    IReadOnlyList<AddressLocation> Provinces, IReadOnlyList<string> Salutations);
