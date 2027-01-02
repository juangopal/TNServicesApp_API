using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TNServicesApp_API.Common.Configuration;
using TNServicesApp_API.Common.Security;

namespace TNServicesApp_API.Common.Auth;

public sealed record IssuedToken(string Token, DateTime ExpiresAtUtc, ClaimsPrincipal Principal);

public sealed record TokenSubject(string UserId, string Email, string Name, string Role, string Domain);

public interface IJwtTokenService
{
    IssuedToken Issue(TokenSubject subject, Guid sessionId, string tabKeyHash, int? sessionMinutes);   // [20-12-2026] + tabKeyHash (TabKey)
                                                                                                    // [02-01-2027] + sessionMinutes (change 068)
    TokenValidationParameters ValidationParameters { get; }
    /// <summary>Validates signature/issuer/audience but NOT lifetime (used by logout).</summary>
    Task<ClaimsPrincipal?> ReadIgnoringLifetimeAsync(string token);
}

public sealed class JwtTokenService : IJwtTokenService
{
    public const string AuthenticationType = "Jwt";
    /// <summary>[02-01-2027] change 068: the range of dbo.Settings SessionMinutes (TNS_SP_Lists setting-save keeps the same).</summary>
    public const int MinSessionMinutes = 5, MaxSessionMinutes = 480;

    private readonly JwtOptions _options;
    private readonly SigningCredentials _credentials;
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    public TokenValidationParameters ValidationParameters { get; }

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.Key));
        _credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        ValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = _options.Issuer,
            ValidateAudience = true,
            ValidAudience = _options.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.Zero,
            NameClaimType = AppClaims.Name,
            RoleClaimType = AppClaims.Role,
            AuthenticationType = AuthenticationType
        };
    }

    public IssuedToken Issue(TokenSubject s, Guid sessionId, string tabKeyHash, int? sessionMinutes)
    {
        var now = DateTime.UtcNow;
        // [02-01-2027] change 068 (owner: "configure the session expiry minutes through settings page(dev only)"): the minutes the Developer
        // set (dbo.Settings SessionMinutes, read with the account). Jwt:ExpiryMinutes when there are none (another domain, no row),
        // or they are out of range or not above the warning (the Stay signed in question would show at once).
        double minutes = sessionMinutes is >= MinSessionMinutes and <= MaxSessionMinutes && sessionMinutes > _options.WarningBeforeExpiryMinutes
            ? sessionMinutes.Value : _options.ExpiryMinutes;
        // Whole seconds: identical value in JWT, cookie, DB (DATETIME2(0)) and UI
        var expires = new DateTime(now.AddMinutes(minutes).Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);

        var claims = new List<Claim>
        {
            new(AppClaims.UserId, s.UserId, ClaimValueTypes.String, _options.Issuer),
            new(AppClaims.Email, s.Email, ClaimValueTypes.String, _options.Issuer),
            new(AppClaims.Name, s.Name, ClaimValueTypes.String, _options.Issuer),
            new(AppClaims.Role, s.Role, ClaimValueTypes.String, _options.Issuer),
            new(AppClaims.Domain, s.Domain, ClaimValueTypes.String, _options.Issuer),
            new(AppClaims.SessionId, sessionId.ToString(), ClaimValueTypes.String, _options.Issuer),
            new(TabKey.Claim, tabKeyHash, ClaimValueTypes.String, _options.Issuer),   // [20-12-2026] the tab that signed in (TabKey)
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"), ClaimValueTypes.String, _options.Issuer)
        };

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = _credentials
        });

        // Principal identical to what JwtBearer will build on the next request —
        // lets antiforgery tokens be issued in the same response as login.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, AuthenticationType, AppClaims.Name, AppClaims.Role));
        return new IssuedToken(token, expires, principal);
    }

    public async Task<ClaimsPrincipal?> ReadIgnoringLifetimeAsync(string token)
    {
        var p = ValidationParameters.Clone();
        p.ValidateLifetime = false;
        var result = await _handler.ValidateTokenAsync(token, p);
        return result.IsValid ? new ClaimsPrincipal(result.ClaimsIdentity) : null;
    }
}
