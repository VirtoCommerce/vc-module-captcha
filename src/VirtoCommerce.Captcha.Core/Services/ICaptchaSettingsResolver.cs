using System.Collections.Generic;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Captcha.Core.Services;

public interface ICaptchaSettingsResolver
{
    /// <summary>
    /// The settings for a scope: a store's own values where it has them, the global ones otherwise (also for an unknown store).
    /// The scope type "Store" without an id means that the store is not known yet: the strictest settings of all stores apply.
    /// </summary>
    Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId);

    /// <summary>
    /// The settings as they will be once <paramref name="pending"/> is saved. A pending entry without a value resets the setting to its default.
    /// For administrators' changes only: it reads the settings of the given store whether or not such a store exists.
    /// </summary>
    Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId, IReadOnlyCollection<ObjectSettingEntry> pending);
}
