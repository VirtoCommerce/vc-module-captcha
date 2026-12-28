using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtoCommerce.Captcha.Core.Models;

/// <summary>
/// The "Captcha" section of appsettings: provider secrets and the kill switch. Secrets are never stored in the database or returned by any API.
/// </summary>
public class CaptchaOptions
{
    public const string SectionName = "Captcha";

    /// <summary>
    /// False turns captcha off everywhere, whatever the settings say.
    /// </summary>
    public bool Enabled { get; set; } = true;

    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>
    /// The first part of every counter key in Redis. Give each application its own when several share one Redis.
    /// </summary>
    public string RedisKeyPrefix { get; set; } = "vc:captcha";

    /// <summary>
    /// Host names of the pages that may show the widget. When set, a token solved on another host is refused. Empty: only the provider's own domain list applies.
    /// </summary>
    public IList<string> AllowedHostnames { get; set; } = [];

    public CaptchaProviderOptions Turnstile { get; set; } = new();

    public CaptchaProviderOptions ReCaptchaV3 { get; set; } = new();

    public CaptchaProviderOptions HCaptcha { get; set; } = new();

    public AltchaOptions Altcha { get; set; } = new();

    public SimulatorOptions Simulator { get; set; } = new();

    /// <summary>
    /// Secrets for stores that use their own provider account: Stores:&lt;storeId&gt;:&lt;Provider&gt;:SecretKey.
    /// </summary>
    public Dictionary<string, Dictionary<string, CaptchaProviderOptions>> Stores { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public CaptchaProviderOptions GetProviderOptions(string provider, string storeId = null)
    {
        var storeOptions = GetStoreProviderOptions(provider, storeId);
        if (!string.IsNullOrEmpty(storeOptions?.SecretKey))
        {
            return storeOptions;
        }

        return provider switch
        {
            ModuleConstants.Providers.Turnstile => Turnstile,
            ModuleConstants.Providers.ReCaptchaV3 => ReCaptchaV3,
            ModuleConstants.Providers.HCaptcha => HCaptcha,
            ModuleConstants.Providers.Altcha => Altcha,
            _ => null,
        };
    }

    private CaptchaProviderOptions GetStoreProviderOptions(string provider, string storeId)
    {
        return !string.IsNullOrEmpty(storeId) && Stores.TryGetValue(storeId, out var storeProviders)
            // The binder creates the inner dictionary, so its keys are case-sensitive
            ? storeProviders?.FirstOrDefault(x => string.Equals(x.Key, provider, StringComparison.OrdinalIgnoreCase)).Value
            : null;
    }
}

public class CaptchaProviderOptions
{
    public string SecretKey { get; set; }

    /// <summary>
    /// Overrides the provider's siteverify address, for tests only.
    /// </summary>
    public string VerifyUrl { get; set; }
}

/// <summary>
/// ALTCHA: the platform issues the tasks and checks them itself. SecretKey is the HMAC key that signs the tasks.
/// </summary>
public class AltchaOptions : CaptchaProviderOptions
{
    /// <summary>
    /// A shorter key could be guessed from one issued task, and with it anyone could sign tasks of their own.
    /// </summary>
    public const int MinSecretKeyLength = 32;

    /// <summary>
    /// PBKDF2 iterations of one attempt. Higher makes each attempt dearer, for the browser and for the server that issues the task.
    /// </summary>
    public int Cost { get; set; } = 5000;

    /// <summary>
    /// The most attempts a task needs; the least is half of it. Higher makes a task longer for the browser only.
    /// Browsers gain nothing from more threads here (Chrome on a desktop makes 400-800 attempts a second at the default cost),
    /// so the default takes a desktop 1-2 seconds. ALTCHA's own advice of 10000 took 20 seconds.
    /// </summary>
    public int MaxAttempts { get; set; } = 1000;

    /// <summary>
    /// How long a task can be solved and used.
    /// </summary>
    public int LifetimeSeconds { get; set; } = 600;
}

public class SimulatorOptions
{
    /// <summary>
    /// The Simulator provider accepts made-up tokens and must never be on in production. It only works when this is set explicitly.
    /// </summary>
    public bool Enabled { get; set; }
}
