using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Configuration;

namespace BonakMarket.Search.Elasticsearch.Diagnostics;

internal enum SearchAnalyticsChannel
{
    Storefront,
    Diagnostic
}

internal enum SearchAnalyticsOutcome
{
    Disabled,
    Unsupported,
    AdmissionRejected,
    NotReady,
    Candidates,
    EmptyCandidates,
    Overflow,
    Unavailable,
    Timeout,
    Cancelled,
    StaleEvidence,
    Unexpected
}

// Fixed dimensions and a fixed 24-hour ring. No query string, product/customer/
// store IDs, request headers, hashes, payloads, exceptions, SQL or external I/O.
// Recording is best-effort and never waits for a lock on the request path.
internal sealed class SearchAnalytics
{
    private const int Hours = 24;
    private const int StorefrontSamplePercent = 10;
    private static readonly int[] LatencyBounds = { 25, 50, 100, 200, 300, 500, 750, 1000, 2000 };
    private static readonly SearchAnalyticsOutcome[] Outcomes = Enum.GetValues<SearchAnalyticsOutcome>();
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly object _gate = new();
    private readonly Bucket[,] _buckets = new Bucket[2, Hours];

    public SearchAnalytics(IConfiguration configuration)
    {
        Enabled = bool.TryParse(configuration["BonakMarket:Search:Elasticsearch:AnalyticsEnabled"], out var enabled) && enabled;
    }

    internal bool Enabled { get; }

    internal Observation TryStart(SearchAnalyticsChannel channel)
    {
        if (!Enabled || (channel == SearchAnalyticsChannel.Storefront &&
            Random.Shared.Next(100) >= StorefrontSamplePercent))
            return null;

        return new Observation(this, channel, Stopwatch.GetTimestamp());
    }

    private long Hour => Stopwatch.GetElapsedTime(_started).Ticks / TimeSpan.TicksPerHour;

    private void Record(SearchAnalyticsChannel channel, SearchAnalyticsOutcome outcome, long started)
    {
        if (!Monitor.TryEnter(_gate))
            return;

        try
        {
            long hour = Hour;
            int slot = (int)(hour % Hours);
            var bucket = _buckets[(int)channel, slot];
            if (bucket == null || bucket.Hour != hour)
                _buckets[(int)channel, slot] = bucket = new Bucket(hour);

            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            int latency = Array.FindIndex(LatencyBounds, x => elapsed <= x);
            if (latency < 0)
                latency = LatencyBounds.Length;
            bucket.Outcomes[(int)outcome]++;
            bucket.Latencies[latency]++;
        }
        finally
        {
            Monitor.Exit(_gate);
        }
    }

    internal SearchAnalyticsSummary[] Snapshot()
    {
        if (!Enabled)
            return Array.Empty<SearchAnalyticsSummary>();

        lock (_gate)
        {
            long hour = Hour;
            return Enum.GetValues<SearchAnalyticsChannel>().Select(channel =>
            {
                var counts = new long[Outcomes.Length];
                var latency = new long[LatencyBounds.Length + 1];
                for (int slot = 0; slot < Hours; slot++)
                {
                    var bucket = _buckets[(int)channel, slot];
                    if (bucket == null)
                        continue;
                    if (bucket.Hour <= hour - Hours)
                    {
                        _buckets[(int)channel, slot] = null;
                        continue;
                    }

                    for (int i = 0; i < counts.Length; i++)
                        counts[i] += bucket.Outcomes[i];
                    for (int i = 0; i < latency.Length; i++)
                        latency[i] += bucket.Latencies[i];
                }

                long samples = counts.Sum();
                long target = samples - samples / 20; // ceil(0.95 * n), no multiplication overflow.
                long cumulative = 0;
                int? p95 = null;
                bool above = false;
                if (samples > 0)
                {
                    for (int i = 0; i < latency.Length; i++)
                    {
                        cumulative += latency[i];
                        if (cumulative < target)
                            continue;
                        if (i == LatencyBounds.Length)
                            above = true;
                        else
                            p95 = LatencyBounds[i];
                        break;
                    }
                }

                return new SearchAnalyticsSummary(channel.ToString(),
                    channel == SearchAnalyticsChannel.Storefront ? StorefrontSamplePercent : 100,
                    samples, p95, above,
                    Outcomes.Select(x => new SearchAnalyticsOutcomeCount(x.ToString(), counts[(int)x])).ToArray());
            }).ToArray();
        }
    }

    private sealed class Bucket(long hour)
    {
        internal long Hour { get; } = hour;
        internal long[] Outcomes { get; } = new long[SearchAnalytics.Outcomes.Length];
        internal long[] Latencies { get; } = new long[LatencyBounds.Length + 1];
    }

    internal sealed class Observation(SearchAnalytics owner, SearchAnalyticsChannel channel, long started) : IDisposable
    {
        private int _recorded;

        internal void Complete(SearchAnalyticsOutcome outcome)
        {
            if (Interlocked.Exchange(ref _recorded, 1) == 0)
                owner.Record(channel, outcome, started);
        }

        public void Dispose() => Complete(SearchAnalyticsOutcome.Unexpected);
    }
}
