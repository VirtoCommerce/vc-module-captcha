using System.Net.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;

namespace VirtoCommerce.Captcha.Data.Providers;

public class ReCaptchaV3CaptchaProvider(IHttpClientFactory httpClientFactory, IOptions<CaptchaOptions> options, ILogger<ReCaptchaV3CaptchaProvider> logger)
    : SiteverifyCaptchaProvider(httpClientFactory, options, logger)
{
    public override string Name => ModuleConstants.Providers.ReCaptchaV3;

    public override bool HasScore => true;

    public override bool IsActionRequired => true;

    protected override string DefaultVerifyUrl => "https://www.google.com/recaptcha/api/siteverify";
}
