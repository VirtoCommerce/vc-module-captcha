using System.Net;
using Microsoft.AspNetCore.Http;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Services;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Captcha.Data.Services;

public class ClientIpResolver : IClientIpResolver
{
    public string GetClientIp(HttpContext httpContext)
    {
        if (httpContext == null)
        {
            return null;
        }

        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated == true &&
            user.HasGlobalPermission(ModuleConstants.Security.Permissions.ForwardBuyerIp) &&
            IPAddress.TryParse(httpContext.Request.Headers[ModuleConstants.BuyerIpHeaderName].ToString().Trim(), out var buyerIp))
        {
            return buyerIp.ToString();
        }

        return httpContext.Connection.RemoteIpAddress?.ToString();
    }
}
