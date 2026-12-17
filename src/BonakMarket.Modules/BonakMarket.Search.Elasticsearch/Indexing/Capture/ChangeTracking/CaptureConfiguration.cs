using System;
using Microsoft.Extensions.Configuration;

namespace BonakMarket.Search.Elasticsearch.Indexing.Capture.ChangeTracking;

internal static class CaptureConfiguration
{
    internal static bool TryGetEpoch(IConfiguration configuration, out Guid epoch)
    {
        epoch = Guid.Empty;
        return bool.TryParse(configuration["BonakMarket:Search:Elasticsearch:ChangeTrackingEnabled"], out bool enabled) &&
            enabled && Guid.TryParse(configuration["BonakMarket:Search:Elasticsearch:CoverageEpoch"], out epoch) &&
            epoch != Guid.Empty;
    }
}
