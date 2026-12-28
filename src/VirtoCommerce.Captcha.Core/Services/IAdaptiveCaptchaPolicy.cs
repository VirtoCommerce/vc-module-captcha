using System.Collections.Generic;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Captcha.Core.Services;

public interface IAdaptiveCaptchaPolicy
{
    /// <summary>
    /// Counts the request and returns the signals that call for a captcha now; empty when the activity looks normal.
    /// </summary>
    Task<IList<string>> EvaluateAsync(CaptchaRequest request, string clientIp, AdaptiveCaptchaSettings settings);

    /// <summary>
    /// Remembers a rejected token from this address: the next request from it needs a captcha.
    /// </summary>
    Task RegisterInvalidTokenAsync(string clientIp, AdaptiveCaptchaSettings settings);
}
