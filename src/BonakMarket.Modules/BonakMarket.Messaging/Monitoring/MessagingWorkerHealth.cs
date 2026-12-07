using BonakMarket.Messaging.Services;

namespace BonakMarket.Messaging.Monitoring;

// Node-local, thread-safe heartbeat. A batch can take longer than the polling
// interval, so progress during individual operations also advances the heartbeat.
public sealed class MessagingWorkerHealth
{
    private readonly object _sync = new();
    private DateTime? _lastActivityUtc;
    private DateTime? _lastSuccessfulTickUtc;
    private int _staleSeconds = 180;
    private string _state = "starting";

    internal void BeginTick(ProcessingOptions options, DateTime now)
    {
        lock (_sync)
        {
            _staleSeconds = Math.Max(60, options.TimeoutSeconds * 2 + options.PollSeconds + 30);
            _state = options.InboxEnabled || options.OutboxEnabled ? "running" : "paused";
            _lastActivityUtc = now;
        }
    }

    internal void Progress(DateTime now)
    {
        lock (_sync)
        {
            _lastActivityUtc = now;
        }
    }

    internal void SuccessfulTick(DateTime now)
    {
        lock (_sync)
        {
            _lastActivityUtc = now;
            _lastSuccessfulTickUtc = now;
        }
    }

    internal void Fail(DateTime now)
    {
        lock (_sync)
        {
            _lastActivityUtc = now;
            _state = "degraded";
        }
    }

    internal void Stop()
    {
        lock (_sync)
        {
            _state = "stopped";
        }
    }

    internal WorkerHealthSnapshot Snapshot(DateTime now)
    {
        lock (_sync)
        {
            string state = _state;
            if ((state == "running" || state == "paused") &&
                _lastActivityUtc.HasValue && now - _lastActivityUtc.Value > TimeSpan.FromSeconds(_staleSeconds))
            {
                state = "stale";
            }

            return new WorkerHealthSnapshot(state, _lastActivityUtc, _lastSuccessfulTickUtc);
        }
    }
}
