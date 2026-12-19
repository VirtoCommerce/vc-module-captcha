using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Permissions = VirtoCommerce.Captcha.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.Captcha.Web.Controllers.Api;

[Authorize]
[Route("api/captcha")]
public class CaptchaController : Controller
{
    // GET: api/captcha
    /// <summary>
    /// Get message
    /// </summary>
    /// <remarks>Return "Hello world!" message</remarks>
    [HttpGet]
    [Route("")]
    [Authorize(Permissions.Read)]
    public ActionResult<string> Get()
    {
        return Ok(new { result = "Hello world!" });
    }
}
