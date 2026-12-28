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

    public override bool IsActionRequired => true;

    protected override string DefaultVerifyUrl => "https://challenges.cloudflare.com/turnstile/v0/siteverify";
}
