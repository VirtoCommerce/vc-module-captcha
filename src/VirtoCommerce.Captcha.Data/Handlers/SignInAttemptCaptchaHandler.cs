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
/// Counts failed sign-ins per account and per address for the adaptive mode; a successful sign-in clears the account's count.
/// </summary>
public class SignInAttemptCaptchaHandler(
    ICaptchaCounterStore counters,
    ICaptchaSettingsResolver settingsResolver,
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
        if (string.Equals(settings.Mode, ModuleConstants.Modes.Off, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var window = settings.Adaptive.Window > TimeSpan.Zero ? settings.Adaptive.Window : TimeSpan.FromMinutes(15);

        await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerAccount(message.UserName), window);

        var clientIp = clientIpResolver.GetClientIp(httpContextAccessor.HttpContext);
        if (!string.IsNullOrEmpty(clientIp))
        {
            await counters.IncrementAsync(CaptchaCounterKeys.FailedSignInsPerIp(clientIp), window);
        }
    }
}
