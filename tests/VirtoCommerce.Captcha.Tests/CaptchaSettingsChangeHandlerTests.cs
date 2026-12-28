using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Handlers;
using VirtoCommerce.Captcha.Data.Providers;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Settings.Events;
using Xunit;
using static VirtoCommerce.Captcha.Core.ModuleConstants;
using static VirtoCommerce.Captcha.Core.ModuleConstants.Settings;

namespace VirtoCommerce.Captcha.Tests;

public class CaptchaSettingsChangeHandlerTests
{
    private const string Secret = "a-real-secret-key-of-the-provider";

    private readonly Dictionary<string, object> _global = [];
    private readonly Dictionary<string, Dictionary<string, object>> _stores = [];
    private readonly HashSet<string> _forced = [];
    private readonly CaptchaOptions _options = new();

    [Theory]
    [InlineData(Modes.Report)]
    [InlineData(Modes.Adaptive)]
    [InlineData(Modes.Always)]
    public async Task TurningOn_WithoutASiteKey_IsRefused(string mode)
    {
        _options.Turnstile.SecretKey = Secret;

        var message = await GetRefusalAsync(Global(General.Mode, mode));

        Assert.Contains("site key", message);
        Assert.DoesNotContain(Secret, message);
    }

    [Fact]
    public async Task TurningOn_WithoutASecret_IsRefused_AndNamesTheApplicationSetting()
    {
        var message = await GetRefusalAsync(Global(General.Mode, Modes.Always), Global(General.SiteKey, "key"));

        Assert.Contains("Captcha:Turnstile:SecretKey", message);
    }

    [Fact]
    public async Task ModeProviderAndSiteKey_SavedTogether_AreCheckedTogether()
    {
        _options.HCaptcha.SecretKey = Secret;

        Assert.Null(await GetRefusalAsync(Global(General.Mode, Modes.Adaptive), Global(General.Provider, Providers.HCaptcha), Global(General.SiteKey, "key")));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("abc123", false)]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    public async Task Altcha_NeedsOnlyALongEnoughKey(string secretKey, bool accepted)
    {
        _options.Altcha.SecretKey = secretKey;

        var message = await GetRefusalAsync(Global(General.Mode, Modes.Always), Global(General.Provider, Providers.Altcha));

        Assert.Equal(accepted, message == null);
        if (secretKey != null)
        {
            Assert.DoesNotContain(secretKey, message ?? string.Empty);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Simulator_NeedsItsApplicationSetting(bool enabled)
    {
        _options.Simulator.Enabled = enabled;

        var message = await GetRefusalAsync(Global(General.Mode, Modes.Always), Global(General.Provider, Providers.Simulator));

        Assert.Equal(enabled, message == null);
    }

    [Fact]
    public async Task ChangingTheProvider_WhileCaptchaIsOn_IsChecked_AndWhileItIsOff_IsNot()
    {
        SetReadyTurnstile();
        Assert.Contains("HCaptcha", await GetRefusalAsync(Global(General.Provider, Providers.HCaptcha)));
        Assert.Contains("site key", await GetRefusalAsync(Global(General.SiteKey, "")));
        Assert.Contains("site key", await GetRefusalAsync(Removed(General.SiteKey)));

        _global[General.Mode.Name] = Modes.Off;
        Assert.Null(await GetRefusalAsync(Global(General.Provider, Providers.HCaptcha)));
    }

    [Fact]
    public async Task Off_CanAlwaysBeSaved_AlsoWhenAStoreIsBroken()
    {
        _global[General.Mode.Name] = Modes.Always;
        _stores["B2B-store"] = new() { [Store.Mode.Name] = Modes.Adaptive };

        Assert.Null(await GetRefusalAsync(Global(General.Mode, Modes.Off)));
    }

    [Fact]
    public async Task SettingsBrokenBefore_DoNotBlockUnrelatedChanges()
    {
        _global[General.Mode.Name] = Modes.Always;
        _stores["B2B-store"] = new() { [Store.Mode.Name] = Modes.Adaptive, [Store.Provider.Name] = Providers.HCaptcha };

        // The store page saves all settings of the store, changed or not
        Assert.Null(await GetRefusalAsync(ForStore("B2B-store", Store.Mode, Modes.Adaptive), ForStore("B2B-store", Store.Provider, Providers.HCaptcha), ForStore("B2B-store", Store.SiteKey, "")));
        Assert.Null(await GetRefusalAsync(Global(General.Mode, Modes.Always)));
    }

    [Fact]
    public async Task AStore_IsCheckedWithItsOwnProviderAndSecret()
    {
        SetReadyTurnstile();

        // The platform's site key belongs to Turnstile, so the store needs one of its own
        Assert.Contains("site key", await GetRefusalAsync(ForStore("B2B-store", Store.Provider, Providers.HCaptcha)));

        var message = await GetRefusalAsync(ForStore("B2B-store", Store.Provider, Providers.HCaptcha), ForStore("B2B-store", Store.SiteKey, "store-key"));
        Assert.Contains("\"B2B-store\"", message);
        Assert.Contains("Captcha:HCaptcha:SecretKey", message);

        // The names come from the application settings, where the case does not matter
        _options.Stores["b2b-STORE"] = new() { ["hcaptcha"] = new CaptchaProviderOptions { SecretKey = Secret } };
        Assert.Null(await GetRefusalAsync(ForStore("B2B-store", Store.Provider, Providers.HCaptcha), ForStore("B2B-store", Store.SiteKey, "store-key")));
        Assert.NotNull(await GetRefusalAsync(ForStore("Electronics", Store.Provider, Providers.HCaptcha), ForStore("Electronics", Store.SiteKey, "store-key")));
    }

    [Fact]
    public async Task AStoreMode_IsRefused_WhenThePlatformProviderItInheritsIsNotReady()
    {
        Assert.Contains("\"B2B-store\"", await GetRefusalAsync(ForStore("B2B-store", Store.Mode, Modes.Always)));
    }

    [Fact]
    public async Task APlatformChange_ThatBreaksAStore_IsRefused_AlsoWhenThePlatformModeIsOff()
    {
        SetReadyTurnstile();
        _global[General.Mode.Name] = Modes.Off;
        _stores["B2B-store"] = new() { [Store.Mode.Name] = Modes.Adaptive };

        Assert.Contains("\"B2B-store\"", await GetRefusalAsync(Global(General.SiteKey, "")));
    }

    [Fact]
    public async Task AValueForcedByConfiguration_IsNotChangedByTheSave()
    {
        SetReadyTurnstile();
        _forced.Add(General.SiteKey.Name);

        Assert.Null(await GetRefusalAsync(Removed(General.SiteKey)));
    }

    [Fact]
    public async Task OtherSettings_AreNotLookedAt()
    {
        _global[General.Mode.Name] = Modes.Always;

        Assert.Null(await GetRefusalAsync(Global(General.MinScore, 0.7m)));
    }

    [Fact]
    public async Task Problems_ListThePlatformAndEachBrokenStore()
    {
        _global[General.Mode.Name] = Modes.Always;
        _stores["B2B-store"] = new() { [Store.Provider.Name] = Providers.HCaptcha };

        var problems = await CreateChecker().GetProblemsAsync();

        Assert.Equal(2, problems.Count);
        Assert.Contains("Turnstile", problems[0]);
        Assert.Contains("\"B2B-store\"", problems[1]);
    }

    [Fact]
    public async Task DeletingAStore_IsNotRefused_WhenThePlatformSettingsDoNotWork()
    {
        // The secret has gone from the application settings since captcha was turned on
        _global[General.Mode.Name] = Modes.Always;
        _global[General.SiteKey.Name] = "key";
        _stores["B2B-store"] = new() { [Store.Provider.Name] = Providers.Simulator, [Store.Mode.Name] = Modes.Always };
        _options.Simulator.Enabled = true;

        Assert.Null(await GetRefusalAsync(RemovedFromStore(Store.Provider), RemovedFromStore(Store.Mode)));

        static GenericChangedEntry<ObjectSettingEntry> RemovedFromStore(SettingDescriptor setting) =>
            new(new ObjectSettingEntry(setting) { Value = "old", ObjectType = StoreSettingsType, ObjectId = "B2B-store" }, EntryState.Deleted);
    }

    [Fact]
    public async Task ASavedChange_ResetsTheStoreLookup()
    {
        var lookup = new Mock<ICaptchaStoreLookup>();
        var handler = new CaptchaSettingsChangeHandler(CreateChecker(), lookup.Object);

        await handler.Handle(new ObjectSettingChangedEvent([Global(General.MinScore, 0.7m)]));
        lookup.Verify(x => x.Reset(), Times.Never);

        await handler.Handle(new ObjectSettingChangedEvent([ForStore("B2B-store", Store.Mode, Modes.Always)]));
        lookup.Verify(x => x.Reset(), Times.Once);
    }

    private void SetReadyTurnstile()
    {
        _options.Turnstile.SecretKey = Secret;
        _global[General.Mode.Name] = Modes.Always;
        _global[General.SiteKey.Name] = "key";
    }

    private async Task<string> GetRefusalAsync(params GenericChangedEntry<ObjectSettingEntry>[] changes)
    {
        var exception = await Record.ExceptionAsync(() => new CaptchaSettingsChangeHandler(CreateChecker(), Mock.Of<ICaptchaStoreLookup>()).Handle(new ObjectSettingChangingEvent(changes)));
        return exception == null ? null : Assert.IsType<PlatformException>(exception).Message;
    }

    private static GenericChangedEntry<ObjectSettingEntry> Global(SettingDescriptor setting, object value) => new(new ObjectSettingEntry(setting) { Value = value }, EntryState.Modified);

    private static GenericChangedEntry<ObjectSettingEntry> Removed(SettingDescriptor setting) => new(new ObjectSettingEntry(setting) { Value = "old" }, EntryState.Deleted);

    private static GenericChangedEntry<ObjectSettingEntry> ForStore(string storeId, SettingDescriptor setting, object value)
    {
        return new(new ObjectSettingEntry(setting) { Value = value, ObjectType = StoreSettingsType, ObjectId = storeId }, EntryState.Modified);
    }

    private CaptchaReadinessChecker CreateChecker()
    {
        var manager = new Mock<ISettingsManager>();
        manager.Setup(x => x.GetObjectSettingsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((IEnumerable<string> names, string type, string id) => names.Select(name => new ObjectSettingEntry(AllSettings.First(x => x.Name == name))
            {
                Value = (type == null ? _global : _stores.GetValueOrDefault(id) ?? []).GetValueOrDefault(name),
                IsReadOnly = _forced.Contains(name),
            }).ToList());

        var lookup = new Mock<ICaptchaStoreLookup>();
        lookup.Setup(x => x.GetStoresWithOwnSettingsAsync()).ReturnsAsync(() => _stores.Keys.ToList());

        var options = Options.Create(_options);
        var http = Mock.Of<IHttpClientFactory>();
        ICaptchaProvider[] providers =
        [
            new TurnstileCaptchaProvider(http, options, NullLogger<TurnstileCaptchaProvider>.Instance),
            new ReCaptchaV3CaptchaProvider(http, options, NullLogger<ReCaptchaV3CaptchaProvider>.Instance),
            new HCaptchaCaptchaProvider(http, options, NullLogger<HCaptchaCaptchaProvider>.Instance),
            new AltchaCaptchaProvider(options, TimeProvider.System, NullLogger<AltchaCaptchaProvider>.Instance),
            new SimulatorCaptchaProvider(options),
        ];
        return new CaptchaReadinessChecker(new CaptchaSettingsResolver(manager.Object, lookup.Object), lookup.Object, providers);
    }
}
