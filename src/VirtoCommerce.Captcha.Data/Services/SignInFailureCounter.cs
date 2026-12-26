using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInLog;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// The counters of failed sign-ins: per account, per address and in total.
/// </summary>
public class SignInFailureCounter(ICaptchaCounterStore counters, Func<UserManager<ApplicationUser>> userManagerFactory)
{
    public async Task AddAsync(UserSignInAttemptEvent attempt, string clientIp, AdaptiveCaptchaSettings settings)
    {
        var window = settings.Window > TimeSpan.Zero ? settings.Window : TimeSpan.FromMinutes(15);

        // Failures without an address share one counter, so they are limited in the total like any single address
        var failuresFromIp = await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerIp(clientIp), window);
        if (failuresFromIp <= settings.FailedSignInsTotalPerIp)
        {
            await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsTotal, window);
        }

        foreach (var key in await GetAccountKeysAsync(attempt))
        {
            await counters.IncrementAsync(key, window);
        }
    }

    public async Task ResetAccountAsync(UserSignInAttemptEvent attempt)
    {
        foreach (var key in await GetAccountKeysAsync(attempt))
        {
            await counters.ResetAsync(key);
        }
    }

    /// <summary>
    /// The platform accepts both the login and the e-mail of an account. A failure counts under both, so switching between them
    /// gives no extra attempts. The check itself reads only the typed name: it runs before the account is looked up.
    /// </summary>
    private async Task<IList<string>> GetAccountKeysAsync(UserSignInAttemptEvent attempt)
    {
        var names = new List<string> { attempt.UserName };

        if (!string.IsNullOrEmpty(attempt.UserId))
        {
            using var userManager = userManagerFactory();
            var user = await userManager.FindByIdAsync(attempt.UserId);
            names.Add(user?.UserName);
            names.Add(user?.Email);
        }

        return names.Where(x => !string.IsNullOrWhiteSpace(x)).Select(CaptchaCounterKeys.FailedSignInsPerAccount).Distinct().ToList();
    }
}
