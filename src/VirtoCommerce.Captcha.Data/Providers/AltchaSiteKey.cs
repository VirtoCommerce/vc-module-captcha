using System;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;

namespace VirtoCommerce.Captcha.Data.Providers;

/// <summary>
/// ALTCHA has no public key, but the clients send the site key back when they ask for a task: it tells which HMAC key signs it.
/// </summary>
public static class AltchaSiteKey
{
    public const string Global = "altcha";

    private const string StorePrefix = Global + ":";

    /// <summary>
    /// A store is named only when it has a key of its own.
    /// </summary>
    public static string Create(CaptchaOptions options, string scopeType, string scopeId)
    {
        var isStore = string.Equals(scopeType, ModuleConstants.StoreSettingsType, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(scopeId);
        return isStore && !ReferenceEquals(options.GetProviderOptions(ModuleConstants.Providers.Altcha, scopeId), options.Altcha)
            ? StorePrefix + scopeId
            : Global;
    }

    public static string GetStoreId(string siteKey)
    {
        return siteKey?.StartsWith(StorePrefix, StringComparison.Ordinal) == true ? siteKey[StorePrefix.Length..] : null;
    }
}
