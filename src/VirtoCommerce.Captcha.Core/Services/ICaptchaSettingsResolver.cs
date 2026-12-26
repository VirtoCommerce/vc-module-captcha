using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;

namespace VirtoCommerce.Captcha.Core.Services;

public interface ICaptchaSettingsResolver
{
    /// <summary>
    /// The settings for a scope: a store's own values where it has them, the global ones otherwise (also for an unknown store).
    /// </summary>
    Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId);
}
