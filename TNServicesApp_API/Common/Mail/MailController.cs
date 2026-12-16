using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Mail;

/// <summary>[16-12-2026] Mail connection status. Live server: administrators only. Development: every signed-in user, to make testing easy.</summary>
[Route("api/mail")]
[Authorize]
public sealed class MailController(MailMonitor monitor, IWebHostEnvironment env) : ApiControllerBase
{
    [HttpGet("status")]
    public IActionResult Status() =>
        env.IsDevelopment() || Roles.Administrators.Contains(User.GetRole(), StringComparer.OrdinalIgnoreCase)
            ? Success(monitor.Current())
            : Failure(ErrorCodes.Forbidden);
}
