using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Settings;
using Xunit;
using static VirtoCommerce.Captcha.Core.ModuleConstants.Settings;

namespace VirtoCommerce.Captcha.Tests;

public class CaptchaSettingsResolverTests
{
    private readonly Dictionary<string, object> _global = new()
    {
        [General.Mode.Name] = ModuleConstants.Modes.Adaptive,
        [General.Provider.Name] = ModuleConstants.Providers.Turnstile,
        [General.SiteKey.Name] = "global-site-key",
    };

    private readonly Dictionary<string, Dictionary<string, object>> _stores = new()
    {
        ["Electronics"] = new() { [Store.Mode.Name] = ModuleConstants.Modes.Always, [Store.SiteKey.Name] = "electronics-site-key" },
        ["B2B-store"] = new() { [Store.Mode.Name] = ModuleConstants.Modes.Inherit, [Store.Provider.Name] = ModuleConstants.Providers.HCaptcha },
    };

    /// <summary>
    /// Defaults set by VirtoCommerce:Settings:Override:DefaultValue
    /// </summary>
    private readonly Dictionary<string, object> _configuredDefaults = [];

    [Fact]
    public async Task Global_UsesPlatformSettings_AndDefaults()
    {
        var settings = await CreateResolver().ResolveAsync(null, null);

        Assert.Equal(ModuleConstants.Modes.Adaptive, settings.Mode);
        Assert.Equal("global-site-key", settings.SiteKey);
        Assert.Equal(0.5m, settings.MinScore);
        Assert.Empty(settings.ExcludedOperations);
        Assert.Equal(3, settings.Adaptive.FailedSignInsPerAccount);
    }

    [Fact]
    public async Task Store_OverridesWhereItHasValues_AndInheritsTheRest()
    {
        var electronics = await CreateResolver().ResolveAsync("Store", "Electronics");
        var b2b = await CreateResolver().ResolveAsync("Store", "B2B-store");

        Assert.Equal(ModuleConstants.Modes.Always, electronics.Mode);
        Assert.Equal("electronics-site-key", electronics.SiteKey);
        Assert.Equal(ModuleConstants.Providers.Turnstile, electronics.Provider);

        Assert.Equal(ModuleConstants.Modes.Adaptive, b2b.Mode);
        Assert.Equal(ModuleConstants.Providers.HCaptcha, b2b.Provider);
        // The platform's site key is a Turnstile one: it means nothing to hCaptcha
        Assert.Null(b2b.SiteKey);
    }

    [Theory]
    [InlineData("Always", "Off", "Always")]
    [InlineData("Always", "Report", "Always")]
    [InlineData("Off", "Adaptive", "Adaptive")]
    [InlineData("Adaptive", "Always", "Always")]
    [InlineData("Report", "Inherit", "Report")]
    public void AStoreCanOnlyTightenTheMode(string global, string store, string expected)
    {
        Assert.Equal(expected, CaptchaSettingsResolver.Strictest(global, store));
    }

    [Fact]
    public async Task UnknownStore_GetsTheGlobalSettings()
    {
        var settings = await CreateResolver().ResolveAsync("Store", "no-such-store");

        Assert.Equal(ModuleConstants.Modes.Adaptive, settings.Mode);
        Assert.Equal("global-site-key", settings.SiteKey);
    }

    [Fact]
    public async Task DefaultsFromConfiguration_ApplyToSettingsWithoutAValue()
    {
        _global.Remove(General.Mode.Name);
        _configuredDefaults[General.Mode.Name] = ModuleConstants.Modes.Report;
        _configuredDefaults[General.SiteKey.Name] = "configured-site-key";
        _configuredDefaults[Adaptive.FailedSignInsPerAccount.Name] = 7;
        _configuredDefaults[Store.Mode.Name] = ModuleConstants.Modes.Always;

        var global = await CreateResolver().ResolveAsync(null, null);
        var store = await CreateResolver().ResolveAsync("Store", "no-such-store");

        Assert.Equal(ModuleConstants.Modes.Report, global.Mode);
        Assert.Equal(7, global.Adaptive.FailedSignInsPerAccount);
        Assert.Equal("global-site-key", global.SiteKey);
        Assert.Equal(ModuleConstants.Modes.Always, store.Mode);
    }

    [Fact]
    public void Operations_AreSplitByCommasSpacesAndLines()
    {
        var operations = CaptchaSettingsResolver.ParseOperations("sign-in:password, requestRegistration\nsendVerifyEmail;;");

        Assert.Equal(3, operations.Count);
        Assert.Contains("REQUESTREGISTRATION", operations);
    }

    [Fact]
    public async Task UnknownStores_AreNeverAskedAbout()
    {
        var resolver = CreateResolver();

        await resolver.ResolveAsync("Store", "made-up-1");
        await resolver.ResolveAsync("Store", new string('x', 100_000));
        await resolver.ResolveAsync("Store", "ELECTRONICS");

        Assert.Equal([null, "Electronics"], _requestedStores.Distinct());
    }

    [Fact]
    public async Task ARequestWithoutItsStore_GetsTheStrictestStore_WithItsKeyAndId()
    {
        var settings = await CreateResolver().ResolveAsync("Store", "");

        Assert.Equal(ModuleConstants.Modes.Always, settings.Mode);
        Assert.Equal("Electronics", settings.StoreId);
        Assert.Equal("electronics-site-key", settings.SiteKey);
    }

    [Fact]
    public async Task ARequestWithoutItsStore_GetsThePlatformSettings_WhenNoStoreIsStricter()
    {
        _global[General.Mode.Name] = ModuleConstants.Modes.Always;

        var settings = await CreateResolver().ResolveAsync("Store", null);

        Assert.Equal(ModuleConstants.Modes.Always, settings.Mode);
        Assert.Null(settings.StoreId);
        Assert.Equal("global-site-key", settings.SiteKey);
    }

    private readonly List<string> _requestedStores = [];

    private CaptchaSettingsResolver CreateResolver()
    {
        var manager = new Mock<ISettingsManager>();
        manager.Setup(x => x.GetObjectSettingsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((IEnumerable<string> names, string type, string id) =>
            {
                if (type != null)
                {
                    _requestedStores.Add(id);
                }

                var values = type == null ? _global : _stores.GetValueOrDefault(id ?? string.Empty) ?? [];
                return names.Select(name =>
                {
                    var descriptor = ModuleConstants.Settings.AllSettings.First(x => x.Name == name);

                    // Like the platform: a setting without a saved value has no Value, only a DefaultValue
                    return new ObjectSettingEntry(descriptor)
                    {
                        Value = values.GetValueOrDefault(name),
                        DefaultValue = _configuredDefaults.GetValueOrDefault(name) ?? descriptor.DefaultValue,
                    };
                }).ToList();
            });

        var lookup = new Mock<ICaptchaStoreLookup>();
        lookup.Setup(x => x.GetRememberedStoresAsync()).ReturnsAsync(() => _stores.Keys.ToList());

        return new CaptchaSettingsResolver(manager.Object, lookup.Object);
    }
}
