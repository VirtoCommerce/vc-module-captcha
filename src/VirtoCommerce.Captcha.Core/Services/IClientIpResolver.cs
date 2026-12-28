using Microsoft.AspNetCore.Http;

namespace VirtoCommerce.Captcha.Core.Services;

public interface IClientIpResolver
{
    /// <summary>
    /// The buyer's address: X-Buyer-IP from a caller with the captcha:buyer-ip:forward permission, the connection address otherwise
    /// (after the platform's forwarded headers from trusted proxies).
    /// </summary>
    string GetClientIp(HttpContext httpContext);
}
