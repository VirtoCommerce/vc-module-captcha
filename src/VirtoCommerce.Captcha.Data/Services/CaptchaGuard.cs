using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Providers;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// The captcha guard of the platform: decides by the mode of the scope (Off, Report, Adaptive, Always) whether the request needs a token,
/// and checks the token with the configured provider. Refuses when the provider cannot be reached (fail closed).
/// </summary>
public class CaptchaGuard(
    ICaptchaSettingsResolver settingsResolver,
    IAdaptiveCaptchaPolicy adaptivePolicy,
    IEnumerable<ICaptchaProvider> providers,
    ICaptchaCounterStore counters,
    IClientIpResolver clientIpResolver,
    IHttpContextAccessor httpContextAccessor,
    IOptions<CaptchaOptions> options,
    CaptchaMetrics metrics,
    ILogger<CaptchaGuard> logger) : ICaptchaGuard
{
    private static readonly TimeSpan _usedTokenLifetime = TimeSpan.FromMinutes(10);

    public async Task<CaptchaCheckResult> CheckAsync(CaptchaRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!options.Value.Enabled || string.IsNullOrEmpty(request.Operation))
        {
            return CaptchaCheckResult.NotRequired;
        }

        var settings = await settingsResolver.ResolveAsync(request.ScopeType, request.ScopeId);
        var mode = settings.Mode ?? ModuleConstants.Modes.Off;

        if (mode.EqualsMode(ModuleConstants.Modes.Off) || !settings.ProtectedOperations.Contains(request.Operation))
        {
            return CaptchaCheckResult.NotRequired;
        }

        var httpContext = httpContextAccessor.HttpContext;
        var user = httpContext?.User;
        if (user?.Identity?.IsAuthenticated == true && user.HasGlobalPermission(ModuleConstants.Security.Permissions.Bypass))
        {
            metrics.Record(request.Operation, "bypass", mode, settings.Provider);
            return CaptchaCheckResult.NotRequired;
        }

        var clientIp = clientIpResolver.GetClientIp(httpContext);

        IList<string> signals = [];
        var required = mode.EqualsMode(ModuleConstants.Modes.Always);
        if (!required)
        {
            try
            {
                signals = await adaptivePolicy.EvaluateAsync(request, clientIp, settings.Adaptive);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Without its counters the adaptive mode cannot judge the request: Report lets it run, Adaptive asks for a captcha
                logger.LogError(ex, "Captcha counters are not available; the {Operation} request is treated as suspicious", request.Operation);
                signals = ["counters-unavailable"];
            }

            required = signals.Count > 0;
        }

        if (!required)
        {
            metrics.Record(request.Operation, "not-required", mode, settings.Provider);
            return CaptchaCheckResult.NotRequired;
        }

        if (mode.EqualsMode(ModuleConstants.Modes.Report))
        {
            logger.LogInformation("Captcha would be required for {Operation} in scope {ScopeType} {ScopeId}; signals: {Signals}. Mode is Report, the request runs.",
                request.Operation, request.ScopeType, request.ScopeId, string.Join(", ", signals));
            metrics.Record(request.Operation, "would-require", mode, settings.Provider);
            return CaptchaCheckResult.NotRequired;
        }

        var result = new CaptchaCheckResult
        {
            Provider = settings.Provider,
            SiteKey = settings.Provider == ModuleConstants.Providers.Simulator ? SimulatorCaptchaProvider.SiteKey : settings.SiteKey,
            Action = ToProviderAction(request.Operation),
        };

        var token = string.IsNullOrWhiteSpace(request.Token) ? httpContext?.Request.GetCaptchaToken() : request.Token.Trim();
        if (string.IsNullOrEmpty(token))
        {
            result.Status = CaptchaCheckStatus.Required;
            result.Message = signals.Count > 0 ? "Unusual activity: confirm you are not a robot." : "This operation needs a captcha.";
            return Reject(request, result, mode, signals);
        }

        try
        {
            await VerifyAsync(request, settings, token, clientIp, result, cancellationToken);

            if (result.Status == CaptchaCheckStatus.Invalid)
            {
                await adaptivePolicy.RegisterInvalidTokenAsync(clientIp, settings.Adaptive);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Captcha check of {Operation} failed", request.Operation);
            result.Status = CaptchaCheckStatus.Unavailable;
            result.Message = "The captcha check failed.";
        }

        if (result.IsRejected)
        {
            return Reject(request, result, mode, signals);
        }

        metrics.Record(request.Operation, "passed", mode, settings.Provider);
        return result;
    }

    private async Task VerifyAsync(CaptchaRequest request, CaptchaSettings settings, string token, string clientIp, CaptchaCheckResult result, CancellationToken cancellationToken)
    {
        var provider = providers.LastOrDefault(x => string.Equals(x.Name, settings.Provider, StringComparison.OrdinalIgnoreCase));
        if (provider == null || (provider is SimulatorCaptchaProvider && !options.Value.Simulator.Enabled))
        {
            logger.LogError("Captcha provider {Provider} is not available. Check the Captcha.Provider setting{Hint}.",
                settings.Provider, settings.Provider == ModuleConstants.Providers.Simulator ? " and Captcha:Simulator:Enabled in the application settings" : string.Empty);
            result.Status = CaptchaCheckStatus.Unavailable;
            result.Message = "The captcha provider is not configured.";
            return;
        }

        var storeId = string.Equals(request.ScopeType, ModuleConstants.StoreSettingsType, StringComparison.OrdinalIgnoreCase) ? request.ScopeId : null;
        var secretKey = options.Value.GetProviderOptions(provider.Name, storeId)?.SecretKey;

        // A token works once. Test secrets accept one fixed dummy token for everyone, so the check would refuse every second test request.
        // Only accepted tokens are remembered: a junk token never takes room in the counters
        var isTestSecret = CaptchaTestKeys.IsTestSecret(secretKey);
        var usedTokenKey = isTestSecret ? null : CaptchaCounterKeys.UsedToken(token);
        if (usedTokenKey != null && await counters.GetAsync(usedTokenKey) > 0)
        {
            result.Status = CaptchaCheckStatus.Invalid;
            result.Message = "The captcha token was used before.";
            return;
        }

        var verification = await provider.VerifyAsync(new CaptchaVerificationRequest
        {
            Token = token,
            SecretKey = secretKey,
            SiteKey = result.SiteKey,
            RemoteIp = clientIp,
        }, cancellationToken);

        if (verification.Unavailable)
        {
            result.Status = CaptchaCheckStatus.Unavailable;
            result.Message = "The captcha provider could not check the token.";
            return;
        }

        if (!verification.Success)
        {
            result.Status = CaptchaCheckStatus.Invalid;
            result.Message = $"The captcha token was rejected ({string.Join(", ", verification.ErrorCodes)}).";
            return;
        }

        // A token is bound to the operation it was issued for. Test secrets return no action, so the check is skipped only for them
        var actionRequired = provider.Name is ModuleConstants.Providers.Turnstile or ModuleConstants.Providers.ReCaptchaV3 && !isTestSecret;
        if ((actionRequired || !string.IsNullOrEmpty(verification.Action)) && !string.Equals(verification.Action, result.Action, StringComparison.Ordinal))
        {
            result.Status = CaptchaCheckStatus.Invalid;
            result.Message = "The captcha token was issued for another action.";
            return;
        }

        // A scoring provider without a score (a v2 secret configured for v3, for example) does not pass
        if (provider.HasScore && (!verification.Score.HasValue || verification.Score.Value < settings.MinScore))
        {
            result.Status = CaptchaCheckStatus.Invalid;
            result.Message = "The captcha score is missing or too low.";
            return;
        }

        if (usedTokenKey != null && await counters.IncrementAsync(usedTokenKey, _usedTokenLifetime) > 1)
        {
            result.Status = CaptchaCheckStatus.Invalid;
            result.Message = "The captcha token was used before.";
            return;
        }

        result.Status = CaptchaCheckStatus.Passed;
    }

    private CaptchaCheckResult Reject(CaptchaRequest request, CaptchaCheckResult result, string mode, IList<string> signals)
    {
        // No login, e-mail or token in the log: the operation, scope and reason are enough to see an attack and tune thresholds
        logger.LogWarning("CaptchaRejected {Operation} in scope {ScopeType} {ScopeId}: {Status} ({Reason}); mode {Mode}, provider {Provider}, signals: {Signals}",
            request.Operation, request.ScopeType, request.ScopeId, result.Status, result.Message, mode, result.Provider, string.Join(", ", signals));
        metrics.Record(request.Operation, result.ResultHeaderValue, mode, result.Provider);
        return result;
    }

    /// <summary>
    /// The action name passed to the widget: letters, digits and underscores only, at most 32 characters (Turnstile and reCAPTCHA limits).
    /// </summary>
    public static string ToProviderAction(string operation)
    {
        var builder = new StringBuilder(operation.Length);
        foreach (var c in operation)
        {
            builder.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        }

        return builder.Length > 32 ? builder.ToString(0, 32) : builder.ToString();
    }
}

internal static class CaptchaModeExtensions
{
    public static bool EqualsMode(this string mode, string expected) => string.Equals(mode, expected, StringComparison.OrdinalIgnoreCase);
}
