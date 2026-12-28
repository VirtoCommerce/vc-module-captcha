using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Tells whether captcha can work with its settings. When it is on without a working provider, every protected request is refused,
/// the back office sign-in included, so such settings must not be saved. The messages name what is missing and never contain a secret.
/// </summary>
public class CaptchaReadinessChecker(
    ICaptchaSettingsResolver settingsResolver,
    ICaptchaStoreLookup storeLookup,
    IEnumerable<ICaptchaProvider> providers)
{
    /// <summary>
    /// What is wrong with the saved settings now, for the platform and for each store with settings of its own.
    /// </summary>
    public async Task<IList<string>> GetProblemsAsync()
    {
        var problems = new List<string> { GetProblem(await settingsResolver.ResolveAsync(null, null, []), null) };
        foreach (var storeId in await storeLookup.GetStoresWithOwnSettingsAsync())
        {
            problems.Add(GetProblem(await ResolveStoreAsync(storeId, []), storeId));
        }

        return problems.Where(x => x != null).ToList();
    }

    /// <summary>
    /// Why the change must not be saved, or null. Only what the change breaks counts: settings that did not work before
    /// can still be edited, and captcha can always be turned off.
    /// </summary>
    public async Task<string> GetProblemOfChangeAsync(IReadOnlyCollection<ObjectSettingEntry> changes)
    {
        var globalAfter = await settingsResolver.ResolveAsync(null, null, changes);
        var globalBefore = await settingsResolver.ResolveAsync(null, null, []);

        var problem = HasSameProvider(globalBefore, globalAfter) && globalBefore.Mode.EqualsMode(globalAfter.Mode)
            ? null
            : GetProblem(globalAfter, null);
        if (problem != null)
        {
            return problem;
        }

        var changedStores = changes.Where(x => IsStore(x.ObjectType)).Select(x => x.ObjectId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var storeId in changedStores)
        {
            problem = await GetProblemOfStoreChangeAsync(storeId, changes, globalAfter, isDirect: true);
            if (problem != null)
            {
                return problem;
            }
        }

        if (changes.All(x => IsStore(x.ObjectType)))
        {
            return null;
        }

        // A store takes from the platform what it does not set itself, so a platform change can break it
        foreach (var storeId in (await storeLookup.GetStoresWithOwnSettingsAsync()).Except(changedStores, StringComparer.OrdinalIgnoreCase))
        {
            problem = await GetProblemOfStoreChangeAsync(storeId, changes, globalAfter, isDirect: false);
            if (problem != null)
            {
                return problem;
            }
        }

        return null;
    }

    /// <summary>
    /// What the settings lack, or null when captcha is off or ready.
    /// </summary>
    public string GetProblem(CaptchaSettings settings, string storeId)
    {
        if (string.IsNullOrEmpty(settings.Mode) || settings.Mode.EqualsMode(ModuleConstants.Modes.Off))
        {
            return null;
        }

        var missing = GetMissing(settings, storeId);
        if (missing == null)
        {
            return null;
        }

        var scope = string.IsNullOrEmpty(storeId) ? "Captcha" : $"Captcha of the store \"{storeId}\"";
        return $"{scope} cannot work in the {settings.Mode} mode: {missing}";
    }

    private async Task<string> GetProblemOfStoreChangeAsync(string storeId, IReadOnlyCollection<ObjectSettingEntry> changes, CaptchaSettings globalAfter, bool isDirect)
    {
        var after = await ResolveStoreAsync(storeId, changes);
        var problem = GetProblem(after, storeId);
        if (problem == null || (HasSameProvider(after, globalAfter) && after.Mode.EqualsMode(globalAfter.Mode)))
        {
            // Works, or only repeats the platform settings, which are checked on their own
            return null;
        }

        var before = await ResolveStoreAsync(storeId, []);
        var isSameProblem = HasSameProvider(before, after) && GetProblem(before, storeId) != null && (!isDirect || before.Mode.EqualsMode(after.Mode));

        return isSameProblem ? null : problem;
    }

    private Task<CaptchaSettings> ResolveStoreAsync(string storeId, IReadOnlyCollection<ObjectSettingEntry> changes)
    {
        return settingsResolver.ResolveAsync(ModuleConstants.StoreSettingsType, storeId, changes);
    }

    private string GetMissing(CaptchaSettings settings, string storeId)
    {
        var name = settings.Provider;
        var provider = providers.LastOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));

        return provider == null
            ? $"the provider \"{name}\" is not available. Choose another one in Captcha.Provider."
            : provider.GetProblem(settings.SiteKey, storeId);
    }

    private static bool HasSameProvider(CaptchaSettings x, CaptchaSettings y)
    {
        return string.Equals(x.Provider, y.Provider, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(x.SiteKey ?? string.Empty, y.SiteKey ?? string.Empty, StringComparison.Ordinal);
    }

    private static bool IsStore(string objectType) => string.Equals(objectType, ModuleConstants.StoreSettingsType, StringComparison.OrdinalIgnoreCase);
}
