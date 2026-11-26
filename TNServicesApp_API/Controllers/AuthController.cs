using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TNServicesApp_API.Models;
using TNServicesApp_API.Repositories.IRepositories;

namespace TNServicesApp_API.Controllers
{
    // ───────────────────────────────────────────────────────────────
    // Domain-SCOPED endpoints: login + register.
    // FE knows the domain from its own URL (/login/education, etc.)
    // and sends it as the {domain} route segment.
    // ───────────────────────────────────────────────────────────────
    [Route("api/{domain}/auth")]
    [ApiController]
    public class AuthController : Controller
    {
        private readonly IAuthRepository _authRepository;
        private readonly IAntiforgery _antiforgery;

        public AuthController(IAuthRepository authRepository, IAntiforgery antiforgery)
        {
            _authRepository = authRepository;
            _antiforgery = antiforgery;
        }

        [HttpPost("register")]
        [AllowAnonymous]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> SchoolStaffRegister(
            [FromRoute] string domain,
            [FromBody] StaffRegister request,
            CancellationToken cancellationToken)
        {
            // NOTE: `domain` from the route is what PathDomainHelper reads
            // internally to pick the DB. We don't pass it explicitly — the
            // repository uses GetDbDomainFromPath() as designed.
            var result = await _authRepository.SchoolStaffRegisterRepo(request, cancellationToken);
            return result.OutStatus != "pass" ? BadRequest(result) : Ok(result);
        }

        [HttpPost("login")]
        [AllowAnonymous]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(
            [FromRoute] string domain,
            [FromBody] LoginRequest request,
            CancellationToken cancellationToken)
        {
            var result = await _authRepository.LoginAuthenticationRepo(request, cancellationToken);

            if (result.OutStatus != "pass")
                return Unauthorized(result);

            _antiforgery.GetAndStoreTokens(HttpContext);
            return Ok(result);
        }
    }

    // ───────────────────────────────────────────────────────────────
    // Domain-AGNOSTIC endpoints: refresh + logout.
    // The JWT (cookie) is the source of truth for which logical domain
    // the user belongs to, and GetDbDomainFromPath() inside the repo
    // falls back to whatever the path resolver returns — if it can't
    // resolve (e.g. /api/auth/refresh with no domain segment), the repo
    // skips the DB call rather than 404-ing.
    // ───────────────────────────────────────────────────────────────
    [Route("api/auth")]
    [ApiController]
    public class AuthSessionController : Controller
    {
        private readonly IAuthRepository _authRepository;
        private readonly IAntiforgery _antiforgery;

        public AuthSessionController(IAuthRepository authRepository, IAntiforgery antiforgery)
        {
            _authRepository = authRepository;
            _antiforgery = antiforgery;
        }

        [HttpPost("refresh")]
        [Authorize]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
        {
            var result = await _authRepository.RefreshSessionRepo();

            if (result.OutStatus != "pass")
                return Unauthorized(result);

            _antiforgery.GetAndStoreTokens(HttpContext);
            return Ok(result);
        }

        [HttpPost("logout")]
        [AllowAnonymous]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Logout()
        {
            var result = await _authRepository.LogoutRepo();
            return result.OutStatus != "pass" ? BadRequest(result) : Ok(result);
        }
    }
}