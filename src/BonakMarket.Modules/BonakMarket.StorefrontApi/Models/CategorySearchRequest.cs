#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public sealed class CategorySearchRequest : SearchPageRequest
{
    [EnumDataType(typeof(NameSort))] public NameSort Sort { get; set; }
    [Range(0, int.MaxValue)] public int? ParentId { get; set; }
    public bool? ShowOnHomePage { get; set; }
}
