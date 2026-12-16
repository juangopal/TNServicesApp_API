# TNServicesApp API

.NET 10, ADO.NET and stored procedures. The JWT lives in an HttpOnly cookie. Also uses SignalR, Brevo and Zoho Catalyst Stratus. No NuGet packages beyond those in the csproj.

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
│   ├── Realtime/                 NotificationHub (/hubs/notifications), RealtimeNotifier, LiveConnections (who is online), RealtimeController
│   ├── Mail/                     EmailQueue (in-memory, bounded), EmailDispatcherWorker, BrevoEmailSender, EmailTemplates, MailMonitor + MailController (status)
│   ├── Storage/                  FilesController, StratusStorage (IFileStorage), FileRules, StoredFile (id), StorageUsage (free limits), StorageMonitor (status), ZohoTokenProvider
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
Each code's HTTP status and message are defined in `Common/Http/ErrorCodes.cs`, and the codes the app reacts to are repeated in the front end's `shared/api/errors.ts`.

**Message rule (16-12-2026):** the app shows messages exactly as written here, so use plain words, say what happened and what to do next, and never use computer terms. Field messages stand next to the field in the model (`[Required(ErrorMessage = "Enter the school.")]`). Technical details go to the log only.

## Endpoints

| Method | Route | Auth | Notes |
|---|---|---|---|
| GET | `/health` | public | `Healthy` (200) when every enabled domain DB answers `SELECT 1` within 3 s, else 503. Callers share one database check per second, so it can't be used to overload the database (16-12-2026). The front end signs users out when it fails, so the proxy/host must expose it. Before enabling a second domain, make this check per domain, or one domain's outage can sign out another's users |
| GET | `/api/public/domains` | public | from appsettings `Domains` |
| POST | `/api/auth/login` | public, 10/min per address | body `{ username: e-mail, password, domain }` |
| GET | `/api/auth/session` | signed in | current session; no DB call beyond the session check; issues a CSRF token |
| POST | `/api/auth/refresh` | signed in, CSRF | re-reads the profile, then rotates the session and token |
| POST | `/api/auth/logout` | any | idempotent; clears cookies. 503 with the cookie kept when the DB is unreachable, so the app can retry (16-12-2026) |
| GET | `/api/education/dashboard/sslc-summary`, `hsc-summary` | education, all roles | |
| POST | `/api/education/dashboard/sslc`, `hsc` | education, SuperAdmin/Admin, CSRF | validated models |
| WS | `/hubs/notifications` | signed in, allowed origins only | server → client: `connected` (who the server says you are), `sessionEnded`, `notification` |
| GET | `/api/realtime/online` | SuperAdmin/Admin | people connected now in the caller's own domain: `{ total, people: [{ name, email, role, tabs, since }] }`, newest 100 (16-12-2026) |
| GET | `/api/mail/status` | SuperAdmin/Admin (Development: every signed-in user) | mail connection and result of the last mail: `{ state, problem, sender, testInbox, last }` (16-12-2026) |
| GET | `/api/files` | signed in | the caller's own files, newest first: `[{ id, name, size, uploadedAt }]` (16-12-2026) |
| POST | `/api/files` | signed in, CSRF, 20/min | multipart field `file`; PDF, JPG, PNG, DOCX, XLSX up to 10 MB. 413 `FILE_TOO_LARGE`, 415 `FILE_TYPE_NOT_ALLOWED`, 409 `STORAGE_LIMIT_REACHED` |
| GET | `/api/files/{id}/check` | signed in | is it there and may it be downloaded now? Uses no download |
| GET | `/api/files/{id}` | signed in | for `<img src>`: a picture is shown, anything else is offered as "save file" |
| GET | `/api/files/{id}?download=true` | signed in | for links: always "save file" |
| DELETE | `/api/files/{id}` | signed in, CSRF | |
| GET | `/api/files/status` | SuperAdmin/Admin (Development: every signed-in user) | storage connection and last action: `{ state, problem, last }`. Amounts used are only in the API log (16-12-2026) |

Staff registration is not exposed yet. It will be built later, to the requirements.

## Security controls

- **Session:** JWT (HS256, key of 32+ bytes, zero clock skew) in the `auth_token` cookie, which is HttpOnly, Secure and SameSite=Strict.
  - The claims are `sub` (the staff e-mail), `domain`, `role`, `name` and `sid`.
  - Every request is also checked against the domain's `UserSessions` table through `is-session-active`. A positive answer is cached for up to 10 s; ends caused by this API apply instantly.
  - If the domain DB can't be reached, the request is refused with 503 `SERVICE_UNAVAILABLE` (16-12-2026; was 401). The cookie is kept because logout needs it to end the session row later.
- **One active session per staff member.** `TNS_007` 'login' ends the person's other sessions, so the newest login wins. Those old browsers are told over the WebSocket (group `user:{domain}:{e-mail}`). A browser re-checks with the server before signing out, so a new sign-in in another tab of the same browser is never cut off.
- **WebSocket** (16-12-2026): clients can't call any hub method. Other websites are refused by the `AllowedOrigins` check, because CORS doesn't cover WebSockets. The server closes a socket when its session is replaced, logged out or expired. Connects and disconnects are logged (level Information, so off in Production). `LiveConnections` is in memory, per API server.
- **Trigger `TR_Staff_Profile_SecurityChange`** (the only one). Deactivating a staff member, or changing their password, role or e-mail, ends their sessions immediately. This includes edits made directly in SSMS.
- **Inactive accounts:** `TNS_006` 'sign-in' returns `IsActive` (added 27-11-2026), and inactive accounts are refused after the password is proven. If that column ever goes missing, sign-in is refused with 503 `AUTH_ACCOUNT_STATUS_UNKNOWN`. This fail-safe means an inactive account can never get in.
- **CSRF:** an antiforgery token bound to the user must be sent as `X-XSRF-TOKEN` on every POST, PUT and DELETE. A global filter enforces this; `[IgnoreAntiforgeryToken]` is used only on login and logout.
- **Brute force:**
  - 5 wrong passwords lock that domain and e-mail for 15 minutes. This is kept in memory (`LoginThrottle`), because the tables have no lockout columns, so it resets when the API restarts.
  - On top of that there's a limit of 10 logins per minute per address. An IPv6 range (/64) counts as one address, because one connection owns the whole range (16-12-2026).
  - E-mail addresses with look-alike letters are refused: SQL Server treats some of them as equal to the normal letter, which would give an attacker a fresh counter for the same account (16-12-2026).
  - Unknown users and wrong passwords get the same response and similar timing.
- **Passwords:** ASP.NET Identity V3 hashes. A stored value that isn't a valid hash is never accepted.
- **Authorisation:**
  - Every endpoint needs a sign-in, even if somebody forgets `[Authorize]` (`MapControllers().RequireAuthorization()`, 16-12-2026). Public ones say `[AllowAnonymous]`.
  - `[DomainAccess("education")]`: the token's domain must match.
  - `[PermissionAccess(roles)]`.
  - Role names are defined in `AppClaims.cs` (`Roles`), because the domain databases have no Roles table.
- **Files** (16-12-2026): the bucket is private and only this API has the key. The folder is built from the token (`{domain}/staff/{hash of the e-mail}/`), never from request data, so an id from another person gives 404. Type is decided by extension **and** content; macros are refused; only pictures are shown inline, everything else is an attachment with `nosniff`. No virus scanner yet.
- **Rate limits:** 300 requests per minute per user (or per address when anonymous); login 10 per minute per address; "Stay signed in" 10 per minute per user; uploads 20 per minute per user.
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
dotnet user-secrets set "Jwt:Key" "<64+ random characters>"          # replaces the DEV_ONLY key
dotnet user-secrets set "Brevo:ApiKey" "xkeysib-..."
dotnet user-secrets set "Brevo:TestRecipient" "<your own inbox>"     # Development only: every mail goes here
..\Docs\Set-StratusKey.ps1                                              # file storage: guides you and saves Stratus:ClientId/ClientSecret/RefreshToken
```
In Production use environment variables (`Jwt__Key`, `Brevo__ApiKey`, `ConnectionStrings__Education`, …). The app refuses to start in Production with the `DEV_ONLY` JWT key.

**Email (16-12-2026):** every successful sign-in queues a "New sign-in" mail; `EmailDispatcherWorker` sends it in the background, so sign-in never waits for Brevo.
- `Brevo:SenderEmail` is in `appsettings.json` and must be a verified sender in Brevo. `Brevo:TestRecipient` sends every mail to one inbox; the API refuses to start with it outside Development.
- The queue is in memory and holds at most 1000 messages. Mail still waiting when the API restarts is lost, because no outbox table exists.
- Temporary failures (network, 401, 403, 408, 429, 5xx) are retried up to 5 times with back-off and the same `idempotencyKey`, so nothing is delivered twice. Other 4xx answers drop the message.
- After 300 mails in a day (Brevo's free tier), sending pauses until the next UTC day.
- `MailMonitor` reads Brevo's log (no mail is sent) at start-up, after each mail and when the status is viewed, and logs `Mail CONNECTED / NOT CONNECTED / DELIVERED / NOT DELIVERED`. It isn't part of `/health`: a mail problem must never sign users out.
- For "unrecognised IP address" errors, allow the address in Brevo → Settings → Security → Authorised IPs.

**File storage (16-12-2026):** Zoho Catalyst Stratus, India data centre (`accounts.zoho.in`, `api.catalyst.zoho.in`, `{bucket}.zohostratus.in`).
- Other code uses `IFileStorage` only. The **caller** checks permissions and chooses the folder. Every failure is a `StorageException`, which the global handler turns into the right code.
- Uploads and downloads are streamed. Limits: 10 s for an answer, 90 s for an upload. An expired token is renewed and the request sent once more.
- The id is `{guid v7}.{file name in base64url}`, so no table is needed: the list comes from Zoho, sorted by time.
- Zoho only schedules a delete (the file goes about 30 s later), so `StorageUsage` remembers deleted files for 10 minutes and they count as gone at once.
- Zoho doesn't report usage. `StorageUsage` counts in a small file and refuses before a free limit is passed (`UploadLimit`, `DownloadLimit`, `StoredMbLimit`). It supports one API server.
- `StorageMonitor` logs `Storage CONNECTED / NOT CONNECTED / OFF`. It isn't part of `/health`: a storage problem must never sign users out.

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
