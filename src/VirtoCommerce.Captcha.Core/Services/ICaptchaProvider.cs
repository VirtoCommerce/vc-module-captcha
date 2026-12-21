using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;

namespace VirtoCommerce.Captcha.Core.Services;

/// <summary>
/// Checks a widget token with one captcha provider. Register another implementation to add a provider.
/// </summary>
public interface ICaptchaProvider
{
    string Name { get; }

    /// <summary>
    /// True when the provider returns a score the guard compares with MinScore (reCAPTCHA v3).
    /// </summary>
    bool HasScore { get; }

    Task<CaptchaVerification> VerifyAsync(CaptchaVerificationRequest request, CancellationToken cancellationToken);
}
