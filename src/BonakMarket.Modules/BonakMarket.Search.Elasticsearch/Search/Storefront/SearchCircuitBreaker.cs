using System;
using System.Diagnostics;

namespace BonakMarket.Search.Elasticsearch.Search.Storefront;

// Process-local admission only. SQL/alias readiness remains the shared authority.
// A monotonic clock prevents wall-clock changes from extending a cooldown.
internal sealed class SearchCircuitBreaker
{
    private const int FailureThreshold = 3;
    private const int MaxConcurrent = 16;
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);
    private readonly object _gate = new();
    private int _inFlight;
    private int _failures;
    private long _epoch;
    private long? _openedAt;
    private bool _probeInFlight;

    internal Admission TryEnter()
    {
        lock (_gate)
        {
            if (_inFlight >= MaxConcurrent)
                return null;

            bool probe = _openedAt.HasValue;
            if (probe && (_probeInFlight || Stopwatch.GetElapsedTime(_openedAt.Value) < Cooldown))
                return null;

            _inFlight++;
            if (probe)
                _probeInFlight = true;

            return new Admission(this, _epoch, probe);
        }
    }

    private void Release(long epoch, bool probe, SearchCircuitOutcome outcome)
    {
        lock (_gate)
        {
            _inFlight--;
            // Results from requests admitted before an open/close transition
            // cannot modify the current circuit state.
            if (epoch != _epoch)
                return;

            if (probe)
            {
                _probeInFlight = false;
                if (outcome == SearchCircuitOutcome.Success)
                {
                    _openedAt = null;
                    _failures = 0;
                    _epoch++;
                }
                else
                {
                    Open();
                }
                return;
            }

            if (outcome == SearchCircuitOutcome.Success)
                _failures = 0;
            else if (outcome == SearchCircuitOutcome.Failure && ++_failures >= FailureThreshold)
                Open();
        }
    }

    private void Open()
    {
        _openedAt = Stopwatch.GetTimestamp();
        _probeInFlight = false;
        _failures = 0;
        _epoch++;
    }

    internal sealed class Admission(SearchCircuitBreaker owner, long epoch, bool probe) : IDisposable
    {
        private int _released;

        internal void Complete(SearchCircuitOutcome outcome)
        {
            if (System.Threading.Interlocked.Exchange(ref _released, 1) == 0)
                owner.Release(epoch, probe, outcome);
        }

        public void Dispose() => Complete(SearchCircuitOutcome.Neutral);
    }
}
