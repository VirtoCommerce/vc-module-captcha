using System;
using System.Collections.Generic;

namespace VirtoCommerce.Captcha.Core.Models;

/// <summary>
/// What a provider's siteverify said about a token.
/// </summary>
public class CaptchaVerification
{
    public bool Success { get; set; }

    /// <summary>
    /// The provider could not be asked: network error, timeout, a 5xx answer or our own misconfiguration (missing or wrong secret).
    /// </summary>
    public bool Unavailable { get; set; }

    /// <summary>
    /// reCAPTCHA v3 score, 0.0 (bot) to 1.0 (human).
    /// </summary>
    public decimal? Score { get; set; }

    public string Action { get; set; }

    public string Hostname { get; set; }

    /// <summary>
    /// What identifies the token when its text does not: one solved ALTCHA task can be written in many ways. Null: the text identifies it.
    /// </summary>
    public string TokenId { get; set; }

    /// <summary>
    /// How long the token stays valid from now, when the provider knows it; the used token is remembered at least that long.
    /// </summary>
    public TimeSpan? TokenLifetime { get; set; }

    public IList<string> ErrorCodes { get; set; } = [];

    public static CaptchaVerification Failed(params string[] errorCodes) => new() { ErrorCodes = errorCodes };

    public static CaptchaVerification ProviderUnavailable(params string[] errorCodes) => new() { Unavailable = true, ErrorCodes = errorCodes };
}
