using System.Collections.Generic;
using System.Threading.Tasks;

namespace VirtoCommerce.Captcha.Core.Services;

/// <summary>
/// The stores that have captcha settings or a secret of their own, in the database or in the application configuration.
/// </summary>
public interface ICaptchaStoreLookup
{
    Task<IList<string>> GetStoresWithOwnSettingsAsync();

    /// <summary>
    /// The same stores, up to a minute old: it is asked on every protected request.
    /// </summary>
    Task<IReadOnlyCollection<string>> GetRememberedStoresAsync();

    /// <summary>
    /// True when at least one store turns captcha on for itself. The answer may be up to a minute old: it is asked on every failed sign-in.
    /// </summary>
    Task<bool> IsAnyStoreProtectedAsync();

    /// <summary>
    /// Forgets the remembered answers after a settings change.
    /// </summary>
    void Reset();
}
