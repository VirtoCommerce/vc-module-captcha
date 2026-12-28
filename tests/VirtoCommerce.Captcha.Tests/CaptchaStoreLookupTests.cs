using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Settings;
using Xunit;

namespace VirtoCommerce.Captcha.Tests;

public class CaptchaStoreLookupTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly CaptchaOptions _options = new();
    private readonly Dictionary<string, string> _modes = [];
    private readonly List<string> _saved = [];
    private string _modeOfEveryStore;

    [Fact]
    public async Task StoresFromConfiguration_AreFoundToo()
    {
        _saved.Add("Saved");
        _options.Stores["WithSecret"] = [];
        var lookup = CreateLookup(new()
        {
            ["VirtoCommerce:Settings:Override:CurrentValue:Tenants:Store:Forced:Captcha.Store.Mode"] = "Always",
            ["VirtoCommerce:Settings:Override:DefaultValue:Tenants:Store:Cloud:Captcha_Store_Provider"] = "HCaptcha",
            ["VirtoCommerce:Settings:Override:CurrentValue:Tenants:Store:Unrelated:Stores.TaxCalculationEnabled"] = "true",
        });

        Assert.Equal(["Cloud", "Forced", "Saved", "WithSecret"], (await lookup.GetStoresWithOwnSettingsAsync()).Order());
    }

    [Fact]
    public async Task AStoreMode_ForcedByConfiguration_CountsAsProtected()
    {
        _modes["Forced"] = ModuleConstants.Modes.Always;

        Assert.True(await CreateLookup(new() { ["VirtoCommerce:Settings:Override:CurrentValue:Tenants:Store:Forced:Captcha.Store.Mode"] = "Always" }).IsAnyStoreProtectedAsync());
        Assert.False(await CreateLookup([]).IsAnyStoreProtectedAsync());

        _modeOfEveryStore = ModuleConstants.Modes.Adaptive;
        Assert.True(await CreateLookup([]).IsAnyStoreProtectedAsync());
    }

    [Fact]
    public async Task TheAnswer_IsRememberedForAMinute_OrUntilAChange()
    {
        var lookup = CreateLookup([]);
        Assert.Empty(await lookup.GetRememberedStoresAsync());

        _saved.Add("New");
        Assert.Empty(await lookup.GetRememberedStoresAsync());
        lookup.Reset();
        Assert.Equal(["New"], await lookup.GetRememberedStoresAsync());

        _saved.Add("Newer");
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(["New", "Newer"], await lookup.GetRememberedStoresAsync());
    }

    private CaptchaStoreLookup CreateLookup(Dictionary<string, string> configuration)
    {
        var settings = new Mock<ISettingsManager>();
        settings.Setup(x => x.GetObjectSettingsAsync(It.IsAny<IEnumerable<string>>(), ModuleConstants.StoreSettingsType, It.IsAny<string>()))
            .ReturnsAsync((IEnumerable<string> _, string _, string id) =>
            [
                new ObjectSettingEntry(ModuleConstants.Settings.Store.Mode) { Value = id == null ? _modeOfEveryStore : _modes.GetValueOrDefault(id) },
            ]);

        return new TestLookup(_saved, settings.Object, new ConfigurationBuilder().AddInMemoryCollection(configuration).Build(), Options.Create(_options), _time);
    }

    private sealed class TestLookup(IList<string> saved, ISettingsManager settings, IConfiguration configuration, IOptions<CaptchaOptions> options, TimeProvider time)
        : CaptchaStoreLookup(null, settings, configuration, options, time)
    {
        protected override Task<IList<string>> GetSavedStoresAsync() => Task.FromResult<IList<string>>(saved.ToList());
    }
}
