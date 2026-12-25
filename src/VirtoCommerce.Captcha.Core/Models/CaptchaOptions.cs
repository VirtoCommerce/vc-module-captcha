using System;
using System.Collections.Generic;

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

    public CaptchaProviderOptions Turnstile { get; set; } = new();

    public CaptchaProviderOptions ReCaptchaV3 { get; set; } = new();

    public CaptchaProviderOptions HCaptcha { get; set; } = new();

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
            _ => null,
        };
    }

    private CaptchaProviderOptions GetStoreProviderOptions(string provider, string storeId)
    {
        return !string.IsNullOrEmpty(storeId) && Stores.TryGetValue(storeId, out var storeProviders)
            ? storeProviders?.GetValueOrDefault(provider)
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

public class SimulatorOptions
{
    /// <summary>
    /// The Simulator provider accepts made-up tokens and must never be on in production. It only works when this is set explicitly.
    /// </summary>
    public bool Enabled { get; set; }
}
