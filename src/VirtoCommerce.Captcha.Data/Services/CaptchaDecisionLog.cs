using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Writes every decision of the captcha guard to the log and to the captcha.validations counter.
/// No login, e-mail or token in the log: the operation, scope and reason are enough to see an attack and tune thresholds.
/// </summary>
public class CaptchaDecisionLog(CaptchaMetrics metrics, ILogger<CaptchaGuard> logger)
{
    public void Bypassed(CaptchaRequest request, CaptchaSettings settings) => Record(request, settings, "bypass");

    public void NotRequired(CaptchaRequest request, CaptchaSettings settings) => Record(request, settings, "not-required");

    public void Passed(CaptchaRequest request, CaptchaSettings settings) => Record(request, settings, "passed");

    public void WouldRequire(CaptchaRequest request, CaptchaSettings settings, IList<string> signals)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Captcha would be required for {Operation} in scope {ScopeType} {ScopeId}; signals: {Signals}. Mode is Report, the request runs.",
                request.Operation, request.ScopeType, request.ScopeId, string.Join(", ", signals));
        }

        Record(request, settings, "would-require");
    }

    public void Rejected(CaptchaRequest request, CaptchaSettings settings, CaptchaCheckResult result, IList<string> signals)
    {
        logger.LogWarning("CaptchaRejected {Operation} in scope {ScopeType} {ScopeId}: {Status} ({Reason}); mode {Mode}, provider {Provider}, signals: {Signals}",
            request.Operation, request.ScopeType, request.ScopeId, result.Status, result.Message, settings.Mode, result.Provider, string.Join(", ", signals));
        Record(request, settings, result.ResultHeaderValue);
    }

    public void CountersUnavailable(CaptchaRequest request, Exception exception)
    {
        logger.LogError(exception, "Captcha counters are not available; the {Operation} request is treated as suspicious", request.Operation);
    }

    public void CheckFailed(CaptchaRequest request, Exception exception)
    {
        logger.LogError(exception, "Captcha check of {Operation} failed", request.Operation);
    }

    private void Record(CaptchaRequest request, CaptchaSettings settings, string result)
    {
        metrics.Record(request.Operation, result, settings.Mode, settings.Provider);
    }
}
