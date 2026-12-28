using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Counts every decision of the captcha guard in the captcha.validations metric and writes it to the log at most once a minute
/// per operation and result, with the number of the records left out: an attack must not flood the log.
/// No login, e-mail or token in the log, and no store id the caller made up.
/// </summary>
public class CaptchaDecisionLog(CaptchaMetrics metrics, TimeProvider timeProvider, ILogger<CaptchaGuard> logger)
{
    public static class EventIds
    {
        public static readonly EventId WouldRequire = new(7370, nameof(WouldRequire));
        public static readonly EventId Rejected = new(7371, nameof(Rejected));
        public static readonly EventId CountersUnavailable = new(7372, nameof(CountersUnavailable));
        public static readonly EventId SharedCountersUnavailable = new(7373, nameof(SharedCountersUnavailable));
        public static readonly EventId CheckFailed = new(7374, nameof(CheckFailed));
        public static readonly EventId ProviderMissing = new(7375, nameof(ProviderMissing));
    }

    private static readonly TimeSpan _interval = TimeSpan.FromMinutes(1);

    // The keys are made of operations, statuses and setting values, so there are few of them
    private readonly ConcurrentDictionary<string, Throttle> _throttles = new(StringComparer.Ordinal);

    public void Bypassed(CaptchaRequest request, CaptchaSettings settings) => Record(request, settings, "bypass");

    public void NotRequired(CaptchaRequest request, CaptchaSettings settings) => Record(request, settings, "not-required");

    public void Passed(CaptchaRequest request, CaptchaSettings settings) => Record(request, settings, "passed");

    public void WouldRequire(CaptchaRequest request, CaptchaSettings settings, IList<string> signals)
    {
        if (IsDue(EventIds.WouldRequire, request.Operation, out var skipped))
        {
            logger.LogInformation(EventIds.WouldRequire, "Captcha would be required for {Operation}, store {StoreId}; signals: {Signals}. Mode is Report, the request runs. {Skipped} more since the last record",
                request.Operation, settings.StoreId, string.Join(", ", signals), skipped);
        }

        Record(request, settings, "would-require");
    }

    public void Rejected(CaptchaRequest request, CaptchaSettings settings, CaptchaCheckResult result, IList<string> signals)
    {
        if (IsDue(EventIds.Rejected, $"{request.Operation}:{result.Status}", out var skipped))
        {
            logger.LogWarning(EventIds.Rejected, "CaptchaRejected {Operation}, store {StoreId}: {Status} ({Reason}); mode {Mode}, provider {Provider}, signals: {Signals}. {Skipped} more since the last record",
                request.Operation, settings.StoreId, result.Status, result.Message, settings.Mode, result.Provider, string.Join(", ", signals), skipped);
        }

        Record(request, settings, result.ResultHeaderValue);
    }

    public void CountersUnavailable(CaptchaRequest request, Exception exception)
    {
        if (IsDue(EventIds.CountersUnavailable, request.Operation, out var skipped))
        {
            logger.LogError(EventIds.CountersUnavailable, exception, "Captcha counters are not available; the {Operation} request is treated as suspicious. {Skipped} more since the last record", request.Operation, skipped);
        }
    }

    public void SharedCountersUnavailable(Exception exception)
    {
        if (IsDue(EventIds.SharedCountersUnavailable, string.Empty, out var skipped))
        {
            logger.LogError(EventIds.SharedCountersUnavailable, exception, "Captcha counters in Redis are not available; this instance counts in its own memory meanwhile. {Skipped} more since the last record", skipped);
        }
    }

    public void CheckFailed(CaptchaRequest request, Exception exception)
    {
        if (IsDue(EventIds.CheckFailed, request.Operation, out var skipped))
        {
            logger.LogError(EventIds.CheckFailed, exception, "Captcha check of {Operation} failed. {Skipped} more since the last record", request.Operation, skipped);
        }
    }

    public void ProviderMissing(string provider)
    {
        if (IsDue(EventIds.ProviderMissing, provider, out var skipped))
        {
            logger.LogError(EventIds.ProviderMissing, "Captcha provider {Provider} is not available. Check the Captcha.Provider setting. {Skipped} more since the last record", provider, skipped);
        }
    }

    private bool IsDue(EventId eventId, string key, out long skipped)
    {
        return _throttles.GetOrAdd($"{eventId.Id}:{key}", _ => new Throttle()).IsDue(timeProvider.GetUtcNow(), out skipped);
    }

    private void Record(CaptchaRequest request, CaptchaSettings settings, string result)
    {
        metrics.Record(request.Operation, result, settings.Mode, settings.Provider);
    }

    private sealed class Throttle
    {
        private readonly System.Threading.Lock _lock = new();
        private DateTimeOffset _nextAt;
        private long _skipped;

        public bool IsDue(DateTimeOffset now, out long skipped)
        {
            lock (_lock)
            {
                if (now < _nextAt)
                {
                    _skipped++;
                    skipped = 0;
                    return false;
                }

                skipped = _skipped;
                _skipped = 0;
                _nextAt = now + _interval;
                return true;
            }
        }
    }
}
