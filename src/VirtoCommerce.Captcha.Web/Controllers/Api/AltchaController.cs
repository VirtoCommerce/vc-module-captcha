using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Data.Providers;

namespace VirtoCommerce.Captcha.Web.Controllers.Api;

[Route("api/captcha/altcha")]
public class AltchaController(AltchaCaptchaProvider provider, IOptions<CaptchaOptions> options) : Controller
{
    private const int MaxOperationLength = 32;

    /// <summary>
    /// Issues a task for the ALTCHA widget. Anonymous: the widget asks for it before the sign-in, registration or password reset.
    /// </summary>
    /// <param name="operation">The action from the captcha refusal; the solved task is accepted for this operation only.</param>
    /// <param name="siteKey">The site key from the captcha refusal.</param>
    [HttpGet("challenge")]
    [AllowAnonymous]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult GetChallenge([FromQuery] string operation, [FromQuery] string siteKey = null)
    {
        if (string.IsNullOrEmpty(operation) || operation.Length > MaxOperationLength || !operation.All(x => char.IsAsciiLetterOrDigit(x) || x == '_'))
        {
            return BadRequest();
        }

        var task = options.Value.Enabled ? provider.CreateTask(siteKey, operation) : null;

        // Written by the ALTCHA serializer: the signature covers the parameters exactly as they are sent
        return task == null ? NotFound() : Content(task, "application/json");
    }
}
