using System;
using System.Threading.Tasks;

namespace VirtoCommerce.Captcha.Core.Services;

/// <summary>
/// Fixed-window counters for the adaptive signals and for used tokens: in Redis when the platform has it, in memory otherwise.
/// </summary>
public interface ICaptchaCounterStore
{
    /// <summary>
    /// Adds one and returns the new value. The window starts with the first increment.
    /// </summary>
    Task<long> IncrementAsync(string key, TimeSpan window);

    Task<long> GetAsync(string key);

    Task ResetAsync(string key);
}
