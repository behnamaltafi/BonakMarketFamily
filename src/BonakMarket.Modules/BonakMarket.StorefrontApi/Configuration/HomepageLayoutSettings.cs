using BonakMarket.Core.Configuration;

namespace BonakMarket.StorefrontApi.Configuration;

/// <summary>Store-specific app presentation layout. Product and media data remain native.</summary>
public sealed class HomepageLayoutSettings : ISettings
{
    public string LayoutJson { get; set; }
}
