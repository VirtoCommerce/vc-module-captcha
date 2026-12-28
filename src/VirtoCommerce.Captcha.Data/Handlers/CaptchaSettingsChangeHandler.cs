using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Settings.Events;

namespace VirtoCommerce.Captcha.Data.Handlers;

/// <summary>
/// Refuses to save settings that turn captcha on without a working provider.
/// </summary>
public class CaptchaSettingsChangeHandler(CaptchaReadinessChecker readinessChecker, ICaptchaStoreLookup storeLookup)
    : IEventHandler<ObjectSettingChangingEvent>, IEventHandler<ObjectSettingChangedEvent>
{
    private static readonly HashSet<string> _globalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ModuleConstants.Settings.General.Mode.Name,
        ModuleConstants.Settings.General.Provider.Name,
        ModuleConstants.Settings.General.SiteKey.Name,
    };

    private static readonly HashSet<string> _storeNames = new(ModuleConstants.Settings.Store.AllStoreSettings.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);

    public async Task Handle(ObjectSettingChangingEvent message)
    {
        var changes = GetCaptchaChanges(message).ToList();
        if (changes.Count == 0)
        {
            return;
        }

        var problem = await readinessChecker.GetProblemOfChangeAsync(changes);
        if (problem != null)
        {
            throw new PlatformException($"The settings are not saved. {problem}");
        }
    }

    public Task Handle(ObjectSettingChangedEvent message)
    {
        if (GetCaptchaChanges(message).Any())
        {
            storeLookup.Reset();
        }

        return Task.CompletedTask;
    }

    private static IEnumerable<ObjectSettingEntry> GetCaptchaChanges(GenericChangedEntryEvent<ObjectSettingEntry> message)
    {
        return message.ChangedEntries
            .Where(x => IsCaptchaSetting(x.NewEntry))
            .Select(x => new ObjectSettingEntry
            {
                Name = x.NewEntry.Name,
                ObjectType = x.NewEntry.ObjectType,
                ObjectId = x.NewEntry.ObjectId,
                // A removed setting goes back to its default
                Value = x.EntryState == EntryState.Deleted ? null : x.NewEntry.Value,
            });
    }

    private static bool IsCaptchaSetting(ObjectSettingEntry entry)
    {
        return string.IsNullOrEmpty(entry.ObjectType)
            ? _globalNames.Contains(entry.Name)
            : string.Equals(entry.ObjectType, ModuleConstants.StoreSettingsType, StringComparison.OrdinalIgnoreCase) && _storeNames.Contains(entry.Name);
    }
}
