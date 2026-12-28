using System;
using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Shared counters that never hold a sign-in back: a call gets a quarter of a second, and while Redis does not answer
/// each instance counts in its own memory. During that time a limit works per instance, and a used token could pass once more on another one.
/// </summary>
public class ResilientCaptchaCounterStore(
    ICaptchaCounterStore shared,
    MemoryCaptchaCounterStore memory,
    TimeProvider timeProvider,
    CaptchaDecisionLog decisionLog) : ICaptchaCounterStore
{
    private static readonly TimeSpan _callTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan _retryInterval = TimeSpan.FromSeconds(5);

    private long _retryAtTicks;

    public async Task<long> IncrementAsync(string key, TimeSpan window)
    {
        var (isAnswered, value) = await TryAsync(() => shared.IncrementAsync(key, window));
        return isAnswered ? value : await memory.IncrementAsync(key, window);
    }

    public async Task<long> GetAsync(string key)
    {
        var (isAnswered, value) = await TryAsync(() => shared.GetAsync(key));
        // What was counted during an outage still holds after it, used tokens above all
        var remembered = await memory.GetAsync(key);
        return isAnswered ? Math.Max(value, remembered) : remembered;
    }

    public async Task ResetAsync(string key)
    {
        await memory.ResetAsync(key);
        await TryAsync(async () =>
        {
            await shared.ResetAsync(key);
            return 0L;
        });
    }

    private async Task<(bool IsAnswered, long Value)> TryAsync(Func<Task<long>> call)
    {
        if (timeProvider.GetUtcNow().UtcTicks < Interlocked.Read(ref _retryAtTicks))
        {
            return (false, 0);
        }

        Task<long> task = null;
        try
        {
            task = call();
            return (true, await task.WaitAsync(_callTimeout, timeProvider));
        }
        catch (Exception ex)
        {
            // The abandoned call may still fail later: its exception is looked at, so it does not surface as unobserved
            _ = task?.ContinueWith(x => x.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            Interlocked.Exchange(ref _retryAtTicks, (timeProvider.GetUtcNow() + _retryInterval).UtcTicks);
            decisionLog.SharedCountersUnavailable(ex);
            return (false, 0);
        }
    }
}
