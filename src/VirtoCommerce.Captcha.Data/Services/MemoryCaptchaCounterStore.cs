using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Counters in the memory of one platform instance. With several instances behind a load balancer each counts on its own,
/// so a limit works N times looser; configure Redis for shared counters.
/// </summary>
public class MemoryCaptchaCounterStore(TimeProvider timeProvider) : ICaptchaCounterStore
{
    private static readonly TimeSpan _pruneInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, Counter> _counters = new(StringComparer.Ordinal);
    private long _nextPruneTicks;

    internal int MaxCounters { get; init; } = 200_000;

    public Task<long> IncrementAsync(string key, TimeSpan window)
    {
        var now = timeProvider.GetUtcNow();
        PruneIfDue(now);

        var counter = _counters.AddOrUpdate(key,
            _ => new Counter(1, now + window),
            (_, existing) => existing.ExpiresAt <= now ? new Counter(1, now + window) : existing with { Value = existing.Value + 1 });

        return Task.FromResult(counter.Value);
    }

    public Task<long> GetAsync(string key)
    {
        var now = timeProvider.GetUtcNow();
        return Task.FromResult(_counters.TryGetValue(key, out var counter) && counter.ExpiresAt > now ? counter.Value : 0L);
    }

    public Task ResetAsync(string key)
    {
        _counters.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Removes expired counters at most once a minute, by one caller. Past the hard cap even live ones go: memory stays bounded
    /// when someone floods the counters with made-up addresses, at the price of forgetting what was counted.
    /// Used tokens stay, otherwise a flood would let them pass again; each of them took a solved captcha, so they cannot be the flood.
    /// </summary>
    private void PruneIfDue(DateTimeOffset now)
    {
        var next = Interlocked.Read(ref _nextPruneTicks);
        if (now.UtcTicks < next || Interlocked.CompareExchange(ref _nextPruneTicks, now.Add(_pruneInterval).UtcTicks, next) != next)
        {
            return;
        }

        foreach (var pair in _counters)
        {
            if (pair.Value.ExpiresAt <= now)
            {
                _counters.TryRemove(pair.Key, out _);
            }
        }

        if (_counters.Count > MaxCounters)
        {
            foreach (var pair in _counters)
            {
                if (!CaptchaCounterKeys.IsUsedToken(pair.Key))
                {
                    _counters.TryRemove(pair.Key, out _);
                }
            }
        }
    }

    private sealed record Counter(long Value, DateTimeOffset ExpiresAt);
}
