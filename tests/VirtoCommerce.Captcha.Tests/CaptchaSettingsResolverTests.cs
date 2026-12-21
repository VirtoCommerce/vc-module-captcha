using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.Captcha.Core;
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

    [Fact]
    public async Task Global_UsesPlatformSettings_AndDefaults()
    {
        var settings = await CreateResolver().ResolveAsync(null, null);

        Assert.Equal(ModuleConstants.Modes.Adaptive, settings.Mode);
        Assert.Equal("global-site-key", settings.SiteKey);
        Assert.Equal(0.5m, settings.MinScore);
        Assert.Contains("requestRegistration", settings.ProtectedOperations);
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
        Assert.Equal("global-site-key", b2b.SiteKey);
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
    public void Operations_AreSplitByCommasSpacesAndLines()
    {
        var operations = CaptchaSettingsResolver.ParseOperations("sign-in:password, requestRegistration\nsendVerifyEmail;;");

        Assert.Equal(3, operations.Count);
        Assert.Contains("REQUESTREGISTRATION", operations);
    }

    private CaptchaSettingsResolver CreateResolver()
    {
        var manager = new Mock<ISettingsManager>();
        manager.Setup(x => x.GetObjectSettingsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((IEnumerable<string> names, string type, string id) =>
            {
                var values = type == null ? _global : _stores.GetValueOrDefault(id) ?? [];
                return names.Select(name =>
                {
                    var descriptor = ModuleConstants.Settings.AllSettings.First(x => x.Name == name);
                    return new ObjectSettingEntry(descriptor) { Value = values.GetValueOrDefault(name) ?? descriptor.DefaultValue };
                }).ToList();
            });

        return new CaptchaSettingsResolver(manager.Object);
    }
}
