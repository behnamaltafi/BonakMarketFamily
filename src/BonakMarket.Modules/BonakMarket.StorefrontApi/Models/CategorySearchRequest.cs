#nullable enable
using System.ComponentModel.DataAnnotations;
using BonakMarket.StorefrontApi.Services;

namespace BonakMarket.StorefrontApi.Models;

public sealed class CategorySearchRequest : SearchPageRequest
{
    [Range(0, int.MaxValue)] public int? ParentId { get; set; }
    public bool? ShowOnHomePage { get; set; }
}
