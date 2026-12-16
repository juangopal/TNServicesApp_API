using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Realtime;

/// <summary>[16-12-2026] Lets administrators see who is connected, in their own service only (taken from the token, never from the request).</summary>
[Route("api/realtime")]
[Authorize]
[PermissionAccess(Roles.SuperAdmin, Roles.Admin)]
public sealed class RealtimeController(LiveConnections live) : ApiControllerBase
{
    [HttpGet("online")]
    public IActionResult Online() => Success(live.Online(User.GetDomain()!));
}
