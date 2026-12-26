namespace VirtoCommerce.Captcha.Core.Models;

public class CaptchaVerificationRequest
{
    public string Token { get; set; }

    public string SecretKey { get; set; }

    public string SiteKey { get; set; }

    public string RemoteIp { get; set; }
}
