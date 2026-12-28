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
    public const string RequestsPerOperationSignal = "requests-per-operation";
    public const string InvalidTokenSignal = "recent-invalid-token";

    private static readonly TimeSpan _operationWindow = TimeSpan.FromHours(1);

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
        if (isSignIn)
        {
            await AddIfReachedAsync(signals, FailedSignInsTotalSignal, CaptchaCounterKeys.FailedSignInsTotal, settings.FailedSignInsTotal);
        }
        else
        {
            await AddOperationSignalAsync(signals, request.Operation, clientIp, settings);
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
            signals.Add(Describe(RequestsPerIpSignal, requests, settings.RequestsPerIp));
        }

        if (await counters.GetAsync(CaptchaCounterKeys.InvalidTokenFromIp(clientIp)) > 0)
        {
            signals.Add(InvalidTokenSignal);
        }

        if (isSignIn)
        {
            await AddIfReachedAsync(signals, FailedSignInsPerIpSignal, CaptchaCounterKeys.FailedSignInsPerIp(clientIp), settings.FailedSignInsPerIp);
        }
    }

    private async Task AddSubjectSignalAsync(List<string> signals, CaptchaRequest request, bool isSignIn, AdaptiveCaptchaSettings settings)
    {
        if (isSignIn)
        {
            // Failures are counted by the sign-in event handler; a success resets the count
            await AddIfReachedAsync(signals, FailedSignInsPerAccountSignal, CaptchaCounterKeys.FailedSignInsPerAccount(request.Subject), settings.FailedSignInsPerAccount);
            return;
        }

        // Registration, password reset and verification send e-mails: limit them per address whatever the client's IP is
        var messages = await counters.IncrementAsync(CaptchaCounterKeys.MessagesPerAddress(request.Operation, request.Subject), settings.Window);
        if (messages > settings.MessagesPerAddress)
        {
            signals.Add(Describe(MessagesPerAddressSignal, messages, settings.MessagesPerAddress));
        }
    }

    /// <summary>
    /// A burst of one operation from many addresses. Sign-ins are left out: an ordinary busy hour has many, and their failures are counted instead.
    /// Requests that need a captcha anyway, and those beyond the share of one address, do not add to the count,
    /// so a single client cannot turn the captcha on for everyone.
    /// </summary>
    private async Task AddOperationSignalAsync(List<string> signals, string operation, string clientIp, AdaptiveCaptchaSettings settings)
    {
        var key = CaptchaCounterKeys.RequestsPerOperation(operation);
        // Requests without an address share one counter, like any single address
        var isCounted = signals.Count == 0 &&
                        await counters.IncrementAsync(CaptchaCounterKeys.RequestsPerOperationFromIp(operation, clientIp), _operationWindow) <= settings.RequestsPerIp;

        var requests = isCounted ? await counters.IncrementAsync(key, _operationWindow) : await counters.GetAsync(key) + 1;
        if (requests > settings.RequestsPerOperationPerHour)
        {
            signals.Add(Describe(RequestsPerOperationSignal, requests, settings.RequestsPerOperationPerHour));
        }
    }

    private async Task AddIfReachedAsync(List<string> signals, string signal, string key, int limit)
    {
        var value = await counters.GetAsync(key);
        if (value >= limit)
        {
            signals.Add(Describe(signal, value, limit));
        }
    }

    // The value next to its limit is what an administrator tunes the thresholds by
    private static string Describe(string signal, long value, int limit) => $"{signal} {value}/{limit}";
}
