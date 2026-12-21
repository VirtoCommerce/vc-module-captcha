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

    public ISet<string> ProtectedOperations { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public AdaptiveCaptchaSettings Adaptive { get; set; } = new();
}

public class AdaptiveCaptchaSettings
{
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);

    public int FailedSignInsPerAccount { get; set; } = 3;

    public int FailedSignInsPerIp { get; set; } = 10;

    public int RequestsPerIp { get; set; } = 10;

    public int MessagesPerAddress { get; set; } = 3;

    public int RequestsPerOperationPerHour { get; set; } = 300;
}
