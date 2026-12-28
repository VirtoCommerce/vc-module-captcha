using System;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// The counters of failed sign-ins: per account, per address and in total. An account is counted by the name that was typed.
/// Counting its login and e-mail together would tell an anonymous caller which names belong to a real account.
/// </summary>
public class SignInFailureCounter(ICaptchaCounterStore counters)
{
    public async Task AddAsync(string userName, string clientIp, AdaptiveCaptchaSettings settings)
    {
        var window = settings.Window > TimeSpan.Zero ? settings.Window : TimeSpan.FromMinutes(15);

        // Failures without an address share one counter, so they are limited in the total like any single address
        var failuresFromIp = await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerIp(clientIp), window);
        if (failuresFromIp <= settings.FailedSignInsTotalPerIp)
        {
            await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsTotal, window);
        }

        await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerAccount(userName), window);
    }

    public Task ResetAccountAsync(string userName) => counters.ResetAsync(CaptchaCounterKeys.FailedSignInsPerAccount(userName));
}
