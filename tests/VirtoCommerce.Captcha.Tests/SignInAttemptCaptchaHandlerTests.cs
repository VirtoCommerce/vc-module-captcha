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
    [Fact]
    public async Task FailedSignIns_MakeTheNextSignInAskForCaptcha_AndASuccessClearsThem()
    {
        var fixture = new GuardFixture();
        fixture.Settings.Mode = ModuleConstants.Modes.Adaptive;
        fixture.Settings.Adaptive.FailedSignInsPerAccount = 2;
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(null, null)).ReturnsAsync(fixture.Settings);
        var handler = new SignInAttemptCaptchaHandler(fixture.Counters, resolver.Object, new ClientIpResolver(), new HttpContextAccessor { HttpContext = fixture.HttpContext }, Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);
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
        var handler = new SignInAttemptCaptchaHandler(counters, resolver.Object, new ClientIpResolver(), new HttpContextAccessor(), Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);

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
        var handler = new SignInAttemptCaptchaHandler(counters.Object, resolver.Object, new ClientIpResolver(), new HttpContextAccessor(), Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);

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
        var handler = new SignInAttemptCaptchaHandler(counters.Object, resolver.Object, new ClientIpResolver(), new HttpContextAccessor(), Options.Create(new CaptchaOptions()), NullLogger<SignInAttemptCaptchaHandler>.Instance);

        await handler.Handle(new UserSignInAttemptEvent { UserName = "buyer", Succeeded = false });

        Assert.Empty(counters.Invocations);
    }
}
