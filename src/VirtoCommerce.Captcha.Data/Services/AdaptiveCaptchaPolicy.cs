using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Asks for a captcha only when the activity looks automated. Each signal has its own threshold; any one is enough:
/// failed sign-ins per account, per address and across all accounts, protected requests per address, messages to one e-mail address,
/// a burst of one operation, and a rejected token from the address shortly before.
/// </summary>
public class AdaptiveCaptchaPolicy(ICaptchaCounterStore counters) : IAdaptiveCaptchaPolicy
{
    public const string FailedSignInsPerAccountSignal = "failed-sign-ins-per-account";
    public const string FailedSignInsPerIpSignal = "failed-sign-ins-per-ip";
    public const string FailedSignInsTotalSignal = "failed-sign-ins-total";
    public const string RequestsPerIpSignal = "requests-per-ip";
    public const string MessagesPerAddressSignal = "messages-per-address";
    public const string RequestsPerScopeSignal = "requests-per-scope";
    public const string InvalidTokenSignal = "recent-invalid-token";

    public async Task<IList<string>> EvaluateAsync(CaptchaRequest request, string clientIp, AdaptiveCaptchaSettings settings)
    {
        var signals = new List<string>();
        var isSignIn = request.Operation.StartsWith(CaptchaConstants.Operations.SignInPrefix, StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(clientIp))
        {
            await AddIpSignalsAsync(signals, clientIp, isSignIn, settings);
        }

        if (!string.IsNullOrWhiteSpace(request.Subject))
        {
            await AddSubjectSignalAsync(signals, request, isSignIn, settings);
        }

        // One password tried on many accounts from many addresses stays under both limits above
        if (isSignIn && await counters.GetAsync(CaptchaCounterKeys.FailedSignInsTotal) >= settings.FailedSignInsTotal)
        {
            signals.Add(FailedSignInsTotalSignal);
        }

        var scopeRequests = await counters.IncrementAsync(CaptchaCounterKeys.RequestsPerOperation(request.Operation), TimeSpan.FromHours(1));
        if (scopeRequests > settings.RequestsPerOperationPerHour)
        {
            signals.Add(RequestsPerScopeSignal);
        }

        return signals;
    }

    public Task RegisterInvalidTokenAsync(string clientIp, AdaptiveCaptchaSettings settings)
    {
        return string.IsNullOrEmpty(clientIp)
            ? Task.CompletedTask
            : counters.IncrementAsync(CaptchaCounterKeys.InvalidTokenFromIp(clientIp), settings.Window);
    }

    private async Task AddIpSignalsAsync(List<string> signals, string clientIp, bool isSignIn, AdaptiveCaptchaSettings settings)
    {
        var requests = await counters.IncrementAsync(CaptchaCounterKeys.RequestsPerIp(clientIp), settings.Window);
        if (requests > settings.RequestsPerIp)
        {
            signals.Add(RequestsPerIpSignal);
        }

        if (await counters.GetAsync(CaptchaCounterKeys.InvalidTokenFromIp(clientIp)) > 0)
        {
            signals.Add(InvalidTokenSignal);
        }

        if (isSignIn && await counters.GetAsync(CaptchaCounterKeys.FailedSignInsPerIp(clientIp)) >= settings.FailedSignInsPerIp)
        {
            signals.Add(FailedSignInsPerIpSignal);
        }
    }

    private async Task AddSubjectSignalAsync(List<string> signals, CaptchaRequest request, bool isSignIn, AdaptiveCaptchaSettings settings)
    {
        if (isSignIn)
        {
            // Failures are counted by the sign-in event handler; a success resets the count
            if (await counters.GetAsync(CaptchaCounterKeys.FailedSignInsPerAccount(request.Subject)) >= settings.FailedSignInsPerAccount)
            {
                signals.Add(FailedSignInsPerAccountSignal);
            }

            return;
        }

        // Registration, password reset and verification send e-mails: limit them per address whatever the client's IP is
        var messages = await counters.IncrementAsync(CaptchaCounterKeys.MessagesPerAddress(request.Operation, request.Subject), settings.Window);
        if (messages > settings.MessagesPerAddress)
        {
            signals.Add(MessagesPerAddressSignal);
        }
    }
}
