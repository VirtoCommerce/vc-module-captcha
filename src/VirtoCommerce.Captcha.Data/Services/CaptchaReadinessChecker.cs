using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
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
    CaptchaSettingsResolver settingsResolver,
    ICaptchaStoreLookup storeLookup,
    IEnumerable<ICaptchaProvider> providers,
    IOptions<CaptchaOptions> options)
{
    /// <summary>
    /// What is wrong with the saved settings now, for the platform and for each store with settings of its own.
    /// </summary>
    public async Task<IList<string>> GetProblemsAsync()
    {
        var problems = new List<string> { GetProblem(await settingsResolver.ResolveAsync(null, null), null) };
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
        var globalBefore = await settingsResolver.ResolveAsync(null, null);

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
        if (!providers.Any(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"the provider \"{name}\" is not available. Choose another one in Captcha.Provider.";
        }

        switch (name)
        {
            case ModuleConstants.Providers.Simulator:
                return options.Value.Simulator.Enabled
                    ? null
                    : "the Simulator provider is for tests and is turned off. Choose another provider, or set Captcha:Simulator:Enabled in the application settings of a test installation.";

            case ModuleConstants.Providers.Altcha:
                return GetMissingAltchaKey(options.Value.GetProviderOptions(name, storeId)?.SecretKey);

            case ModuleConstants.Providers.Turnstile or ModuleConstants.Providers.ReCaptchaV3 or ModuleConstants.Providers.HCaptcha:
                return GetMissingKeys(name, settings.SiteKey, options.Value.GetProviderOptions(name, storeId)?.SecretKey);

            default:
                // A provider of another module: only that module knows what it needs
                return null;
        }
    }

    private static string GetMissingKeys(string name, string siteKey, string secretKey)
    {
        if (string.IsNullOrWhiteSpace(siteKey))
        {
            return $"the provider {name} has no site key. Set the site key from the provider's dashboard.";
        }

        return string.IsNullOrWhiteSpace(secretKey)
            ? $"the provider {name} has no secret key. Set Captcha:{name}:SecretKey in the application settings and restart the platform."
            : null;
    }

    private static string GetMissingAltchaKey(string secretKey)
    {
        if (string.IsNullOrWhiteSpace(secretKey))
        {
            return "the provider Altcha has no key to sign its tasks. Set Captcha:Altcha:SecretKey in the application settings and restart the platform.";
        }

        return secretKey.Length < AltchaOptions.MinSecretKeyLength
            ? $"the key in Captcha:Altcha:SecretKey is too short. Set at least {AltchaOptions.MinSecretKeyLength} random characters and restart the platform."
            : null;
    }

    private static bool HasSameProvider(CaptchaSettings x, CaptchaSettings y)
    {
        return string.Equals(x.Provider, y.Provider, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(x.SiteKey ?? string.Empty, y.SiteKey ?? string.Empty, StringComparison.Ordinal);
    }

    private static bool IsStore(string objectType) => string.Equals(objectType, ModuleConstants.StoreSettingsType, StringComparison.OrdinalIgnoreCase);
}
