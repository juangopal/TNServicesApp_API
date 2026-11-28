# TNServicesApp API

.NET 10, ADO.NET and stored procedures. The JWT lives in an HttpOnly cookie. Also uses SignalR, Brevo and Zoho WorkDrive. No NuGet packages beyond those in the csproj.

## Databases: one per domain, no common database

| Domain | Connection string | Database |
|---|---|---|
| education | `ConnectionStrings:Education` | `GradeManagementSystem` |

The login code is shared, but the data is not. The domain chosen at sign-in, which is the `domain` claim in the token afterwards, decides which database every call uses. The list of domains is in appsettings under `Domains` (code, name, enabled, connection string name). `DomainRegistry` validates it at start-up. An enabled domain without a connection string stops the app from starting.

Auth uses the procedures that already exist in each domain database:

| Procedure | Query types used | For |
|---|---|---|
| `TNS_006_SP_Staff_Register` | `sign-in` | read the staff row (`Staff_Profile`) by e-mail |
| `TNS_007_SP_UserSessionMonitoring` | `login`, `refresh`, `logout`, `is-session-active` | the session log (`UserSessions`) |

`TNS_007` reads PascalCase JSON keys, and its JSON paths are case-sensitive. `StaffAuthStore` therefore sends its inputs as dictionaries, which the serializer never renames.

The only token value stored in `UserSessions.Token` is its SHA-256 hash (64 hex characters). The raw token never reaches the database.

## Structure

```
TNServicesApp_API/
├── Program.cs                    composition root
├── Common/                       code shared by EVERY domain (each domain keeps its own DB)
│   ├── Auth/                     AuthController (login/session/refresh/logout), AuthService, StaffAuthStore (TNS_006/TNS_007), JwtTokenService, AuthCookies
│   ├── Security/                 SecurityServiceExtensions (JWT, CSRF, CORS, rate limits, headers), SessionValidator, LoginThrottle,
│   │                             GlobalExceptionHandler, SecurityHeadersMiddleware, CsrfValidationFilter, PermissionAccess / DomainAccess, AppClaims + Roles
│   ├── Data/                     DomainRegistry (domain → DB), SqlDataAccess (stored-procedure contract)
│   ├── Http/                     ApiResponse envelope, ErrorCodes, ApiControllerBase, Paging
│   ├── Realtime/                 NotificationHub (/hubs/notifications), RealtimeNotifier
│   ├── Mail/                     EmailQueue (in-memory, bounded), EmailDispatcherWorker, BrevoEmailSender, EmailTemplates
│   ├── Storage/                  ZohoWorkDriveProvider + ZohoTokenProvider (no endpoints yet)
│   ├── MasterData/               GET /api/public/domains
│   ├── Configuration/            typed options
│   └── Modules/                  AddCommonServices, IDomainModule, health check
├── Domains/Education/            EducationModule, Controllers, Models, Repositories
└── Database/                     SQL scripts the app team applied (see Database/README.md)
```

## Response envelope (every endpoint, success and error)
```json
{ "outStatus": "pass" | "fail",
  "outJSON": { "code": "OK" | "<ERROR_CODE>", "message": "...", "data": ..., "errors": { "field": ["..."] }, "traceId": "..." } }
```
Each code's HTTP status and message are defined in `Common/Http/ErrorCodes.cs`, which is mirrored in the front end's `shared/api/errors.ts`.

## Endpoints

| Method | Route | Auth | Notes |
|---|---|---|---|
| GET | `/health` | public | `Healthy` when every enabled domain DB is reachable |
| GET | `/api/public/domains` | public | from appsettings `Domains` |
| POST | `/api/auth/login` | public, 10/min/IP | body `{ username: e-mail, password, domain }` |
| GET | `/api/auth/session` | signed in | current session; no DB call beyond the session check; issues a CSRF token |
| POST | `/api/auth/refresh` | signed in, CSRF | re-reads the profile, then rotates the session and token |
| POST | `/api/auth/logout` | any | idempotent; always clears cookies |
| GET | `/api/education/dashboard/sslc-summary`, `hsc-summary` | education, all roles | |
| POST | `/api/education/dashboard/sslc`, `hsc` | education, SuperAdmin/Admin, CSRF | validated models |
| WS | `/hubs/notifications` | signed in | server → client: `sessionEnded`, `notification` |

Staff registration is not exposed yet. It will be built later, to the requirements.

## Security controls

- **Session:** JWT (HS256, key of 32+ bytes, zero clock skew) in the `auth_token` cookie, which is HttpOnly, Secure and SameSite=Strict.
  - The claims are `sub` (the staff e-mail), `domain`, `role`, `name` and `sid`.
  - Every request is also checked against the domain's `UserSessions` table through `is-session-active`. A positive answer is cached for up to 10 s; ends caused by this API apply instantly.
- **One active session per staff member.** `TNS_007` 'login' ends the person's other sessions, so the newest login wins. Those old browsers are told over the WebSocket (group `user:{domain}:{e-mail}`). A browser re-checks with the server before signing out, so a new sign-in in another tab of the same browser is never cut off.
- **Trigger `TR_Staff_Profile_SecurityChange`** (the only one). Deactivating a staff member, or changing their password, role or e-mail, ends their sessions immediately. This includes edits made directly in SSMS.
- **Inactive accounts:** `TNS_006` 'sign-in' returns `IsActive` (added 27-11-2026), and inactive accounts are refused after the password is proven. If that column ever goes missing, sign-in is refused with 503 `AUTH_ACCOUNT_STATUS_UNKNOWN`. This fail-safe means an inactive account can never get in.
- **CSRF:** an antiforgery token bound to the user must be sent as `X-XSRF-TOKEN` on every POST, PUT and DELETE. A global filter enforces this; `[IgnoreAntiforgeryToken]` is used only on login and logout.
- **Brute force:**
  - 5 wrong passwords lock that domain and e-mail for 15 minutes. This is kept in memory (`LoginThrottle`), because the tables have no lockout columns, so it resets when the API restarts.
  - On top of that there's a limit of 10 logins per minute per IP.
  - Unknown users and wrong passwords get the same response and similar timing.
- **Passwords:** ASP.NET Identity V3 hashes. A stored value that isn't a valid hash is never accepted.
- **Authorisation:**
  - `[Authorize]`.
  - `[DomainAccess("education")]`: the token's domain must match.
  - `[PermissionAccess(roles)]`.
  - Role ranks are defined in `AppClaims.cs` (`Roles`), because the domain databases have no Roles table.
- **Rate limits:** 300 requests per minute per user (or per IP when anonymous); login 10 per minute per IP.
- **Headers:**
  - CSP `default-src 'none'`, X-Frame-Options DENY, nosniff, no-referrer.
  - Permissions-Policy, COOP and CORP.
  - `Cache-Control: no-store`.
  - No `Server` header; HSTS outside Development.
- **Errors:** a global handler returns a generic message and a traceId. SQL error text is never logged or returned; only its error number is logged.
- **Input:** DataAnnotations on every model; a 1 MB body limit; parameterised SQL only.

## Configuration & secrets

Never put secrets in `appsettings*.json` or git. Development uses **User Secrets**:
```powershell
cd TNServicesApp_API\TNServicesApp_API
dotnet user-secrets init
dotnet user-secrets set "Jwt:Key" "<64+ random characters>"          # replaces the DEV_ONLY key
dotnet user-secrets set "Brevo:ApiKey" "xkeysib-..."
dotnet user-secrets set "Brevo:SenderEmail" "noreply@yourdomain"      # must be verified in Brevo
dotnet user-secrets set "ZohoWorkDrive:ClientId" "..."
dotnet user-secrets set "ZohoWorkDrive:ClientSecret" "..."
dotnet user-secrets set "ZohoWorkDrive:RefreshToken" "..."
dotnet user-secrets set "ZohoWorkDrive:ParentFolderId" "..."
```
In Production use environment variables (`Jwt__Key`, `Brevo__ApiKey`, `ConnectionStrings__Education`, …). The app refuses to start in Production with the `DEV_ONLY` JWT key.

**Email:** the queue is in memory, holds at most 1000 messages, and observes the Brevo free tier of about 300 mails a day. Mail still waiting when the API restarts is lost, because no outbox table exists. If "unauthorised IP" errors appear, allow the server's IP in Brevo → Security → Authorised IPs.

**Zoho:** uses the India data centre (`accounts.zoho.in`, `www.zohoapis.in`). Check the endpoint URLs against Zoho's current WorkDrive documentation when configuring it.

## Adding a domain (e.g. sports)

1. Create the domain's own database. It needs its `Staff_Profile`, its `UserSessions`, and `TNS_006` and `TNS_007` with the same query types and JSON shapes as Education.
2. Add its connection string, `ConnectionStrings:Sports`, and set `"Enabled": true` for `sports` under `Domains`.
3. Create `Domains/Sports/SportsModule.cs` (implementing `IDomainModule`) and its controllers with `[DomainAccess(DomainCodes.Sports)]`.
4. In `Program.cs`: `builder.Services.AddDomainModules(..., new EducationModule(), new SportsModule());`
5. Anything shared goes in `Common/`, never copied.

## Building without disturbing Visual Studio
```powershell
dotnet build TNServicesApp_API.csproj -o <scratch folder>
```
