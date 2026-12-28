using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Data.Repositories;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Reads the settings table directly: the settings manager can read one store's settings, but not find the stores that have them.
/// </summary>
public class CaptchaStoreLookup(
    Func<IPlatformRepository> repositoryFactory,
    ISettingsManager settingsManager,
    IConfiguration configuration,
    IOptions<CaptchaOptions> options,
    TimeProvider timeProvider) : ICaptchaStoreLookup
{
    private const string OverrideSection = "VirtoCommerce:Settings:Override";

    private static readonly TimeSpan _answerLifetime = TimeSpan.FromMinutes(1);
    private static readonly string[] _names = ModuleConstants.Settings.Store.AllStoreSettings.Select(x => x.Name).ToArray();
    // Virto Cloud writes setting names in the configuration with underscores
    private static readonly HashSet<string> _configuredNames = new(_names.Concat(_names.Select(x => x.Replace('.', '_'))), StringComparer.OrdinalIgnoreCase);
    private static readonly string[] _inherited = [string.Empty, ModuleConstants.Modes.Inherit];

    private volatile Answer _answer;

    public async Task<IList<string>> GetStoresWithOwnSettingsAsync()
    {
        var saved = await GetSavedStoresAsync();
        return saved.Concat(GetConfiguredStores()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyCollection<string>> GetRememberedStoresAsync() => (await GetAnswerAsync()).Stores;

    public async Task<bool> IsAnyStoreProtectedAsync() => (await GetAnswerAsync()).IsAnyProtected;

    public void Reset() => _answer = null;

    /// <summary>
    /// The saved stores, from the database.
    /// </summary>
    protected virtual async Task<IList<string>> GetSavedStoresAsync()
    {
        using var repository = repositoryFactory();

        return await repository.Settings
            .Where(x => x.ObjectType == ModuleConstants.StoreSettingsType && x.ObjectId != null && _names.Contains(x.Name))
            .Where(x => x.SettingValues.Any(value => value.ShortTextValue != null && !_inherited.Contains(value.ShortTextValue)))
            .Select(x => x.ObjectId)
            .Distinct()
            .ToListAsync();
    }

    /// <summary>
    /// Stores whose settings are forced or defaulted by configuration, and stores with a secret of their own.
    /// </summary>
    private IEnumerable<string> GetConfiguredStores()
    {
        var overridden = new[] { "CurrentValue", "DefaultValue" }
            .SelectMany(bucket => configuration.GetSection($"{OverrideSection}:{bucket}:Tenants:{ModuleConstants.StoreSettingsType}").GetChildren())
            .Where(store => store.GetChildren().Any(x => _configuredNames.Contains(x.Key)))
            .Select(store => store.Key);

        return overridden.Concat(options.Value.Stores.Keys);
    }

    private async Task<Answer> GetAnswerAsync()
    {
        var now = timeProvider.GetUtcNow();
        var answer = _answer;
        if (answer == null || answer.ExpiresAt <= now)
        {
            var stores = await GetStoresWithOwnSettingsAsync();
            answer = new Answer(stores.ToList(), await IsAnyProtectedAsync(stores), now + _answerLifetime);
            _answer = answer;
        }

        return answer;
    }

    private async Task<bool> IsAnyProtectedAsync(IList<string> stores)
    {
        // Null: a mode that configuration gives to every store
        foreach (var storeId in stores.Prepend(null))
        {
            var settings = await settingsManager.GetObjectSettingsAsync([ModuleConstants.Settings.Store.Mode.Name], ModuleConstants.StoreSettingsType, storeId);
            var mode = settings.Select(x => (x.Value ?? x.DefaultValue)?.ToString()).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(mode) && !mode.EqualsMode(ModuleConstants.Modes.Inherit) && !mode.EqualsMode(ModuleConstants.Modes.Off))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record Answer(IReadOnlyCollection<string> Stores, bool IsAnyProtected, DateTimeOffset ExpiresAt);
}
