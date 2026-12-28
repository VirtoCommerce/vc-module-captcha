using System;
using System.Collections.Generic;

namespace VirtoCommerce.Captcha.Core.Models;

/// <summary>
/// The captcha settings in effect for one scope (global or a store), after store values fall back to the global ones.
/// </summary>
public class CaptchaSettings
{
    public string Mode { get; set; } = ModuleConstants.Modes.Off;

    public string Provider { get; set; } = ModuleConstants.Providers.Turnstile;

    public string SiteKey { get; set; }

    public decimal MinScore { get; set; } = 0.5m;

    /// <summary>
    /// The store whose settings and secret apply; null for the global ones.
    /// </summary>
    public string StoreId { get; set; }

    /// <summary>
    /// Marked operations that run without a captcha anyway.
    /// </summary>
    public ISet<string> ExcludedOperations { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public AdaptiveCaptchaSettings Adaptive { get; set; } = new();
}

public class AdaptiveCaptchaSettings
{
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);

    public int FailedSignInsPerAccount { get; set; } = 3;

    public int FailedSignInsPerIp { get; set; } = 10;

    /// <summary>
    /// Failed sign-ins to any accounts from any addresses, after which every sign-in needs a captcha.
    /// </summary>
    public int FailedSignInsTotal { get; set; } = 100;

    /// <summary>
    /// How many failures of one address count towards <see cref="FailedSignInsTotal"/>, so one client cannot turn the captcha on for everyone.
    /// </summary>
    public int FailedSignInsTotalPerIp { get; set; } = 5;

    /// <summary>
    /// Also how many requests of one address count towards <see cref="RequestsPerOperationPerHour"/>.
    /// </summary>
    public int RequestsPerIp { get; set; } = 10;

    public int MessagesPerAddress { get; set; } = 3;

    public int RequestsPerOperationPerHour { get; set; } = 300;
}
