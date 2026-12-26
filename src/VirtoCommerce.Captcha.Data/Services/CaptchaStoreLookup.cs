using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Data.Repositories;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// Reads the settings table directly: the settings manager can read one store's settings, but not find the stores that have them.
/// </summary>
public class CaptchaStoreLookup(Func<IPlatformRepository> repositoryFactory, TimeProvider timeProvider) : ICaptchaStoreLookup
{
    private static readonly TimeSpan _answerLifetime = TimeSpan.FromMinutes(1);
    private static readonly string[] _names = ModuleConstants.Settings.Store.AllStoreSettings.Select(x => x.Name).ToArray();
    private static readonly string[] _inherited = [string.Empty, ModuleConstants.Modes.Inherit];

    private volatile Answer _answer;

    public async Task<IList<string>> GetStoresWithOwnSettingsAsync()
    {
        using var repository = repositoryFactory();

        return await repository.Settings
            .Where(x => x.ObjectType == ModuleConstants.StoreSettingsType && x.ObjectId != null && _names.Contains(x.Name))
            .Where(x => x.SettingValues.Any(value => value.ShortTextValue != null && !_inherited.Contains(value.ShortTextValue)))
            .Select(x => x.ObjectId)
            .Distinct()
            .ToListAsync();
    }

    public async Task<bool> IsAnyStoreProtectedAsync()
    {
        var now = timeProvider.GetUtcNow();
        var answer = _answer;
        if (answer == null || answer.ExpiresAt <= now)
        {
            answer = new Answer(await FindProtectedStoreAsync(), now + _answerLifetime);
            _answer = answer;
        }

        return answer.Value;
    }

    public void Reset() => _answer = null;

    private async Task<bool> FindProtectedStoreAsync()
    {
        using var repository = repositoryFactory();

        return await repository.Settings
            .Where(x => x.ObjectType == ModuleConstants.StoreSettingsType && x.Name == ModuleConstants.Settings.Store.Mode.Name)
            .AnyAsync(x => x.SettingValues.Any(value => value.ShortTextValue != null && !_inherited.Contains(value.ShortTextValue)));
    }

    private sealed record Answer(bool Value, DateTimeOffset ExpiresAt);
}
