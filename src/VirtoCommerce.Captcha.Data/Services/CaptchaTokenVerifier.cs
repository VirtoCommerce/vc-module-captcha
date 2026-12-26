using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Providers;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Checks a token with the configured provider and accepts it once, for the operation it was issued for and with a high enough score.
/// </summary>
public class CaptchaTokenVerifier(
    IEnumerable<ICaptchaProvider> providers,
    ICaptchaCounterStore counters,
    IOptions<CaptchaOptions> options,
    ILogger<CaptchaTokenVerifier> logger)
{
    private const string UsedTokenMessage = "The captcha token was used before.";

    private static readonly TimeSpan _usedTokenLifetime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Returns the status and, for a refusal, the reason. The secret key of <paramref name="verificationRequest"/> is filled in here.
    /// </summary>
    public async Task<(CaptchaCheckStatus Status, string Message)> VerifyAsync(CaptchaRequest request, CaptchaSettings settings, CaptchaVerificationRequest verificationRequest, string action, CancellationToken cancellationToken)
    {
        var provider = FindProvider(settings.Provider);
        if (provider == null)
        {
            return (CaptchaCheckStatus.Unavailable, "The captcha provider is not configured.");
        }

        verificationRequest.SecretKey = GetSecretKey(provider, request);

        // A token works once. Test secrets accept one fixed dummy token for everyone, so the check would refuse every second test request.
        // Only accepted tokens are remembered: a junk token never takes room in the counters
        var isTestSecret = CaptchaTestKeys.IsTestSecret(verificationRequest.SecretKey);
        var usedTokenKey = isTestSecret ? null : CaptchaCounterKeys.UsedToken(verificationRequest.Token);
        if (usedTokenKey != null && await counters.GetAsync(usedTokenKey) > 0)
        {
            return (CaptchaCheckStatus.Invalid, UsedTokenMessage);
        }

        var verification = await provider.VerifyAsync(verificationRequest, cancellationToken);

        var (status, message) = Judge(provider, verification, settings, action, isTestSecret);
        if (status != CaptchaCheckStatus.Passed)
        {
            return (status, message);
        }

        if (usedTokenKey != null && !await TryUseAsync(verificationRequest.Token, verification))
        {
            return (CaptchaCheckStatus.Invalid, UsedTokenMessage);
        }

        return (CaptchaCheckStatus.Passed, null);
    }

    private async Task<bool> TryUseAsync(string token, CaptchaVerification verification)
    {
        var key = CaptchaCounterKeys.UsedToken(string.IsNullOrEmpty(verification.TokenId) ? token : verification.TokenId);
        var lifetime = verification.TokenLifetime > _usedTokenLifetime ? verification.TokenLifetime.Value : _usedTokenLifetime;

        return await counters.IncrementAsync(key, lifetime) == 1;
    }

    private ICaptchaProvider FindProvider(string name)
    {
        var provider = providers.LastOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (provider != null && (provider is not SimulatorCaptchaProvider || options.Value.Simulator.Enabled))
        {
            return provider;
        }

        logger.LogError("Captcha provider {Provider} is not available. Check the Captcha.Provider setting{Hint}.",
            name, name == ModuleConstants.Providers.Simulator ? " and Captcha:Simulator:Enabled in the application settings" : string.Empty);
        return null;
    }

    private string GetSecretKey(ICaptchaProvider provider, CaptchaRequest request)
    {
        var storeId = string.Equals(request.ScopeType, ModuleConstants.StoreSettingsType, StringComparison.OrdinalIgnoreCase) ? request.ScopeId : null;
        return options.Value.GetProviderOptions(provider.Name, storeId)?.SecretKey;
    }

    private static (CaptchaCheckStatus Status, string Message) Judge(ICaptchaProvider provider, CaptchaVerification verification, CaptchaSettings settings, string action, bool isTestSecret)
    {
        if (verification.Unavailable)
        {
            return (CaptchaCheckStatus.Unavailable, "The captcha provider could not check the token.");
        }

        if (!verification.Success)
        {
            return (CaptchaCheckStatus.Invalid, $"The captcha token was rejected ({string.Join(", ", verification.ErrorCodes)}).");
        }

        if (!IsIssuedFor(action, provider, verification, isTestSecret))
        {
            return (CaptchaCheckStatus.Invalid, "The captcha token was issued for another action.");
        }

        // A scoring provider without a score (a v2 secret configured for v3, for example) does not pass
        if (provider.HasScore && (!verification.Score.HasValue || verification.Score.Value < settings.MinScore))
        {
            return (CaptchaCheckStatus.Invalid, "The captcha score is missing or too low.");
        }

        return (CaptchaCheckStatus.Passed, null);
    }

    // A token is bound to the operation it was issued for. Test secrets return no action, so the check is skipped only for them
    private static bool IsIssuedFor(string action, ICaptchaProvider provider, CaptchaVerification verification, bool isTestSecret)
    {
        var actionRequired = provider.Name is ModuleConstants.Providers.Turnstile or ModuleConstants.Providers.ReCaptchaV3 or ModuleConstants.Providers.Altcha && !isTestSecret;
        if (!actionRequired && string.IsNullOrEmpty(verification.Action))
        {
            return true;
        }

        return string.Equals(verification.Action, action, StringComparison.Ordinal);
    }
}
