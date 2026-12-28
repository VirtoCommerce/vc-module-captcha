using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Providers;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core;

namespace VirtoCommerce.Captcha.Tests;

internal sealed class GuardFixture
{
    public CaptchaSettings Settings { get; } = new()
    {
        Mode = ModuleConstants.Modes.Always,
        Provider = ModuleConstants.Providers.Simulator,
    };

    public CaptchaOptions Options { get; } = new() { Simulator = { Enabled = true } };

    public DefaultHttpContext HttpContext { get; } = new();

    public MemoryCaptchaCounterStore Counters { get; } = new(TimeProvider.System);

    public List<ICaptchaProvider> Providers { get; } = [];

    public ListLogger<CaptchaGuard> Logger { get; } = new();

    public GuardFixture()
    {
        Providers.Add(new SimulatorCaptchaProvider(Microsoft.Extensions.Options.Options.Create(Options)));
        HttpContext.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.7");
    }

    public void WithToken(string token) => HttpContext.Request.Headers["X-Captcha-Token"] = token;

    public void SignInWithPermissions(params string[] permissions)
    {
        var claims = permissions.Select(x => new Claim(PlatformConstants.Security.Claims.PermissionClaimType, x));
        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    public CaptchaGuard CreateGuard(ICaptchaCounterStore counters = null)
    {
        counters ??= Counters;
        var resolver = new Mock<ICaptchaSettingsResolver>();
        resolver.Setup(x => x.ResolveAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(() => Settings);

        var decisionLog = new CaptchaDecisionLog(new CaptchaMetrics(new TestMeterFactory()), TimeProvider.System, Logger);

        return new CaptchaGuard(
            resolver.Object,
            new AdaptiveCaptchaPolicy(counters),
            new CaptchaTokenVerifier(Providers, counters, Microsoft.Extensions.Options.Options.Create(Options), decisionLog),
            new ClientIpResolver(),
            new HttpContextAccessor { HttpContext = HttpContext },
            Microsoft.Extensions.Options.Options.Create(Options),
            decisionLog);
    }
}

internal sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, EventId Id, string Message)> Records { get; } = [];

    public IDisposable BeginScope<TState>(TState state) => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
    {
        Records.Add((logLevel, eventId, formatter(state, exception)));
    }
}

/// <summary>
/// A clock the test moves by hand.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan time) => _now += time;
}

internal sealed class TestMeterFactory : System.Diagnostics.Metrics.IMeterFactory
{
    public System.Diagnostics.Metrics.Meter Create(System.Diagnostics.Metrics.MeterOptions options) => new(options);

    public void Dispose()
    {
    }
}
