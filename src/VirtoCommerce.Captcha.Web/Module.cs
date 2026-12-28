using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Captcha.Data.Handlers;
using VirtoCommerce.Captcha.Data.Providers;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Settings.Events;

namespace VirtoCommerce.Captcha.Web;

public class Module : IModule, IHasConfiguration, IHasHostEnvironment
{
    public ManifestModuleInfo ModuleInfo { get; set; }

    public IConfiguration Configuration { get; set; }

    public IHostEnvironment HostEnvironment { get; set; }

    public void Initialize(IServiceCollection serviceCollection)
    {
        serviceCollection.AddOptions<CaptchaOptions>().Bind(Configuration.GetSection(CaptchaOptions.SectionName));

        serviceCollection.AddHttpClient(SiteverifyCaptchaProvider.HttpClientName);
        serviceCollection.AddSingleton<ICaptchaProvider, TurnstileCaptchaProvider>();
        serviceCollection.AddSingleton<ICaptchaProvider, ReCaptchaV3CaptchaProvider>();
        serviceCollection.AddSingleton<ICaptchaProvider, HCaptchaCaptchaProvider>();
        serviceCollection.AddSingleton<AltchaCaptchaProvider>();
        serviceCollection.AddSingleton<ICaptchaProvider>(provider => provider.GetRequiredService<AltchaCaptchaProvider>());
        serviceCollection.AddSingleton<ICaptchaProvider, SimulatorCaptchaProvider>();

        serviceCollection.TryAddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton<MemoryCaptchaCounterStore>();
        // Shared counters when the platform runs with Redis, so a limit holds across instances
        serviceCollection.AddSingleton<ICaptchaCounterStore>(provider =>
            provider.GetService<IConnectionMultiplexer>() is { } redis
                ? new ResilientCaptchaCounterStore(
                    new RedisCaptchaCounterStore(redis, provider.GetRequiredService<IOptions<CaptchaOptions>>()),
                    provider.GetRequiredService<MemoryCaptchaCounterStore>(),
                    provider.GetRequiredService<TimeProvider>(),
                    provider.GetRequiredService<CaptchaDecisionLog>())
                : provider.GetRequiredService<MemoryCaptchaCounterStore>());

        serviceCollection.AddSingleton<ICaptchaSettingsResolver, CaptchaSettingsResolver>();
        serviceCollection.AddSingleton<ICaptchaStoreLookup, CaptchaStoreLookup>();
        serviceCollection.AddSingleton<CaptchaReadinessChecker>();
        serviceCollection.AddSingleton<IAdaptiveCaptchaPolicy, AdaptiveCaptchaPolicy>();
        serviceCollection.AddSingleton<IClientIpResolver, ClientIpResolver>();
        serviceCollection.AddSingleton<SignInFailureCounter>();
        serviceCollection.AddSingleton<CaptchaMetrics>();
        serviceCollection.AddSingleton<CaptchaDecisionLog>();
        serviceCollection.AddSingleton<CaptchaTokenVerifier>();
        serviceCollection.AddHttpContextAccessor();

        // Replaces the platform's NullCaptchaGuard
        serviceCollection.AddSingleton<ICaptchaGuard, CaptchaGuard>();

        serviceCollection.AddTransient<SignInAttemptCaptchaHandler>();
        serviceCollection.AddTransient<CaptchaSettingsChangeHandler>();
    }

    public void PostInitialize(IApplicationBuilder appBuilder)
    {
        var serviceProvider = appBuilder.ApplicationServices;

        var settingsRegistrar = serviceProvider.GetRequiredService<ISettingsRegistrar>();
        settingsRegistrar.RegisterSettings(ModuleConstants.Settings.AllSettings, ModuleInfo.Id);
        // Stores get their own mode, provider and site key; Platform knows nothing about stores, so the module registers them for the "Store" type
        settingsRegistrar.RegisterSettingsForType(ModuleConstants.Settings.Store.AllStoreSettings, ModuleConstants.StoreSettingsType);

        var permissionsRegistrar = serviceProvider.GetRequiredService<IPermissionsRegistrar>();
        permissionsRegistrar.RegisterPermissions(ModuleInfo.Id, "Captcha", ModuleConstants.Security.Permissions.AllPermissions);

        appBuilder.RegisterEventHandler<UserSignInAttemptEvent, SignInAttemptCaptchaHandler>();
        appBuilder.RegisterEventHandler<ObjectSettingChangingEvent, CaptchaSettingsChangeHandler>();
        appBuilder.RegisterEventHandler<ObjectSettingChangedEvent, CaptchaSettingsChangeHandler>();

        CheckConfiguration(serviceProvider);
    }

    public void Uninstall()
    {
        // Nothing to clean up: the module keeps no data
    }

    /// <summary>
    /// Warns at startup about settings that make captcha useless or unsafe.
    /// </summary>
    private void CheckConfiguration(IServiceProvider serviceProvider)
    {
        var logger = serviceProvider.GetRequiredService<ILogger<Module>>();
        var options = serviceProvider.GetRequiredService<IOptions<CaptchaOptions>>().Value;
        var isDevelopment = HostEnvironment?.IsDevelopment() == true;

        var secrets = new[] { options.Turnstile, options.ReCaptchaV3, options.HCaptcha }
            .Concat(options.Stores.Values.SelectMany(x => x.Values))
            .Select(x => x?.SecretKey);

        if (!isDevelopment && secrets.Any(CaptchaTestKeys.IsTestSecret))
        {
            logger.LogError("Captcha is configured with a provider's published test secret outside Development. Anyone can pass it with the dummy token: set the real secret key.");
        }

        if (options.Simulator.Enabled)
        {
            var level = isDevelopment ? LogLevel.Information : LogLevel.Error;
            logger.Log(level, "Captcha Simulator provider is enabled (Captcha:Simulator:Enabled). It accepts made-up tokens and is meant for local runs and tests only.");
        }

        if (serviceProvider.GetService<IConnectionMultiplexer>() == null)
        {
            logger.LogInformation("Captcha counts adaptive signals in memory. With several platform instances, configure Redis so the limits are shared.");
        }

        CheckForwardedHeaders(logger, isDevelopment);

        if (options.Enabled)
        {
            // Settings are read asynchronously, so the check runs once the platform has started
            serviceProvider.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() =>
            {
                _ = CheckReadinessAsync(serviceProvider, logger);
                _ = CheckRedisAsync(serviceProvider, logger);
            });
        }
    }

    /// <summary>
    /// The settings API refuses to turn captcha on without a working provider, but a mode can also come from configuration,
    /// and a secret can disappear from it later.
    /// </summary>
    private static async Task CheckReadinessAsync(IServiceProvider serviceProvider, ILogger logger)
    {
        try
        {
            var problems = await serviceProvider.GetRequiredService<CaptchaReadinessChecker>().GetProblemsAsync();
            foreach (var problem in problems)
            {
                logger.LogError("Captcha is on, but its provider is not ready, so every request that needs a captcha is refused. {Problem}", problem);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Captcha could not check its provider settings at startup");
        }
    }

    private static async Task CheckRedisAsync(IServiceProvider serviceProvider, ILogger logger)
    {
        if (serviceProvider.GetService<IConnectionMultiplexer>() is not { } redis)
        {
            return;
        }

        try
        {
            await new RedisCaptchaCounterStore(redis, serviceProvider.GetRequiredService<IOptions<CaptchaOptions>>()).EnsureSupportedAsync();
        }
        catch (NotSupportedException)
        {
            logger.LogError("Captcha needs Redis {Version} or newer for shared counters. With this Redis each platform instance counts in its own memory, so the limits work per instance.", RedisCaptchaCounterStore.MinRedisVersion);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Captcha could not reach Redis at startup. Until it answers, each platform instance counts in its own memory.");
        }
    }

    private void CheckForwardedHeaders(ILogger logger, bool isDevelopment)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase))
        {
            if (!isDevelopment)
            {
                logger.LogWarning("Forwarded headers are off (ASPNETCORE_FORWARDEDHEADERS_ENABLED). If the platform runs behind a proxy, all visitors share the proxy's address " +
                    "and its captcha limits: a few robots turn the captcha on for everyone. Ignore this without a proxy.");
            }
        }
        else if (!HasValue("ForwardedHeaders:KnownProxies") &&
            !HasValue("ForwardedHeaders:KnownIPNetworks"))
        {
            logger.LogWarning("Forwarded headers are trusted from any address (ForwardedHeaders:KnownProxies and KnownIPNetworks are empty). " +
                "A client can set X-Forwarded-For and change its address between requests, which weakens the captcha limits per address.");
        }
    }

    // A list may come as an array (KnownProxies:0) or as one comma-separated value
    private bool HasValue(string key) => !string.IsNullOrWhiteSpace(Configuration[key]) || !string.IsNullOrWhiteSpace(Configuration[key + ":0"]);
}
