using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text;
using TNServicesApp_API.DataAccess;
using TNServicesApp_API.Extensions;
using TNServicesApp_API.Models;
using TNServicesApp_API.Repositories.IRepositories;

namespace TNServicesApp_API.Repositories
{
    public class LoginData
    {
        public string Name { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
    }

    public class SqlLoginResponse
    {
        public LoginData? Data { get; set; }
        public string? Message { get; set; }
    }

    public class UserExistsData { public bool UserExists { get; set; } }
    public class SqlUserExistsResponse
    {
        public UserExistsData? Data { get; set; }
        public string? Message { get; set; }
    }

    public class SessionActiveData { public bool IsActive { get; set; } }
    public class SqlSessionActiveResponse
    {
        public SessionActiveData? Data { get; set; }
        public string? Message { get; set; }
    }

    public class AuthRepository : IAuthRepository
    {
        private const int MaxUserAgentLength = 512;

        private readonly IDataAccess _dataAccess;
        private readonly IConfiguration _config;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IPasswordHasher<object> _passwordHasher;

        public AuthRepository(
            IDataAccess dataAccess,
            IConfiguration config,
            IHttpContextAccessor httpContextAccessor,
            IPasswordHasher<object> passwordHasher)
        {
            _dataAccess = dataAccess;
            _config = config;
            _httpContextAccessor = httpContextAccessor;
            _passwordHasher = passwordHasher;
        }

        /* ============================================================
           DOMAIN → DB NAME
           ============================================================ */

        private string GetDbNameFromPath()
        {
            var dbName = PathDomainHelper.ResolveFromPath(
                _httpContextAccessor.HttpContext?.Request.Path.Value);
            if (string.IsNullOrWhiteSpace(dbName))
                throw new InvalidOperationException("Invalid domain.");
            return dbName;
        }

        private string? ResolveDbName(string? logicalDomainKey)
        {
            var fromClaim = PathDomainHelper.ResolveFromDomainKey(logicalDomainKey);
            if (!string.IsNullOrWhiteSpace(fromClaim))
                return fromClaim;

            return PathDomainHelper.ResolveFromPath(
                _httpContextAccessor.HttpContext?.Request.Path.Value);
        }

        /* ============================================================
           REQUEST METADATA
           ============================================================ */

        private string? GetUserAgentOrNull()
        {
            var raw = _httpContextAccessor.HttpContext?.Request.Headers["User-Agent"]
                .ToString();

            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();
            if (raw.Equals("unknown", StringComparison.OrdinalIgnoreCase)) return null;

            return raw.Length <= MaxUserAgentLength
                ? raw
                : raw.Substring(0, MaxUserAgentLength);
        }

        private string? GetClientIpOrNull()
        {
            var ctx = _httpContextAccessor.HttpContext;
            if (ctx == null) return null;

            IPAddress? address = null;

            var forwarded = ctx.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(forwarded))
            {
                var first = forwarded.Split(',', 2)[0].Trim();
                if (IPAddress.TryParse(first, out var parsedFwd))
                    address = parsedFwd;
            }

            address ??= ctx.Connection.RemoteIpAddress;
            if (address == null) return null;

            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();

            return address.ToString();
        }

        /* ============================================================
           LOGIN
           ============================================================ */
        public async Task<DataAccessResponse<object>> LoginAuthenticationRepo(
            LoginRequest request, CancellationToken cancellationToken = default)
        {
            var dbName = GetDbNameFromPath();
            var logicalDomain = LogicalDomain.FromPath(
                _httpContextAccessor.HttpContext?.Request.Path.Value);

            if (string.IsNullOrEmpty(logicalDomain))
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse { Message = "Invalid domain in URL." }
                };
            }

            var result = await _dataAccess.ExecuteStoredProcedureAsync<SqlLoginResponse>(
                "TNS_006_SP_Staff_Register",
                new QueryInputRequest
                {
                    QueryJSON = new { username = request.username },
                    QueryType = "sign-in"
                },
                cancellationToken, dbName);

            if (result.OutStatus != "pass" || result.OutJSON?.Data == null)
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse
                    {
                        Message = result.OutJSON?.Message ?? "Invalid credentials"
                    }
                };
            }

            var user = result.OutJSON.Data;

            var verify = _passwordHasher.VerifyHashedPassword(null, user.Password, request.password);
            if (verify == PasswordVerificationResult.Failed)
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse { Message = "Invalid credentials" }
                };
            }

            var sessionId = Guid.NewGuid();
            var (token, expiresAt) = CreateJwt(
                username: user.Name,
                email: user.Email,
                role: user.Role,
                logicalDomain: logicalDomain,
                sessionId: sessionId);

            var userAgent = GetUserAgentOrNull();
            var ipAddress = GetClientIpOrNull();

            var sessionResult = await _dataAccess.ExecuteStoredProcedureAsync<MessageResponse>(
                "TNS_007_SP_UserSessionMonitoring",
                new QueryInputRequest
                {
                    QueryJSON = new
                    {
                        SessionId = sessionId,
                        UserId = user.Email,
                        Token = token,
                        ExpiresAt = expiresAt,
                        UserAgent = userAgent,
                        IpAddress = ipAddress,
                        Domain = logicalDomain
                    },
                    QueryType = "login"
                },
                cancellationToken, dbName);

            if (sessionResult.OutStatus != "pass")
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse
                    {
                        Message = sessionResult.OutJSON?.Message ?? "Could not create session."
                    }
                };
            }

            SetAuthCookie(token, expiresAt);

            return new DataAccessResponse<object>
            {
                OutStatus = "pass",
                OutJSON = new
                {
                    message = "Logged in successfully",
                    data = new
                    {
                        username = user.Name,
                        role = user.Role,
                        domain = logicalDomain,
                        expiresAt = expiresAt.ToString("o")
                    }
                }
            };
        }

        /* ============================================================
           REGISTER
           ============================================================ */
        public async Task<DataAccessResponse<object>> SchoolStaffRegisterRepo(
            StaffRegister inputJson, CancellationToken cancellationToken = default)
        {
            var dbName = GetDbNameFromPath();

            var existing = await _dataAccess.ExecuteStoredProcedureAsync<SqlUserExistsResponse>(
                "TNS_006_SP_Staff_Register",
                new QueryInputRequest
                {
                    QueryJSON = new { inputJson.name },
                    QueryType = "user-exist"
                },
                cancellationToken, dbName);

            if (existing.OutStatus == "pass" && existing.OutJSON?.Data?.UserExists == true)
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse
                    {
                        Message = existing.OutJSON.Message ?? "User already exists."
                    }
                };
            }

            inputJson.password = _passwordHasher.HashPassword(null, inputJson.password);

            var insertResult = await _dataAccess.ExecuteStoredProcedureAsync<MessageResponse>(
                "TNS_006_SP_Staff_Register",
                new QueryInputRequest { QueryJSON = inputJson, QueryType = "new-user" },
                cancellationToken, dbName);

            return new DataAccessResponse<object>
            {
                OutStatus = insertResult.OutStatus ?? "fail",
                OutJSON = insertResult.OutJSON ?? new MessageResponse { Message = "Registration failed." }
            };
        }

        /* ============================================================
           REFRESH — sends UA + IP so the SP can persist on new row.
           ============================================================ */
        public async Task<DataAccessResponse<object>> RefreshSessionRepo()
        {
            var context = _httpContextAccessor.HttpContext;

            var username = context?.User?.FindFirst(ClaimTypes.Name)?.Value
                             ?? context?.User?.Identity?.Name;
            var email = context?.User?.FindFirst(ClaimTypes.Email)?.Value ?? username;
            var displayName = context?.User?.FindFirst("displayName")?.Value ?? username;
            var role = context?.User?.FindFirst(ClaimTypes.Role)?.Value;
            var logicalDomain = context?.User?.FindFirst("domain")?.Value;
            var oldSidStr = context?.User?.FindFirst("sid")?.Value;
            var currentToken = context?.Request.Cookies["auth_token"];

            if (string.IsNullOrEmpty(username)
                || string.IsNullOrEmpty(email)
                || string.IsNullOrEmpty(role)
                || string.IsNullOrEmpty(logicalDomain)
                || string.IsNullOrEmpty(oldSidStr)
                || !Guid.TryParse(oldSidStr, out var oldSessionId)
                || string.IsNullOrEmpty(currentToken))
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse { Message = "Unauthorized" }
                };
            }

            var dbName = ResolveDbName(logicalDomain);
            if (string.IsNullOrWhiteSpace(dbName))
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse { Message = "Unknown domain." }
                };
            }

            var userAgent = GetUserAgentOrNull();
            var ipAddress = GetClientIpOrNull();

            var newSessionId = Guid.NewGuid();
            var (newToken, newExpiresAt) = CreateJwt(
                username: username,
                email: email,
                role: role,
                logicalDomain: logicalDomain,
                sessionId: newSessionId);

            var refreshResult = await _dataAccess.ExecuteStoredProcedureAsync<MessageResponse>(
                "TNS_007_SP_UserSessionMonitoring",
                new QueryInputRequest
                {
                    QueryJSON = new
                    {
                        SessionId = oldSessionId,
                        NewSessionId = newSessionId,
                        CurrentToken = currentToken,
                        Token = newToken,
                        ExpiresAt = newExpiresAt,
                        UserId = email,        // ← same key as login branch
                        UserAgent = userAgent,
                        IpAddress = ipAddress,
                        Domain = logicalDomain
                    },
                    QueryType = "refresh"
                },
                CancellationToken.None, dbName);

            if (refreshResult.OutStatus != "pass")
            {
                return new DataAccessResponse<object>
                {
                    OutStatus = "fail",
                    OutJSON = new MessageResponse
                    {
                        Message = refreshResult.OutJSON?.Message ?? "Refresh failed."
                    }
                };
            }

            SetAuthCookie(newToken, newExpiresAt);

            return new DataAccessResponse<object>
            {
                OutStatus = "pass",
                OutJSON = new
                {
                    message = "Session extended",
                    data = new
                    {
                        email,
                        username = displayName,
                        role,
                        domain = logicalDomain,
                        expiresAt = newExpiresAt.ToString("o")
                    }
                }
            };
        }

        /* ============================================================
           LOGOUT — sends UA + IP; SP must persist them.
           ============================================================ */
        public async Task<DataAccessResponse<object>> LogoutRepo()
        {
            var context = _httpContextAccessor.HttpContext;
            var sidStr = context?.User?.FindFirst("sid")?.Value;
            var logicalDomain = context?.User?.FindFirst("domain")?.Value;
            var token = context?.Request.Cookies["auth_token"];

            // Anonymous path: decode the raw cookie to still revoke the row.
            if ((string.IsNullOrEmpty(sidStr) || string.IsNullOrEmpty(logicalDomain))
                && !string.IsNullOrEmpty(token))
            {
                try
                {
                    var handler = new JwtSecurityTokenHandler();
                    var jwt = handler.ReadJwtToken(token);
                    sidStr ??= jwt.Claims.FirstOrDefault(c => c.Type == "sid")?.Value;
                    logicalDomain ??= jwt.Claims.FirstOrDefault(c => c.Type == "domain")?.Value;
                }
                catch { /* malformed token — ignore */ }
            }

            var dbName = ResolveDbName(logicalDomain);

            // Capture logout-time UA/IP — persisted to the same row so
            // the audit trail shows who logged out from where.
            var userAgent = GetUserAgentOrNull();
            var ipAddress = GetClientIpOrNull();

            if (!string.IsNullOrEmpty(sidStr)
                && Guid.TryParse(sidStr, out var sessionId)
                && !string.IsNullOrEmpty(token)
                && !string.IsNullOrWhiteSpace(dbName))
            {
                try
                {
                    await _dataAccess.ExecuteStoredProcedureAsync<MessageResponse>(
                        "TNS_007_SP_UserSessionMonitoring",
                        new QueryInputRequest
                        {
                            QueryJSON = new
                            {
                                SessionId = sessionId,
                                Token = token,
                                UserAgent = userAgent,
                                IpAddress = ipAddress,
                                Domain = logicalDomain
                            },
                            QueryType = "logout"
                        },
                        CancellationToken.None, dbName!);
                }
                catch { /* best-effort revoke */ }
            }

            context?.Response.Cookies.Delete("auth_token", new CookieOptions
            {
                Path = "/",
                Secure = true,
                SameSite = SameSiteMode.Lax,
            });

            context?.Response.Cookies.Delete("XSRF-TOKEN", new CookieOptions
            {
                Path = "/",
                Secure = true,
                SameSite = SameSiteMode.Strict,
            });

            return new DataAccessResponse<object>
            {
                OutStatus = "pass",
                OutJSON = new MessageResponse { Message = "Logged out successfully." }
            };
        }

        /* ============================================================
           SESSION ACTIVE
           ============================================================ */
        public async Task<bool> IsSessionActiveRepo(Guid sessionId)
        {
            try
            {
                var logicalDomain = _httpContextAccessor.HttpContext?.User?
                    .FindFirst("domain")?.Value;

                var dbName = ResolveDbName(logicalDomain);
                if (string.IsNullOrWhiteSpace(dbName)) return false;

                var result = await _dataAccess.ExecuteStoredProcedureAsync<SqlSessionActiveResponse>(
                    "TNS_007_SP_UserSessionMonitoring",
                    new QueryInputRequest
                    {
                        QueryJSON = new { SessionId = sessionId },
                        QueryType = "is-session-active"
                    },
                    CancellationToken.None, dbName);

                return result.OutStatus == "pass" && result.OutJSON?.Data?.IsActive == true;
            }
            catch
            {
                return false;
            }
        }

        /* ============================================================
           JWT
           ============================================================ */
        private (string token, DateTime expiresAt) CreateJwt(
            string username, string email, string role, string logicalDomain, Guid sessionId)
        {
            var key = Encoding.ASCII.GetBytes(_config["Jwt:Key"]!);
            var expiryMinutes = _config.GetValue<double>("Jwt:ExpiryMinutes", 60);
            var expiresAt = DateTime.UtcNow.AddMinutes(expiryMinutes);

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name,  username),
                new Claim(ClaimTypes.Email, email ?? string.Empty),
                new Claim(ClaimTypes.Role,  role),
                new Claim("domain", logicalDomain),
                new Claim("sid",    sessionId.ToString())
            };

            var descriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Expires = expiresAt,
                Issuer = _config["Jwt:Issuer"],
                Audience = _config["Jwt:Audience"],
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
            };

            var handler = new JwtSecurityTokenHandler();
            var token = handler.CreateToken(descriptor);
            return (handler.WriteToken(token), expiresAt);
        }

        private void SetAuthCookie(string token, DateTime expiresAt)
        {
            _httpContextAccessor.HttpContext?.Response.Cookies.Append("auth_token", token,
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Lax,
                    Expires = expiresAt,
                    Path = "/"
                });
        }
    }
}