using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security.SignInLog;

namespace VirtoCommerce.Captcha.Data.Handlers;

/// <summary>
/// Counts failed sign-ins per account, per address and in total for the adaptive mode; a successful sign-in clears the account's count.
/// </summary>
public class SignInAttemptCaptchaHandler(
    ICaptchaCounterStore counters,
    ICaptchaSettingsResolver settingsResolver,
    ICaptchaStoreLookup storeLookup,
    IClientIpResolver clientIpResolver,
    IHttpContextAccessor httpContextAccessor,
    IOptions<CaptchaOptions> options,
    ILogger<SignInAttemptCaptchaHandler> logger) : IEventHandler<UserSignInAttemptEvent>
{
    public async Task Handle(UserSignInAttemptEvent message)
    {
        // Impersonation and other operator actions are not anonymous sign-ins
        if (message == null || string.IsNullOrWhiteSpace(message.UserName) || !string.IsNullOrEmpty(message.OperatorUserId))
        {
            return;
        }

        if (!options.Value.Enabled)
        {
            return;
        }

        // The event is published inside the sign-in request: a counter failure must never turn a sign-in into an error
        try
        {
            await CountAsync(message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Captcha could not count a sign-in attempt");
        }
    }

    private async Task CountAsync(UserSignInAttemptEvent message)
    {
        if (message.Succeeded)
        {
            await counters.ResetAsync(CaptchaCounterKeys.FailedSignInsPerAccount(message.UserName));
            return;
        }

        var settings = await settingsResolver.ResolveAsync(null, null);
        // The attempt does not name its store, so one store with a captcha is enough to count
        if (settings.Mode.EqualsMode(ModuleConstants.Modes.Off) && !await storeLookup.IsAnyStoreProtectedAsync())
        {
            return;
        }

        var window = settings.Adaptive.Window > TimeSpan.Zero ? settings.Adaptive.Window : TimeSpan.FromMinutes(15);

        await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerAccount(message.UserName), window);

        // Failures without an address share one counter, so they are limited in the total like any single address
        var clientIp = clientIpResolver.GetClientIp(httpContextAccessor.HttpContext);
        var failuresFromIp = await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerIp(clientIp), window);
        if (failuresFromIp <= settings.Adaptive.FailedSignInsTotalPerIp)
        {
            await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsTotal, window);
        }
    }
}
