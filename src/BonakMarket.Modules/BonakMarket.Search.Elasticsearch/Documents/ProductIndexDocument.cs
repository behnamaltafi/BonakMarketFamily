using System;
using System.Globalization;
using System.Text.Json.Serialization;

namespace BonakMarket.Search.Elasticsearch.Documents;

// Derived search data only. A document is scoped by tenant index and language.
// Store and ACL flags are hints; SQL remains the authorization authority.
internal sealed record ProductIndexDocument
{
    [JsonPropertyName("productId")]
    public required int ProductId { get; init; }

    [JsonPropertyName("languageId")]
    public required int LanguageId { get; init; }

    [JsonPropertyName("name")]
    public required string[] Name { get; init; }

    [JsonPropertyName("normalizedName")]
    public required string[] NormalizedName { get; init; }

    [JsonPropertyName("sku")]
    public required string Sku { get; init; }

    [JsonPropertyName("gtin")]
    public required string Gtin { get; init; }

    [JsonPropertyName("mpn")]
    public required string Mpn { get; init; }

    [JsonPropertyName("shortDescription")]
    public required string[] ShortDescription { get; init; }

    [JsonPropertyName("keywords")]
    public required string[] Keywords { get; init; }

    [JsonPropertyName("brandIds")]
    public required int[] BrandIds { get; init; }

    [JsonPropertyName("categoryIds")]
    public required int[] CategoryIds { get; init; }

    [JsonPropertyName("storeIds")]
    public required int[] StoreIds { get; init; }

    [JsonPropertyName("limitedToStores")]
    public required bool LimitedToStores { get; init; }

    [JsonPropertyName("subjectToAcl")]
    public required bool SubjectToAcl { get; init; }

    [JsonPropertyName("published")]
    public required bool Published { get; init; }

    [JsonPropertyName("deleted")]
    public required bool Deleted { get; init; }

    [JsonPropertyName("visibility")]
    public required int Visibility { get; init; }

    [JsonPropertyName("updatedVersion")]
    public required long UpdatedVersion { get; init; }

    // Keep a real document rather than a physical delete: Elasticsearch delete-version
    // retention is finite, so a delayed old write must not resurrect a removed product.
    internal static ProductIndexDocument Tombstone(int productId, int languageId, long sourceVersion)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(languageId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceVersion);
        return new ProductIndexDocument
        {
            ProductId = productId, LanguageId = languageId,
            Name = Array.Empty<string>(), NormalizedName = Array.Empty<string>(),
            Sku = string.Empty, Gtin = string.Empty, Mpn = string.Empty,
            ShortDescription = Array.Empty<string>(), Keywords = Array.Empty<string>(),
            BrandIds = Array.Empty<int>(), CategoryIds = Array.Empty<int>(), StoreIds = Array.Empty<int>(),
            LimitedToStores = true, SubjectToAcl = true, Published = false, Deleted = true,
            Visibility = 0, UpdatedVersion = sourceVersion
        };
    }

    // The caller supplies an independently fenced version, never a wall-clock timestamp.
    [JsonIgnore]
    internal string DocumentId => ProductId.ToString(CultureInfo.InvariantCulture)
        + ":" + LanguageId.ToString(CultureInfo.InvariantCulture);
}
