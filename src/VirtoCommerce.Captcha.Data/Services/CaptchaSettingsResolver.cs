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

public class CaptchaSettingsResolver(ISettingsManager settingsManager, ICaptchaStoreLookup storeLookup) : ICaptchaSettingsResolver
{
    private static readonly char[] _separators = [',', ';', ' ', '\n', '\r', '\t'];

    public async Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId)
    {
        var global = await LoadGlobalAsync([]);
        if (!IsStore(scopeType))
        {
            return global;
        }

        var stores = await storeLookup.GetRememberedStoresAsync();
        if (string.IsNullOrEmpty(scopeId))
        {
            return await GetStrictestAsync(global, stores);
        }

        // The caller names the store. Only a known id is looked up: the settings manager remembers every id it is asked about,
        // so made-up ones would fill the memory. A store without settings of its own gets what configuration gives to every store
        var storeId = stores.FirstOrDefault(x => string.Equals(x, scopeId, StringComparison.OrdinalIgnoreCase));
        return await ApplyStoreAsync(global, storeId, []);
    }

    public async Task<CaptchaSettings> ResolveAsync(string scopeType, string scopeId, IReadOnlyCollection<ObjectSettingEntry> pending)
    {
        var global = await LoadGlobalAsync(pending);

        return IsStore(scopeType) && !string.IsNullOrEmpty(scopeId)
            ? await ApplyStoreAsync(global, scopeId, pending)
            : global;
    }

    /// <summary>
    /// The request did not say which store it is for, so it gets the strictest mode any store has: leaving the store out must not be a way around it.
    /// The provider, site key and secret come from the store that has this mode.
    /// </summary>
    private async Task<CaptchaSettings> GetStrictestAsync(CaptchaSettings global, IEnumerable<string> stores)
    {
        var strictest = await ApplyStoreAsync(global, null, []);
        foreach (var storeId in stores.Order(StringComparer.OrdinalIgnoreCase))
        {
            var settings = await ApplyStoreAsync(global, storeId, []);
            if (GetStrictness(settings.Mode) > GetStrictness(strictest.Mode))
            {
                strictest = settings;
            }
        }

        return strictest;
    }

    private async Task<CaptchaSettings> ApplyStoreAsync(CaptchaSettings global, string storeId, IReadOnlyCollection<ObjectSettingEntry> pending)
    {
        var store = await LoadAsync(Settings.Store.AllStoreSettings, StoreSettingsType, storeId, pending);
        var provider = Override(global.Provider, GetString(store, Settings.Store.Provider));
        // A site key belongs to one provider: the platform's key means nothing to another one
        var inheritedSiteKey = string.Equals(provider, global.Provider, StringComparison.OrdinalIgnoreCase) ? global.SiteKey : null;

        return new CaptchaSettings
        {
            StoreId = storeId,
            // A store can only make the check stricter: the caller names the store, so a looser store mode would be a way around the global one
            Mode = Strictest(global.Mode, GetString(store, Settings.Store.Mode)),
            Provider = provider,
            SiteKey = Override(inheritedSiteKey, GetString(store, Settings.Store.SiteKey)),
            MinScore = global.MinScore,
            ExcludedOperations = global.ExcludedOperations,
            Adaptive = global.Adaptive,
        };
    }

    private async Task<CaptchaSettings> LoadGlobalAsync(IReadOnlyCollection<ObjectSettingEntry> pending)
    {
        var global = await LoadAsync(Settings.General.AllGeneralSettings.Concat(Settings.Adaptive.AllAdaptiveSettings), null, null, pending);

        return new CaptchaSettings
        {
            Mode = GetString(global, Settings.General.Mode),
            Provider = GetString(global, Settings.General.Provider),
            SiteKey = GetString(global, Settings.General.SiteKey),
            MinScore = Convert.ToDecimal(global[Settings.General.MinScore.Name], CultureInfo.InvariantCulture),
            ExcludedOperations = ParseOperations(GetString(global, Settings.General.ExcludedOperations)),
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
    }

    public static ISet<string> ParseOperations(string value)
    {
        return new HashSet<string>((value ?? string.Empty).Split(_separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
    }

    private static readonly string[] _modeStrictness = [Modes.Off, Modes.Report, Modes.Adaptive, Modes.Always];

    public static string Strictest(string globalMode, string storeMode)
    {
        return GetStrictness(storeMode) > GetStrictness(globalMode) ? _modeStrictness[GetStrictness(storeMode)] : globalMode;
    }

    private static int GetStrictness(string mode) => Array.FindIndex(_modeStrictness, x => string.Equals(x, mode, StringComparison.OrdinalIgnoreCase));

    private static bool IsStore(string scopeType) => string.Equals(scopeType, StoreSettingsType, StringComparison.OrdinalIgnoreCase);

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
