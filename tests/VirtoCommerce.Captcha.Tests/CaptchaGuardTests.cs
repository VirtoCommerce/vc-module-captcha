using System;
using System.Threading.Tasks;
using Moq;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Platform.Core.Security.Captcha;
using Xunit;

namespace VirtoCommerce.Captcha.Tests;

public class CaptchaGuardTests
{
    private static CaptchaRequest Registration(string email = "buyer@example.com") => new() { Operation = "requestRegistration", ScopeType = "Store", ScopeId = "B2B-store", Subject = email };

    [Fact]
    public async Task Off_DoesNotAsk()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Off;

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.NotRequired, result.Status);
    }

    [Fact]
    public async Task KillSwitch_TurnsEverythingOff()
    {
        var fixture = new GuardFixture();
        fixture.Options.Enabled = false;

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.NotRequired, result.Status);
    }

    [Fact]
    public async Task AnyMarkedOperation_IsProtected_UnlessAnAdministratorExcludesIt()
    {
        var fixture = new GuardFixture();
        var request = new CaptchaRequest { Operation = "operation-of-another-module" };

        Assert.Equal(CaptchaCheckStatus.Required, (await fixture.CreateGuard().CheckAsync(request, TestContext.Current.CancellationToken)).Status);

        fixture.Settings.ExcludedOperations.Add("Operation-Of-Another-Module");
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await fixture.CreateGuard().CheckAsync(request, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Adaptive_OneAddress_CannotTurnTheCaptchaOnForEveryone()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.RequestsPerIp = 2;
        fixture.Settings.Adaptive.RequestsPerOperationPerHour = 5;
        var guard = fixture.CreateGuard();

        for (var i = 0; i < 50; i++)
        {
            await guard.CheckAsync(Registration($"robot-{i}@example.com"), TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, await fixture.Counters.GetAsync(CaptchaCounterKeys.RequestsPerOperation("requestRegistration")));
        Assert.Equal(CaptchaCheckStatus.NotRequired, await CheckFromAsync(fixture, guard, Registration("buyer@example.com"), "198.51.100.1"));
    }

    [Fact]
    public async Task Adaptive_ABurstFromManyAddresses_NeedsACaptcha_ButSignInsAreNotCountedAsABurst()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.RequestsPerOperationPerHour = 5;
        var guard = fixture.CreateGuard();

        for (var i = 1; i <= 5; i++)
        {
            Assert.Equal(CaptchaCheckStatus.NotRequired, await CheckFromAsync(fixture, guard, Registration($"buyer-{i}@example.com"), $"198.51.100.{i}"));
            await CheckFromAsync(fixture, guard, new CaptchaRequest { Operation = "sign-in:password", Subject = $"buyer-{i}" }, $"198.51.100.{i}");
        }

        Assert.Equal(CaptchaCheckStatus.Required, await CheckFromAsync(fixture, guard, Registration("buyer-6@example.com"), "198.51.100.6"));
        Assert.Equal(CaptchaCheckStatus.NotRequired, await CheckFromAsync(fixture, guard, new CaptchaRequest { Operation = "sign-in:password", Subject = "buyer-6" }, "198.51.100.7"));
    }

    [Fact]
    public async Task AFlood_WritesOneLogRecord_WithTheValueAndTheLimitOfTheSignal()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Report;
        fixture.Settings.Adaptive.MessagesPerAddress = 1;
        var guard = fixture.CreateGuard();

        for (var i = 0; i < 20; i++)
        {
            await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);
        }

        var record = Assert.Single(fixture.Logger.Records);
        Assert.Equal(CaptchaDecisionLog.EventIds.WouldRequire, record.Id);
        Assert.Contains("messages-per-address 2/1", record.Message);
        Assert.DoesNotContain("buyer@example.com", record.Message);
        // The caller chose this store id, and the settings do not know it
        Assert.DoesNotContain("B2B-store", record.Message);
    }

    [Theory]
    [InlineData("shop.example", CaptchaCheckStatus.Passed)]
    [InlineData("SHOP.example", CaptchaCheckStatus.Passed)]
    [InlineData("evil.example", CaptchaCheckStatus.Invalid)]
    public async Task ATokenSolvedOnAnotherHost_IsRefused_WhenHostsAreListed(string hostname, CaptchaCheckStatus expected)
    {
        var fixture = new GuardFixture();
        fixture.Options.AllowedHostnames.Add("shop.example");
        var provider = new Mock<ICaptchaProvider>();
        provider.SetupGet(x => x.Name).Returns("Custom");
        provider.Setup(x => x.GetSiteKey(It.IsAny<string>(), It.IsAny<string>())).Returns("custom-key");
        provider.Setup(x => x.VerifyAsync(It.IsAny<CaptchaVerificationRequest>(), It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(new CaptchaVerification { Success = true, Hostname = hostname });
        fixture.Providers.Add(provider.Object);
        fixture.Settings.Provider = "Custom";
        fixture.WithToken("token-1");

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
        Assert.Equal("custom-key", result.SiteKey);
    }

    private static async Task<CaptchaCheckStatus> CheckFromAsync(GuardFixture fixture, CaptchaGuard guard, CaptchaRequest request, string ip)
    {
        fixture.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
        return (await guard.CheckAsync(request, TestContext.Current.CancellationToken)).Status;
    }

    [Fact]
    public async Task Always_WithoutToken_IsRequired_AndTellsHowToShowTheWidget()
    {
        var fixture = new GuardFixture();

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.Required, result.Status);
        Assert.Equal(CaptchaConstants.ErrorCodes.Required, result.ErrorCode);
        Assert.Equal("Simulator", result.Provider);
        Assert.Equal("simulator", result.SiteKey);
        Assert.Equal("requestRegistration", result.Action);
    }

    [Theory]
    [InlineData("pass:1", CaptchaCheckStatus.Passed)]
    [InlineData("fail", CaptchaCheckStatus.Invalid)]
    [InlineData("score:0.2:1", CaptchaCheckStatus.Invalid)]
    [InlineData("score:0.7:1", CaptchaCheckStatus.Passed)]
    [InlineData("unavailable", CaptchaCheckStatus.Unavailable)]
    public async Task Token_IsCheckedByTheProvider(string token, CaptchaCheckStatus expected)
    {
        var fixture = new GuardFixture();
        fixture.WithToken(token);

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task UsedToken_IsRefusedTheSecondTime()
    {
        var fixture = new GuardFixture();
        fixture.WithToken("pass:replay");
        var guard = fixture.CreateGuard();

        var first = await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);
        var second = await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.Passed, first.Status);
        Assert.Equal(CaptchaCheckStatus.Invalid, second.Status);
    }

    [Fact]
    public async Task TokenOfAnUnavailableCheck_CanBeUsedAgain()
    {
        var fixture = new GuardFixture();
        fixture.WithToken("unavailable:1");
        var guard = fixture.CreateGuard();

        var first = await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);
        var second = await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.Unavailable, first.Status);
        Assert.Equal(CaptchaCheckStatus.Unavailable, second.Status);
    }

    [Fact]
    public async Task Simulator_IsRefused_WhenNotEnabledInAppSettings()
    {
        var fixture = new GuardFixture();
        fixture.Options.Simulator.Enabled = false;
        fixture.WithToken("pass:1");

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.Unavailable, result.Status);
    }

    [Fact]
    public async Task BypassPermission_LetsAnAuthenticatedCallerThrough()
    {
        var fixture = new GuardFixture();
        fixture.SignInWithPermissions(ModuleConstants.Security.Permissions.Bypass);

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.NotRequired, result.Status);
    }

    [Fact]
    public async Task Adaptive_FirstRequestsPass_ThenTooManyMessagesToOneAddressNeedACaptcha()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.MessagesPerAddress = 2;
        var guard = fixture.CreateGuard();

        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status);
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status);
        Assert.Equal(CaptchaCheckStatus.Required, (await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status);

        // Another address from the same IP is still fine
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(Registration("other@example.com"), TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Adaptive_AfterAnInvalidToken_TheAddressNeedsACaptcha()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Always;
        fixture.WithToken("fail");
        var guard = fixture.CreateGuard();
        await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);

        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.HttpContext.Request.Headers.Remove("X-Captcha-Token");

        Assert.Equal(CaptchaCheckStatus.Required, (await guard.CheckAsync(Registration("new@example.com"), TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task Report_NeverBlocks()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Report;
        fixture.Settings.Adaptive.MessagesPerAddress = 1;
        var guard = fixture.CreateGuard();

        await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);
        var result = await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.NotRequired, result.Status);
    }

    [Fact]
    public async Task BuyerIp_IsTakenFromTheHeader_OnlyWithThePermission()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.RequestsPerIp = 1;
        fixture.HttpContext.Request.Headers[ModuleConstants.BuyerIpHeaderName] = "198.51.100.1";
        var guard = fixture.CreateGuard();

        // Anonymous: the header is ignored, both requests count against the connection address
        await guard.CheckAsync(new CaptchaRequest { Operation = "sign-in:password" }, TestContext.Current.CancellationToken);
        Assert.Equal(CaptchaCheckStatus.Required, (await guard.CheckAsync(new CaptchaRequest { Operation = "sign-in:password" }, TestContext.Current.CancellationToken)).Status);

        // A BFF with the permission: each buyer counts on its own
        fixture.SignInWithPermissions(ModuleConstants.Security.Permissions.ForwardBuyerIp);
        fixture.HttpContext.Request.Headers[ModuleConstants.BuyerIpHeaderName] = "198.51.100.2";
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(new CaptchaRequest { Operation = "sign-in:password" }, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task CounterFailure_InReport_LetsTheRequestRun_AndInAdaptive_AsksForCaptcha()
    {
        var fixture = new GuardFixture();
        var counters = new Mock<ICaptchaCounterStore>();
        counters.Setup(x => x.IncrementAsync(It.IsAny<string>(), It.IsAny<TimeSpan>())).ThrowsAsync(new InvalidOperationException("redis down"));
        counters.Setup(x => x.GetAsync(It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("redis down"));
        var guard = fixture.CreateGuard(counters.Object);

        fixture.Settings.Mode = ModuleConstants.Modes.Report;
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status);

        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        Assert.Equal(CaptchaCheckStatus.Required, (await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status);

        fixture.WithToken("pass:1");
        Assert.Equal(CaptchaCheckStatus.Unavailable, (await guard.CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task ARejectedToken_IsNotRemembered_SoJunkTakesNoRoom()
    {
        var fixture = new GuardFixture();
        fixture.WithToken("fail");

        await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(0, await fixture.Counters.GetAsync(CaptchaCounterKeys.UsedToken("fail")));
    }

    [Fact]
    public async Task Turnstile_TokenWithoutTheOperationsAction_IsRefused()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Provider = ModuleConstants.Providers.Turnstile;
        fixture.Options.Turnstile.SecretKey = "real-secret";
        var provider = new Mock<ICaptchaProvider>();
        provider.SetupGet(x => x.Name).Returns(ModuleConstants.Providers.Turnstile);
        provider.SetupGet(x => x.IsActionRequired).Returns(true);
        provider.Setup(x => x.GetSecretKey(null)).Returns("real-secret");
        provider.Setup(x => x.VerifyAsync(It.IsAny<CaptchaVerificationRequest>(), It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(new CaptchaVerification { Success = true, Action = null });
        fixture.Providers.Add(provider.Object);
        fixture.WithToken("token-without-action");

        var result = await fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.Invalid, result.Status);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    public void IpAddresses_AreCountedPerIPv4AddressOrIPv6Network(string ip, string expected)
    {
        Assert.Equal(expected, CaptchaCounterKeys.NormalizeIp(ip));
    }

    [Theory]
    [InlineData("sign-in:password", "sign_in_password")]
    [InlineData("requestRegistration", "requestRegistration")]
    public void ProviderAction_HasOnlyLettersDigitsAndUnderscores(string operation, string expected)
    {
        Assert.Equal(expected, VirtoCommerce.Captcha.Data.Services.CaptchaGuard.ToProviderAction(operation));
    }
}
