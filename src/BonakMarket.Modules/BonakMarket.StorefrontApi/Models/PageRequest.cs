#nullable enable
using System.ComponentModel.DataAnnotations;

namespace BonakMarket.StorefrontApi.Models;

public class PageRequest
{
    [Range(1, StorefrontLimits.MaxPage)] public int Page { get; set; } = StorefrontLimits.DefaultPage;
    [Range(1, StorefrontLimits.MaxPageSize)] public int PageSize { get; set; } = StorefrontLimits.DefaultPageSize;
}
