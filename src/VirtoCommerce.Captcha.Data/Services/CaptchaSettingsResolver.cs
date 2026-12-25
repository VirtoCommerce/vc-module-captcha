using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Core.Settings;
using static VirtoCommerce.Captcha.Core.ModuleConstants;

namespace VirtoCommerce.Captcha.Data.Services;

public class CaptchaSettingsResolver(ISettingsManager settingsManager) : ICaptchaSettingsResolver
{
    private static readonly char[] _separators = [',', ';', ' ', '\n', '\r', '\t'];

    public async Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId)
    {
        var global = (await settingsManager.GetObjectSettingsAsync(
            Settings.General.AllGeneralSettings.Concat(Settings.Adaptive.AllAdaptiveSettings).Select(x => x.Name))).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

        var result = new CaptchaSettings
        {
            Mode = GetString(global, Settings.General.Mode),
            Provider = GetString(global, Settings.General.Provider),
            SiteKey = GetString(global, Settings.General.SiteKey),
            MinScore = Convert.ToDecimal(GetValue(global, Settings.General.MinScore), CultureInfo.InvariantCulture),
            ProtectedOperations = ParseOperations(GetString(global, Settings.General.ProtectedOperations)),
            Adaptive = new AdaptiveCaptchaSettings
            {
                Window = TimeSpan.FromMinutes(GetInt(global, Settings.Adaptive.WindowMinutes)),
                FailedSignInsPerAccount = GetInt(global, Settings.Adaptive.FailedSignInsPerAccount),
                FailedSignInsPerIp = GetInt(global, Settings.Adaptive.FailedSignInsPerIp),
                RequestsPerIp = GetInt(global, Settings.Adaptive.RequestsPerIp),
                MessagesPerAddress = GetInt(global, Settings.Adaptive.MessagesPerAddress),
                RequestsPerOperationPerHour = GetInt(global, Settings.Adaptive.RequestsPerOperationPerHour),
            },
        };

        if (string.Equals(scopeType, StoreSettingsType, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(scopeId))
        {
            // An unknown store has no values of its own: every setting reads as its default ("Inherit" or empty), so the global settings apply
            var store = (await settingsManager.GetObjectSettingsAsync(Settings.Store.AllStoreSettings.Select(x => x.Name), StoreSettingsType, scopeId))
                .ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

            // A store can only make the check stricter: the caller names the store, so a looser store mode would be a way around the global one
            result.Mode = Strictest(result.Mode, GetString(store, Settings.Store.Mode));
            result.Provider = Override(result.Provider, GetString(store, Settings.Store.Provider));
            result.SiteKey = Override(result.SiteKey, GetString(store, Settings.Store.SiteKey));
        }

        return result;
    }

    public static ISet<string> ParseOperations(string value)
    {
        return new HashSet<string>((value ?? string.Empty).Split(_separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
    }

    private static readonly string[] _modeStrictness = [Modes.Off, Modes.Report, Modes.Adaptive, Modes.Always];

    public static string Strictest(string globalMode, string storeMode)
    {
        var global = Array.FindIndex(_modeStrictness, x => string.Equals(x, globalMode, StringComparison.OrdinalIgnoreCase));
        var store = Array.FindIndex(_modeStrictness, x => string.Equals(x, storeMode, StringComparison.OrdinalIgnoreCase));
        return store > global ? _modeStrictness[store] : globalMode;
    }

    private static string Override(string globalValue, string storeValue)
    {
        return string.IsNullOrWhiteSpace(storeValue) || string.Equals(storeValue, Modes.Inherit, StringComparison.OrdinalIgnoreCase)
            ? globalValue
            : storeValue.Trim();
    }

    private static object GetValue(IDictionary<string, ObjectSettingEntry> entries, SettingDescriptor descriptor)
    {
        // The entry's default can come from configuration (VirtoCommerce:Settings:Override:DefaultValue), so it goes before the one in code
        var entry = entries.TryGetValue(descriptor.Name, out var value) ? value : null;
        return entry?.Value ?? entry?.DefaultValue ?? descriptor.DefaultValue;
    }

    private static string GetString(IDictionary<string, ObjectSettingEntry> entries, SettingDescriptor descriptor)
    {
        return GetValue(entries, descriptor)?.ToString()?.Trim();
    }

    private static int GetInt(IDictionary<string, ObjectSettingEntry> entries, SettingDescriptor descriptor)
    {
        var value = Convert.ToInt32(GetValue(entries, descriptor), CultureInfo.InvariantCulture);
        return value > 0 ? value : Convert.ToInt32(descriptor.DefaultValue, CultureInfo.InvariantCulture);
    }
}
