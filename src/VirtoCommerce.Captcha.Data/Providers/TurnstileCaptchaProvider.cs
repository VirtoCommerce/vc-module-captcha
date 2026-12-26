using System.Collections.Generic;
using System.Net.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;

namespace VirtoCommerce.Captcha.Data.Providers;

public class TurnstileCaptchaProvider(IHttpClientFactory httpClientFactory, IOptions<CaptchaOptions> options, ILogger<TurnstileCaptchaProvider> logger)
    : SiteverifyCaptchaProvider(httpClientFactory, options, logger)
{
    public override string Name => ModuleConstants.Providers.Turnstile;

    protected override string DefaultVerifyUrl => "https://challenges.cloudflare.com/turnstile/v0/siteverify";
}

public class ReCaptchaV3CaptchaProvider(IHttpClientFactory httpClientFactory, IOptions<CaptchaOptions> options, ILogger<ReCaptchaV3CaptchaProvider> logger)
    : SiteverifyCaptchaProvider(httpClientFactory, options, logger)
{
    public override string Name => ModuleConstants.Providers.ReCaptchaV3;

    public override bool HasScore => true;

    protected override string DefaultVerifyUrl => "https://www.google.com/recaptcha/api/siteverify";
}

public class HCaptchaCaptchaProvider(IHttpClientFactory httpClientFactory, IOptions<CaptchaOptions> options, ILogger<HCaptchaCaptchaProvider> logger)
    : SiteverifyCaptchaProvider(httpClientFactory, options, logger)
{
    public override string Name => ModuleConstants.Providers.HCaptcha;

    protected override string DefaultVerifyUrl => "https://api.hcaptcha.com/siteverify";

    // hCaptcha recommends sending the site key, so a token from another site is refused
    protected override void AddParameters(IDictionary<string, string> parameters, CaptchaVerificationRequest request)
    {
        if (!string.IsNullOrEmpty(request.SiteKey))
        {
            parameters["sitekey"] = request.SiteKey;
        }
    }
}
