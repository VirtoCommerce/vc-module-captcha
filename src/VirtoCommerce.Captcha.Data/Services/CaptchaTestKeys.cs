using System;
using System.Collections.Generic;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// The providers' published test secrets. They accept a fixed dummy token from anyone, so they must never be used in production.
/// </summary>
public static class CaptchaTestKeys
{
    public static IReadOnlySet<string> Secrets { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        // Cloudflare Turnstile: always passes, always fails, "token already spent"
        "1x0000000000000000000000000000000AA",
        "2x0000000000000000000000000000000AA",
        "3x0000000000000000000000000000000AA",
        // hCaptcha
        "0x0000000000000000000000000000000000000000",
        // Google reCAPTCHA v2 (no v3 test keys exist)
        "6LeIxAcTAAAAAGG-vFI1TnRWxMZNFuojJ4WifJWe",
    };

    public static bool IsTestSecret(string secret) => !string.IsNullOrEmpty(secret) && Secrets.Contains(secret);
}
