using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.IdentityModel.Tokens;
using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using TNServicesApp_API.DataAccess;
using TNServicesApp_API.Models;
using TNServicesApp_API.Repositories;
using TNServicesApp_API.Repositories.IRepositories;
using static System.Runtime.InteropServices.JavaScript.JSType;

namespace TNServicesApp_API.Controllers
{
    //One additional safety note: since the repo reads Request.Path directly, add a route constraint to the controller to reject unknown domains early
    //[Route("api/[controller]")]
    //[Route("api/{domain:regex(^(education|social|sports)$)}/auth")]
    [Route("api/education/auth")]
    [ApiController]
    public class AuthController : Controller
    {
        private readonly IAuthRepository _authRepository;
        private readonly IConfiguration _config;
        private readonly IAntiforgery _antiforgery;
        private readonly IDataAccess _dataAccess;
        private readonly PasswordHasher<object> _passwordHasher = new();


        public AuthController(
            IAuthRepository authRepository,
            IConfiguration config,
            IAntiforgery antiforgery,
            IDataAccess dataAccess)
        {
            _authRepository = authRepository;
            _config = config;
            _antiforgery = antiforgery;
            _dataAccess = dataAccess;
        }

        // ───────── Register ─────────
        [HttpPost("register")]
        [AllowAnonymous]
        [EnableRateLimiting("login")]   // reuse the strict 5/min limiter
        public async Task<IActionResult> SchoolStaffRegister([FromBody] StaffRegister request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.email) ||
                string.IsNullOrWhiteSpace(request.password) ||
                string.IsNullOrWhiteSpace(request.name))
            {
                return BadRequest(new
                {
                    message = "Name, email and password are required."
                });
            }

            if (request.password.Length < 8)
            {
                return BadRequest(new
                {
                    message = "Password must be at least 8 characters."
                });
            }

            var response = await _authRepository.SchoolStaffRegisterRepo(
                request,
                cancellationToken);

            if (response.OutStatus != "pass")
            {
                return BadRequest(response);
            }

            return Ok(response);
        }

        // ───────── Login ─────────
        //[HttpPost("login")]
        //[AllowAnonymous]
        //[EnableRateLimiting("login")]
        //public async Task<IActionResult> Login([FromBody] LoginRequest request)
        //{
        //    var parameters = new QueryInputRequest
        //    {
        //        QueryJSON = new { Username = request.Username },
        //        QueryType = "new-user"
        //    };
        //    // 1. Fetch the user record
        //    var user = await _dataAccess.ExecuteStoredProcedureAsync(
        //        "TNS_006_SP_Staff_Register",
        //        parameters);

        //    if (user == null)
        //    {
        //        // Do NOT reveal whether the username exists
        //        return Unauthorized(new { message = "Invalid credentials" });
        //    }

        //    // 2. Verify the password against the stored hash
        //    var verifyResult = _passwordHasher.VerifyHashedPassword(
        //        null, user.PasswordHash, request.Password);

        //    if (verifyResult == PasswordVerificationResult.Failed)
        //    {
        //        return Unauthorized(new { message = "Invalid credentials" });
        //    }

        //    // 3. Build JWT with role claim
        //    var (tokenString, expiresAt) = CreateJwt(user.Username, user.Role);
        //    SetAuthCookies(tokenString, expiresAt);
        //    EnsureCsrfCookie();

        //    return Ok(new
        //    {
        //        message = "Logged in successfully",
        //        username = user.Username,
        //        role = user.Role,
        //        expiresAt = expiresAt.ToString("o")
        //    });
        //}

        // ───────── Me ─────────
        [HttpGet("me")]
        [Authorize]
        public IActionResult Me()
        {
            var expClaim = User.FindFirst("exp")?.Value;
            DateTime expiresAt;
            if (expClaim != null && long.TryParse(expClaim, out var unix))
                expiresAt = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
            else
                expiresAt = DateTime.UtcNow.AddMinutes(
                    _config.GetValue<int>("Jwt:ExpiryMinutes", 60));

            var role = User.FindFirst(ClaimTypes.Role)?.Value
                    ?? User.FindFirst("role")?.Value;

            return Ok(new
            {
                username = User.Identity?.Name,
                role,
                expiresAt = expiresAt.ToString("o")
            });
        }

        // ───────── Refresh ─────────
        [HttpPost("refresh")]
        [Authorize]
        [EnableRateLimiting("login")]
        public IActionResult Refresh()
        {
            var username = User.Identity?.Name;
            var role = User.FindFirst(ClaimTypes.Role)?.Value
                    ?? User.FindFirst("role")?.Value;

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(role))
                return Unauthorized(new { message = "Not authenticated" });

            var (tokenString, expiresAt) = CreateJwt(username, role);
            SetAuthCookies(tokenString, expiresAt);
            EnsureCsrfCookie();

            return Ok(new
            {
                message = "Session extended",
                username,
                role,
                expiresAt = expiresAt.ToString("o")
            });
        }

        // ───────── Logout ─────────
        [HttpPost("logout")]
        [Authorize]
        public IActionResult Logout()
        {
            Response.Cookies.Delete("auth_token", new CookieOptions { Path = "/" });
            Response.Cookies.Delete("XSRF-TOKEN", new CookieOptions { Path = "/" });
            return Ok(new { message = "Logged out" });
        }

        // ───────── Helpers ─────────
        private (string token, DateTime expiresAt) CreateJwt(string username, string role)
        {
            var key = Encoding.ASCII.GetBytes(_config["Jwt:Key"]!);
            var expiryMinutes = _config.GetValue<int>("Jwt:ExpiryMinutes", 60);
            var expiresAt = DateTime.UtcNow.AddMinutes(expiryMinutes);

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, username),
                new Claim(ClaimTypes.Role, role),
            };

            var descriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Expires = expiresAt,
                Issuer = _config["Jwt:Issuer"],
                Audience = _config["Jwt:Audience"],
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(key),
                    SecurityAlgorithms.HmacSha256Signature)
            };

            var handler = new JwtSecurityTokenHandler();
            var token = handler.CreateToken(descriptor);
            return (handler.WriteToken(token), expiresAt);
        }

        private void SetAuthCookies(string token, DateTime expiresAt)
        {
            Response.Cookies.Append("auth_token", token, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Expires = expiresAt,
                Path = "/"
            });
        }

        private void EnsureCsrfCookie()
        {
            _antiforgery.GetAndStoreTokens(HttpContext);
        }
    }

    // ───────── DTOs ─────────
    public class LoginRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class RegisterRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string? Email { get; set; }
        public string? Role { get; set; }   // optional — defaults to "staff"
    }

    public class UserRecord
    {
        public string Username { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
    }
}