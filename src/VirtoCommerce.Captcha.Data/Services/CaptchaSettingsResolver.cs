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

    public Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId) => ResolveAsync(scopeType, scopeId, []);

    /// <summary>
    /// The settings as they will be once <paramref name="pending"/> is saved. A pending entry without a value resets the setting to its default.
    /// </summary>
    public async Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId, IReadOnlyCollection<ObjectSettingEntry> pending)
    {
        var global = await LoadAsync(Settings.General.AllGeneralSettings.Concat(Settings.Adaptive.AllAdaptiveSettings), null, null, pending);

        var result = new CaptchaSettings
        {
            Mode = GetString(global, Settings.General.Mode),
            Provider = GetString(global, Settings.General.Provider),
            SiteKey = GetString(global, Settings.General.SiteKey),
            MinScore = Convert.ToDecimal(global[Settings.General.MinScore.Name], CultureInfo.InvariantCulture),
            ProtectedOperations = ParseOperations(GetString(global, Settings.General.ProtectedOperations)),
            Adaptive = new AdaptiveCaptchaSettings
            {
                Window = TimeSpan.FromMinutes(GetInt(global, Settings.Adaptive.WindowMinutes)),
                FailedSignInsPerAccount = GetInt(global, Settings.Adaptive.FailedSignInsPerAccount),
                FailedSignInsPerIp = GetInt(global, Settings.Adaptive.FailedSignInsPerIp),
                FailedSignInsTotal = GetInt(global, Settings.Adaptive.FailedSignInsTotal),
                FailedSignInsTotalPerIp = GetInt(global, Settings.Adaptive.FailedSignInsTotalPerIp),
                RequestsPerIp = GetInt(global, Settings.Adaptive.RequestsPerIp),
                MessagesPerAddress = GetInt(global, Settings.Adaptive.MessagesPerAddress),
                RequestsPerOperationPerHour = GetInt(global, Settings.Adaptive.RequestsPerOperationPerHour),
            },
        };

        if (string.Equals(scopeType, StoreSettingsType, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(scopeId))
        {
            // An unknown store has no values of its own: every setting reads as its default ("Inherit" or empty), so the global settings apply
            var store = await LoadAsync(Settings.Store.AllStoreSettings, StoreSettingsType, scopeId, pending);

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

    private async Task<Dictionary<string, object>> LoadAsync(IEnumerable<SettingDescriptor> descriptors, string objectType, string objectId, IReadOnlyCollection<ObjectSettingEntry> pending)
    {
        var settings = descriptors.ToList();
        var entries = (await settingsManager.GetObjectSettingsAsync(settings.Select(x => x.Name), objectType, objectId))
            .ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

        return settings.ToDictionary(x => x.Name, descriptor =>
        {
            var entry = entries.GetValueOrDefault(descriptor.Name);
            // A value forced by configuration stays whatever is saved
            var change = entry?.IsReadOnly == true ? null : pending.LastOrDefault(x => IsFor(x, descriptor.Name, objectType, objectId));

            // The entry's default can come from configuration (VirtoCommerce:Settings:Override:DefaultValue), so it goes before the one in code
            return (change ?? entry)?.Value ?? entry?.DefaultValue ?? descriptor.DefaultValue;
        }, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsFor(ObjectSettingEntry entry, string name, string objectType, string objectId)
    {
        return string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(entry.ObjectType ?? string.Empty, objectType ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(entry.ObjectId ?? string.Empty, objectId ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetString(Dictionary<string, object> values, SettingDescriptor descriptor)
    {
        return values[descriptor.Name]?.ToString()?.Trim();
    }

    private static int GetInt(Dictionary<string, object> values, SettingDescriptor descriptor)
    {
        var value = Convert.ToInt32(values[descriptor.Name], CultureInfo.InvariantCulture);
        return value > 0 ? value : Convert.ToInt32(descriptor.DefaultValue, CultureInfo.InvariantCulture);
    }
}
