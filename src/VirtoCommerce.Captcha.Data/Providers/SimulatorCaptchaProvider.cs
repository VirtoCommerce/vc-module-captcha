using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Providers;

/// <summary>
/// A test provider that simulates siteverify answers without a network, for local runs, CI and end-to-end tests:
/// "pass" passes, "fail" fails, "score:0.3" passes with that score, "unavailable" acts as a provider that is down.
/// A suffix after a second colon makes a token unique ("pass:42"), so the used-token check can be tested too.
/// Works only when Captcha:Simulator:Enabled is true in the application settings.
/// </summary>
public class SimulatorCaptchaProvider(IOptions<CaptchaOptions> options) : ICaptchaProvider
{
    public const string SiteKey = "simulator";

    public string Name => ModuleConstants.Providers.Simulator;

    public bool HasScore => true;

    public string GetSiteKey(string configuredSiteKey, string storeId) => SiteKey;

    public string GetProblem(string siteKey, string storeId)
    {
        return options.Value.Simulator.Enabled
            ? null
            : "the Simulator provider is for tests and is turned off. Choose another provider, or set Captcha:Simulator:Enabled in the application settings of a test installation.";
    }

    public Task<CaptchaVerification> VerifyAsync(CaptchaVerificationRequest request, CancellationToken cancellationToken)
    {
        if (!options.Value.Simulator.Enabled)
        {
            return Task.FromResult(CaptchaVerification.ProviderUnavailable("simulator-disabled"));
        }

        var parts = (request.Token ?? string.Empty).Split(':');
        var kind = parts[0].ToLowerInvariant();

        var result = kind switch
        {
            "pass" => new CaptchaVerification { Success = true, Score = 0.9m },
            "unavailable" => CaptchaVerification.ProviderUnavailable("simulated-unavailable"),
            "score" when parts.Length > 1 && decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var score)
                => new CaptchaVerification { Success = true, Score = Math.Clamp(score, 0m, 1m) },
            _ => CaptchaVerification.Failed("invalid-input-response"),
        };

        return Task.FromResult(result);
    }
}
