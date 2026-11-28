using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;

namespace TNServicesApp_API.Common.MasterData;

[Route("api")]
public sealed class MasterDataController(IDomainRegistry domains) : ApiControllerBase
{
    /// <summary>Public: services shown on the landing page (from appsettings "Domains"; enabled flag decides "coming soon").</summary>
    [HttpGet("public/domains")]
    [AllowAnonymous]
    public IActionResult Domains()
    {
        Response.Headers.CacheControl = "public, max-age=300";
        return Success(domains.Public);
    }
}
