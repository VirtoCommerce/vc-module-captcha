using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Handlers;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using Xunit;

namespace VirtoCommerce.Captcha.Tests;

public class SignInAttemptCaptchaHandlerTests
{
    private readonly Mock<ICaptchaStoreLookup> _stores = new();

    [Fact]
    public async Task FailedSignIns_MakeTheNextSignInAskForCaptcha_AndASuccessClearsThem()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.FailedSignInsPerAccount = 2;
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(null, null)).ReturnsAsync(fixture.Settings);
        var handler = new SignInAttemptCaptchaHandler(CreateCounter(fixture.Counters), resolver.Object, _stores.Object, new ClientIpResolver(), new HttpContextAccessor { HttpContext = fixture.HttpContext }, Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);
        var guard = fixture.CreateGuard();
        var signIn = new CaptchaRequest { Operation = "sign-in:password", Subject = "Buyer@Example.com" };

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer@example.com", Succeeded = false });
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(signIn, TestContext.Current.CancellationToken)).Status);

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer@example.com", Succeeded = false });
        Assert.Equal(CaptchaCheckStatus.Required, (await guard.CheckAsync(signIn, TestContext.Current.CancellationToken)).Status);

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer@example.com", Succeeded = true });
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(signIn, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task OperatorActions_AreNotCounted()
    {
        var counters = new MemoryCaptchaCounterStore(TimeProvider.System);
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(null, null)).ReturnsAsync(new CaptchaSettings { Mode = ModuleConstants.Modes.Adaptive });
        var handler = new SignInAttemptCaptchaHandler(CreateCounter(counters), resolver.Object, _stores.Object, new ClientIpResolver(), new HttpContextAccessor(), Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false, OperatorUserId = "admin-id" });

        Assert.Equal(0, await counters.GetAsync(CaptchaCounterKeys.FailedSignInsPerAccount("buyer")));
    }

    [Fact]
    public async Task ACounterFailure_NeverBreaksTheSignIn()
    {
        var counters = new Mock<ICaptchaCounterStore>();
        counters.Setup(x => x.IncrementAsync(It.IsAny<string>(), It.IsAny<TimeSpan>())).ThrowsAsync(new InvalidOperationException("redis down"));
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(null, null)).ReturnsAsync(new CaptchaSettings { Mode = ModuleConstants.Modes.Adaptive });
        var handler = new SignInAttemptCaptchaHandler(CreateCounter(counters.Object), resolver.Object, _stores.Object, new ClientIpResolver(), new HttpContextAccessor(), Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);

        var exception = await Record.ExceptionAsync(() => handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false }));

        Assert.Null(exception);
        Assert.NotEmpty(counters.Invocations);
    }

    [Fact]
    public async Task NothingIsCounted_WhenCaptchaIsOff()
    {
        var counters = new Mock<ICaptchaCounterStore>(MockBehavior.Strict);
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(null, null)).ReturnsAsync(new CaptchaSettings { Mode = ModuleConstants.Modes.Off });
        var handler = new SignInAttemptCaptchaHandler(CreateCounter(counters.Object), resolver.Object, _stores.Object, new ClientIpResolver(), new HttpContextAccessor(), Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false });
        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = true });

        Assert.Empty(counters.Invocations);
    }

    [Fact]
    public async Task FailuresAreCounted_WhenOnlyAStoreUsesCaptcha()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Off;
        _stores.Setup(x => x.IsAnyStoreProtectedAsync()).ReturnsAsync(true);

        await CreateHandler(fixture).Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false });

        Assert.Equal(1, await fixture.Counters.GetAsync(CaptchaCounterKeys.FailedSignInsPerAccount("buyer")));
    }

    [Fact]
    public async Task FailuresOfManyAccountsFromManyAddresses_MakeEverySignInAskForCaptcha()
    {
        var fixture = AdaptiveFixture();
        var handler = CreateHandler(fixture);

        for (var i = 0; i < 6; i++)
        {
            await FailAsync(fixture, handler, $"buyer-{i}", $"198.51.100.{i}");
        }

        fixture.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.200");
        var guard = fixture.CreateGuard();
        Assert.Equal(CaptchaCheckStatus.Required, (await guard.CheckAsync(new CaptchaRequest { Operation = "sign-in:password", Subject = "someone-else" }, TestContext.Current.CancellationToken)).Status);
        // Only sign-ins: a registration is not what the attack does
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await guard.CheckAsync(new CaptchaRequest { Operation = "requestRegistration", Subject = "new@example.com" }, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task FailuresOfOneAddress_DoNotTurnTheCaptchaOnForEveryone()
    {
        var fixture = AdaptiveFixture();
        var handler = CreateHandler(fixture);

        for (var i = 0; i < 50; i++)
        {
            await FailAsync(fixture, handler, $"buyer-{i}", "198.51.100.1");
        }

        fixture.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.200");
        var signIn = new CaptchaRequest { Operation = "sign-in:password", Subject = "someone-else" };

        Assert.Equal(2, await fixture.Counters.GetAsync(CaptchaCounterKeys.FailedSignInsTotal));
        Assert.Equal(CaptchaCheckStatus.NotRequired, (await fixture.CreateGuard().CheckAsync(signIn, TestContext.Current.CancellationToken)).Status);
    }

    [Fact]
    public async Task FailuresAreCountedByTheTypedName_SoTheCaptchaDoesNotTellWhichNamesBelongToAnAccount()
    {
        var fixture = AdaptiveFixture();
        fixture.Settings.Adaptive.FailedSignInsPerAccount = 2;
        var handler = CreateHandler(fixture);

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer@example.com", UserId = "user-1", Succeeded = false });
        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer@example.com", UserId = "user-1", Succeeded = false });

        Assert.Equal(CaptchaCheckStatus.Required, await SignInStatusAsync(fixture, "Buyer@Example.com"));
        Assert.Equal(CaptchaCheckStatus.NotRequired, await SignInStatusAsync(fixture, "buyer"));
    }

    [Theory]
    [InlineData(SignInFailureReason.RequiresTwoFactor, 0)]
    // The caller sees only "failed" for these, so the captcha must not tell them apart from a wrong password
    [InlineData(SignInFailureReason.InvalidPassword, 1)]
    [InlineData(SignInFailureReason.UserNotFound, 1)]
    [InlineData(SignInFailureReason.TwoFactorUnavailable, 1)]
    [InlineData(SignInFailureReason.PasswordLoginDisabled, 1)]
    public async Task OnlyTheFirstStepOfATwoFactorSignIn_IsNotAFailure(string reason, long expected)
    {
        var fixture = AdaptiveFixture();

        await CreateHandler(fixture).Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false, FailureReason = reason });

        Assert.Equal(expected, await fixture.Counters.GetAsync(CaptchaCounterKeys.FailedSignInsPerAccount("buyer")));
    }

    [Fact]
    public async Task ASignOut_DoesNotClearTheFailures()
    {
        var fixture = AdaptiveFixture();
        var handler = CreateHandler(fixture);
        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false });

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = true, SignInType = SignInType.Logout });

        Assert.Equal(1, await fixture.Counters.GetAsync(CaptchaCounterKeys.FailedSignInsPerAccount("buyer")));
    }

    private static async Task<CaptchaCheckStatus> SignInStatusAsync(GuardFixture fixture, string userName)
    {
        var request = new CaptchaRequest { Operation = "sign-in:password", Subject = userName };
        return (await fixture.CreateGuard().CheckAsync(request, TestContext.Current.CancellationToken)).Status;
    }

    private SignInFailureCounter CreateCounter(ICaptchaCounterStore counters) => new(counters);

    private static GuardFixture AdaptiveFixture()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.FailedSignInsTotal = 6;
        fixture.Settings.Adaptive.FailedSignInsTotalPerIp = 2;
        return fixture;
    }

    private static Task FailAsync(GuardFixture fixture, SignInAttemptCaptchaHandler handler, string userName, string ip)
    {
        fixture.HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
        return handler.Handle(new UserSignInAttemptEvent { UserName = userName, Succeeded = false });
    }

    private SignInAttemptCaptchaHandler CreateHandler(GuardFixture fixture)
    {
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(null, null)).ReturnsAsync(fixture.Settings);
        return new SignInAttemptCaptchaHandler(CreateCounter(fixture.Counters), resolver.Object, _stores.Object, new ClientIpResolver(), new HttpContextAccessor { HttpContext = fixture.HttpContext }, Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);
    }
}
