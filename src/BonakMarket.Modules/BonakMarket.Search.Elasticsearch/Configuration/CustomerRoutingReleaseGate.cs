using Microsoft.Extensions.Configuration;

namespace BonakMarket.Search.Elasticsearch.Configuration;

// Deployment-controlled opt-in. Native Enabled remains an independent
// administrator setting and runtime readiness is still checked per request.
internal static class CustomerRoutingReleaseGate
{
    internal static bool IsAllowed(IConfiguration configuration) =>
        bool.TryParse(configuration["BonakMarket:Search:Elasticsearch:CustomerRoutingAllowed"], out bool allowed) && allowed;
}
