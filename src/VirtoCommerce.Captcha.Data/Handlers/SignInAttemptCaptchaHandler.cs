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
    SignInFailureCounter failureCounter,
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

        if (!options.Value.Enabled || IsNotAnAttempt(message))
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

    /// <summary>
    /// A sign-out proves no password, and "enter your code" follows a correct one.
    /// The other reasons are counted even when the password was right: the caller only sees "failed", and a captcha that never comes would tell the difference.
    /// </summary>
    private static bool IsNotAnAttempt(UserSignInAttemptEvent message)
    {
        return message.SignInType == SignInType.Logout ||
               (!message.Succeeded && message.FailureReason == SignInFailureReason.RequiresTwoFactor);
    }

    private async Task CountAsync(UserSignInAttemptEvent message)
    {
        var settings = await settingsResolver.ResolveAsync(null, null);
        // The attempt does not name its store, so one store with a captcha is enough to count
        if (settings.Mode.EqualsMode(ModuleConstants.Modes.Off) && !await storeLookup.IsAnyStoreProtectedAsync())
        {
            return;
        }

        if (message.Succeeded)
        {
            await failureCounter.ResetAccountAsync(message.UserName);
            return;
        }

        await failureCounter.AddAsync(message.UserName, clientIpResolver.GetClientIp(httpContextAccessor.HttpContext), settings.Adaptive);
    }
}
