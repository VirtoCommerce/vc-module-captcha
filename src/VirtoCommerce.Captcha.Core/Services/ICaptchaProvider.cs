using System.Threading;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;

namespace VirtoCommerce.Captcha.Core.Services;

/// <summary>
/// Checks a widget token with one captcha provider. Register another implementation to add a provider:
/// everything the module needs to know about it is here. The members with a body suit a provider that needs no keys.
/// </summary>
public interface ICaptchaProvider
{
    string Name { get; }

    /// <summary>
    /// True when the provider returns a score the guard compares with MinScore (reCAPTCHA v3).
    /// </summary>
    bool HasScore { get; }

    /// <summary>
    /// True when a verified token always names the action it was issued for, so a token without one is refused.
    /// </summary>
    bool IsActionRequired => false;

    /// <summary>
    /// The secret for a store, or the platform's one when the store is null or has none of its own.
    /// </summary>
    string GetSecretKey(string storeId) => null;

    /// <summary>
    /// The key the widget gets. <paramref name="configuredSiteKey"/> comes from the settings.
    /// </summary>
    string GetSiteKey(string configuredSiteKey, string storeId) => configuredSiteKey;

    /// <summary>
    /// What the provider lacks to work, for the administrator, or null when it is ready. Must not contain a secret.
    /// </summary>
    string GetProblem(string siteKey, string storeId) => null;

    Task<CaptchaVerification> VerifyAsync(CaptchaVerificationRequest request, CancellationToken cancellationToken);
}
