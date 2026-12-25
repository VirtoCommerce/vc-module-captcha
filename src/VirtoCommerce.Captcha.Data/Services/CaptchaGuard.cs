using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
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
    CaptchaTokenVerifier tokenVerifier,
    IClientIpResolver clientIpResolver,
    IHttpContextAccessor httpContextAccessor,
    IOptions<CaptchaOptions> options,
    CaptchaDecisionLog decisionLog) : ICaptchaGuard
{
    // The Turnstile limit
    private const int MaxActionLength = 32;

    public Task<CaptchaCheckResult> CheckAsync(CaptchaRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return !options.Value.Enabled || string.IsNullOrEmpty(request.Operation)
            ? Task.FromResult(CaptchaCheckResult.NotRequired)
            : CheckRequestAsync(request, cancellationToken);
    }

    private async Task<CaptchaCheckResult> CheckRequestAsync(CaptchaRequest request, CancellationToken cancellationToken)
    {
        var settings = await settingsResolver.ResolveAsync(request.ScopeType, request.ScopeId);
        if (!IsProtected(request, settings))
        {
            return CaptchaCheckResult.NotRequired;
        }

        var httpContext = httpContextAccessor.HttpContext;
        if (CanBypass(httpContext?.User))
        {
            decisionLog.Bypassed(request, settings);
            return CaptchaCheckResult.NotRequired;
        }

        var clientIp = clientIpResolver.GetClientIp(httpContext);
        var always = settings.Mode.EqualsMode(ModuleConstants.Modes.Always);
        IList<string> signals = always ? [] : await GetSignalsAsync(request, clientIp, settings);

        if (!always && signals.Count == 0)
        {
            decisionLog.NotRequired(request, settings);
            return CaptchaCheckResult.NotRequired;
        }

        if (settings.Mode.EqualsMode(ModuleConstants.Modes.Report))
        {
            decisionLog.WouldRequire(request, settings, signals);
            return CaptchaCheckResult.NotRequired;
        }

        var result = await CheckTokenAsync(request, settings, clientIp, signals, cancellationToken);
        if (result.IsRejected)
        {
            decisionLog.Rejected(request, settings, result, signals);
        }
        else
        {
            decisionLog.Passed(request, settings);
        }

        return result;
    }

    private static bool IsProtected(CaptchaRequest request, CaptchaSettings settings)
    {
        return !string.IsNullOrEmpty(settings.Mode) &&
               !settings.Mode.EqualsMode(ModuleConstants.Modes.Off) &&
               settings.ProtectedOperations.Contains(request.Operation);
    }

    private static bool CanBypass(ClaimsPrincipal user)
    {
        return user?.Identity?.IsAuthenticated == true && user.HasGlobalPermission(ModuleConstants.Security.Permissions.Bypass);
    }

    private async Task<IList<string>> GetSignalsAsync(CaptchaRequest request, string clientIp, CaptchaSettings settings)
    {
        try
        {
            return await adaptivePolicy.EvaluateAsync(request, clientIp, settings.Adaptive);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Without its counters the adaptive mode cannot judge the request: Report lets it run, Adaptive asks for a captcha
            decisionLog.CountersUnavailable(request, ex);
            return ["counters-unavailable"];
        }
    }

    private async Task<CaptchaCheckResult> CheckTokenAsync(CaptchaRequest request, CaptchaSettings settings, string clientIp, IList<string> signals, CancellationToken cancellationToken)
    {
        var result = new CaptchaCheckResult
        {
            Provider = settings.Provider,
            SiteKey = GetSiteKey(request, settings),
            Action = ToProviderAction(request.Operation),
        };

        var token = GetToken(request);
        if (string.IsNullOrEmpty(token))
        {
            result.Status = CaptchaCheckStatus.Required;
            result.Message = signals.Count > 0 ? "Unusual activity: confirm you are not a robot." : "This operation needs a captcha.";
            return result;
        }

        try
        {
            (result.Status, result.Message) = await tokenVerifier.VerifyAsync(request, settings, new CaptchaVerificationRequest
            {
                Token = token,
                SiteKey = result.SiteKey,
                RemoteIp = clientIp,
            }, result.Action, cancellationToken);

            if (result.Status == CaptchaCheckStatus.Invalid)
            {
                await adaptivePolicy.RegisterInvalidTokenAsync(clientIp, settings.Adaptive);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            decisionLog.CheckFailed(request, ex);
            result.Status = CaptchaCheckStatus.Unavailable;
            result.Message = "The captcha check failed.";
        }

        return result;
    }

    private string GetSiteKey(CaptchaRequest request, CaptchaSettings settings)
    {
        return settings.Provider switch
        {
            ModuleConstants.Providers.Simulator => SimulatorCaptchaProvider.SiteKey,
            ModuleConstants.Providers.Altcha => AltchaSiteKey.Create(options.Value, request.ScopeType, request.ScopeId),
            _ => settings.SiteKey,
        };
    }

    private string GetToken(CaptchaRequest request)
    {
        return string.IsNullOrWhiteSpace(request.Token) ? httpContextAccessor.HttpContext?.Request.GetCaptchaToken() : request.Token.Trim();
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

        return builder.Length > MaxActionLength ? builder.ToString(0, MaxActionLength) : builder.ToString();
    }
}

internal static class CaptchaModeExtensions
{
    public static bool EqualsMode(this string mode, string expected) => string.Equals(mode, expected, StringComparison.OrdinalIgnoreCase);
}
