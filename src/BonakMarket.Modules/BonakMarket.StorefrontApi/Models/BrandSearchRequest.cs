#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public sealed class BrandSearchRequest : SearchPageRequest
{
    [EnumDataType(typeof(NameSort))] public NameSort Sort { get; set; }
}
