# TNServicesApp API

.NET 10, ADO.NET and stored procedures. The JWT lives in an HttpOnly cookie. Also uses SignalR, Brevo and Zoho Catalyst Stratus. No NuGet packages beyond those in the csproj.

## Databases: one per domain, no common database

| Domain | Connection string | Database |
|---|---|---|
| education | `ConnectionStrings:Education` | `GradeManagementSystem` |

The login code is shared, but the data is not. The domain chosen at sign-in, which is the `domain` claim in the token afterwards, decides which database every call uses. The list of domains is in appsettings under `Domains` (code, name, enabled, connection string name). `DomainRegistry` validates it at start-up. An enabled domain without a connection string stops the app from starting.

Auth uses these procedures in each domain database (02-01-2027, change 060: the procedures' numbers were dropped, e.g. `TNS_008_SP_Auth` -> `TNS_SP_Auth`; the full table is in the DB notes, section 1) (17-12-2026: they replaced `TNS_006` / `TNS_007`, removed with change 011). Flows and answer codes: `Database/Education/EDUCATION_DB_NOTES.txt` sections 6.1 and 6.6.

| Procedure | Query types used | Called by | For |
|---|---|---|---|
| `dbo.TNS_SP_Auth` | `find`, `find-by-id`, `session-start`, `session-active`, `session-refresh`, `session-end`, `code-create`, `code-resend`, `code-check`, `password-set` | `AuthStore` (`AuthService`, `SessionValidator`) | people (`dbo.Users`), sessions (`dbo.UserSessions`), mail codes (`dbo.MailCodes`) |
| `dbo.TNS_SP_MailOutbox` | `add`, `status`, `claim`, `sent`, `retry`, `failed` | `MailOutbox`, `MailOutboxWorker` | the mail outbox (`dbo.MailOutbox`) |

Only fingerprints reach the database: `UserSessions.TokenHash` is the token's SHA-256 (64 hex characters) and `MailCodes.CodeHash` is an HMAC-SHA256 of the code with a key derived from `Crypto:DataKey`, so a copy of the database can't work a code out. Mail bodies are encrypted with AES-GCM (`DataCrypto`) before they are saved.

## Structure

```
TNServicesApp_API/
├── Program.cs                    composition root
├── Common/                       code shared by EVERY domain (each domain keeps its own DB)
│   ├── Auth/                     AuthController (login, code, code/resend, password, forgot, session, refresh, logout), AuthService, AuthStore (TNS_SP_Auth), JwtTokenService, AuthCookies
│   ├── Security/                 SecurityServiceExtensions (JWT from the tab's cookie, CORS, rate limits, headers), SessionValidator, LoginThrottle,
│   │                             GlobalExceptionHandler, SecurityHeadersMiddleware, PermissionAccess / DomainAccess, AppClaims + Roles
│   ├── Data/                     DomainRegistry (domain → DB), SqlDataAccess (stored-procedure contract)
│   ├── Http/                     ApiResponse envelope, ErrorCodes, ApiControllerBase, Paging
│   ├── Realtime/                 NotificationHub (/hubs/notifications), RealtimeNotifier, LiveConnections (open sockets, to close them; 18-12-2026: RealtimeController removed)
│   ├── Mail/                     MailOutbox + MailOutboxWorker (database outbox, TNS_SP_MailOutbox), BrevoEmailSender, EmailTemplates, MailHeadings (every mail's heading per domain: Government of Tamil Nadu / service / title, 27-12-2026), MailMonitor + MailController (status)
│   ├── Storage/                  FilesController (the storage status only, 27-12-2026), StratusStorage (IFileStorage), StoredFile (id), StorageUsage (free limits), StorageMonitor (status), ZohoTokenProvider; [27-12-2026] FileRules removed with My files
│   ├── MasterData/               GET /api/public/domains
│   ├── Configuration/            typed options
│   └── Modules/                  AddCommonServices, IDomainModule, health check
├── Domains/Education/            EducationModule, Controllers, Models, Repositories
└── Database/Education/EDUCATION_DB_NOTES.txt   every table, procedure and rule (no .sql files: the database is the source)
```

## Response envelope (every endpoint, success and error)
```json
{ "outStatus": "pass" | "fail",
  "outJSON": { "code": "OK" | "<ERROR_CODE>", "message": "...", "data": ..., "errors": { "field": ["..."] }, "traceId": "..." } }
```
Each code's HTTP status and message are defined in `Common/Http/ErrorCodes.cs`, and the codes the app reacts to are repeated in the front end's `shared/api/errors.ts`.

**Message rule (16-12-2026):** the app shows messages exactly as written here, so use plain words, say what happened and what to do next, and never use computer terms. Field messages stand next to the field in the model (`[Required(ErrorMessage = "Enter the school.")]`). Technical details go to the log only.

## Endpoints

"Signed in" (20-12-2026) = this tab's sign-in cookie + its tab key: `X-Tab-Key` header (also the CSRF proof, required on every POST / PUT / DELETE), or `?tk=` on GET and `/hubs` only.

| Method | Route | Auth | Notes |
|---|---|---|---|
| GET | `/health` | public | [02-01-2027] The server itself: `Healthy` (200) while the API runs; no database is asked (for the host / proxy) |
| GET | `/health/{domain}` | public | [02-01-2027] e.g. `/health/education`: `Healthy` (200) when that domain's database answers `SELECT 1` within 3 s, else `Unhealthy` (503); one check (`DomainDatabaseHealthCheck`, tagged with the domain code) per enabled domain, made from `Domains` in appsettings. Callers share one database check per second per domain, so it can't be used to overload a database. The front end asks the signed-in user's own domain (signed out: `/health`) and signs users out when it fails, so one domain's outage never signs out another's users; the proxy/host must expose `/health` and `/health/*`. Unknown domain: 404 |
| GET | `/api/public/domains` | public | from appsettings `Domains` |
| POST | `/api/auth/login` | public, 10/min per address | body `{ username: e-mail, password, domain }`. Answers a step (17-12-2026): `{ next: "done", session }`, `{ next: "code", sentTo, minutes }` (Developer, Super Admin, Admin) or `{ next: "password", purpose: "sign-in" }` (first sign-in). 20-12-2026: every step answer (also code, resend, password, forgot) has `tabKey`, made when the sign-in starts; the next step must send it as `X-Tab-Key`. 409 `AUTH_TOO_MANY_SIGN_INS` when the browser already holds 6 other live accounts |
| POST | `/api/auth/code` | public, 10/min, step cookie | body `{ code }` (6 digits). Wrong: 400 `AUTH_CODE_WRONG` with the tries left |
| POST | `/api/auth/code/resend` | public, 10/min, step cookie | a new code; the old one stops working |
| POST | `/api/auth/password` | public, 10/min, step cookie | body `{ password }` (8-128, a letter and a number). First sign-in: then signed in; forgot password: `{ next: "signin" }` |
| POST | `/api/auth/forgot` | public, 10/min | body `{ email, domain }`. The same answer whether the e-mail has an account or not (17-12-2026: also the same cookie size and time, see below) |
| POST | `/api/auth/cancel` | public | 17-12-2026: "Back to sign in". Removes the step cookie, nothing else |
| GET | `/api/auth/session` | signed in | current session (20-12-2026: no CSRF token any more). [02-01-2027] + `theme`: the person's own theme (the domain's one "me" read, ~0.3 ms), so the app paints its first screen in it; the signed-in step's `session` carries it too; "stay signed in" (refresh) does not (`null`) |
| POST | `/api/auth/refresh` | signed in | re-reads the profile, then rotates the session and token |
| POST | `/api/auth/password/change` | signed in, 10/min | 20-12-2026, Profile page. Body `{ currentPassword, password }` (same rules as the first own password). This tab's session is kept as it is (no new token); every other session of the person ends with 401 `SESSION_PASSWORD_CHANGED` and a socket `sessionEnded`. 400 `AUTH_PASSWORD_WRONG` (counts toward the 5-wrong lock, then 423 `AUTH_ACCOUNT_LOCKED`), 400 `AUTH_PASSWORD_SAME`. Mail "password changed" |
| POST | `/api/auth/logout` | any | idempotent; clears cookies. 503 with the cookie kept when the DB is unreachable, so the app can retry (16-12-2026) |
| WS | `/hubs/notifications` | signed in, allowed origins only | server → client: `connected` (who the server says you are), `sessionEnded`, `notification` |
| GET | `/api/mail/status` | SuperAdmin/Admin (Development: every signed-in user) | mail connection and result of the last mail: `{ state, problem, sender, testInbox, last }` (16-12-2026) |
| — | `/api/files` list, upload, `{id}/check`, `{id}`, `{id}?download=true`, DELETE `{id}` | — | [27-12-2026] removed with "My files" (the old rows: CHANGE_HISTORY.txt part 1 "MY FILES REMOVED"); with them the codes FILE_TOO_LARGE, FILE_TYPE_NOT_ALLOWED and FILE_EMPTY |
| GET | `/api/files/status` | SuperAdmin/Admin (Development: every signed-in user) | storage connection and last action: `{ state, problem, last }`. Amounts used are only in the API log (16-12-2026) |

Student, school and constituency registration: see "Registration" at the end (20/21-12-2026, change 021).

## Security controls

- **Session:** JWT (HS256, key of 32+ bytes, zero clock skew) in a cookie that is HttpOnly, Secure and SameSite=Strict. 20-12-2026: one cookie per signed-in ACCOUNT, `tns_a_{slot}`, slot = the first 16 hex of SHA-256(tab key) (was the one `auth_token`); the API reads only the cookie the request's tab key names (`AuthCookies.cs`, `TabKey.cs`).
  - **Several people per browser** (owner, 20-12-2026): each in their own tab, at the same time, up to `AuthCookies.MaxSignIns` = 6 live accounts (every request carries all their cookies, about 0.7 KB each); a 7th gets 409 `AUTH_TOO_MANY_SIGN_INS` and nobody is signed out. Each sign-in removes the browser's dead cookies (signature wrong, session ended or expired) and the earlier version's cookies (`auth_token`, `XSRF-TOKEN`, `tns.af`, `tns_step`). Sign-out and a dead token remove only that tab's cookie.
  - The claims are `sub` (17-12-2026: `dbo.Users.UserId`, was the e-mail), `email`, `domain`, `role` (the `dbo.Roles` code: Developer, SuperAdmin, Admin, Coordinator, Staff), `name` and `sid`.
  - Every request is also checked against the domain's `UserSessions` table through TNS_SP_Auth `session-active`, which also says why a session ended (replaced, ended, revoked, expired). A positive answer is cached for up to 10 s; ends caused by this API apply instantly.
- **Sign-in steps** (17-12-2026): between the password and the end of sign-in, the step (which person, which code) lives in the `tns_step_{slot}` cookie (20-12-2026: per tab, so two tabs can sign in at once): protected by ASP.NET Data Protection, valid 30 minutes, HttpOnly, Secure, SameSite=Strict, path `/api/auth`. The page never sees it, and a step can't be moved to another browser.
  - If the domain DB can't be reached, the request is refused with 503 `SERVICE_UNAVAILABLE` (16-12-2026; was 401). The cookie is kept because logout needs it to end the session row later.
- **One active session per person.** TNS_SP_Auth `session-start` ends the person's other sessions, so the newest login wins. It returns the ended session ids, and those browsers are told over the WebSocket at once: `SESSION_OTHER_TAB` when the ended sign-in's cookie came with this sign-in (the same browser, "Signed in again on another tab"), else `SESSION_REPLACED`. 20-12-2026: other people's sign-ins in the same browser are never ended (was: one sign-in per browser). Change 020: the database itself keeps it: `UX_UserSessions_Active` (UserId where live) is unique, and session-start and session-refresh both lock the person's row first, so two sign-ins (or a sign-in and "Stay signed in") of one person at the same moment queue: never two live sessions, never a deadlock.
- **WebSocket** (16-12-2026): clients can't call any hub method. Other websites are refused by the `AllowedOrigins` check, because CORS doesn't cover WebSockets. The server closes a socket when its session is replaced, logged out or expired. Connects and disconnects are logged (level Information, so off in Production). `LiveConnections` is in memory, per API server.
- **Trigger `TR_Users_SecurityChange`** (17-12-2026). Switching a person off, or changing their password, role, e-mail or area, ends their sessions immediately. This includes edits made directly in SSMS.
- **Switched-off accounts** are refused after the password is proven, with the reason their manager gave. A mailed first password older than 7 days is refused (`AUTH_TEMP_PASSWORD_EXPIRED`).
- **Forgot password can't be used to test e-mails** (17-12-2026). For an e-mail without a switched-on account (also: over the hourly code limit, or a code that a newer request ended) the API runs the same steps without a code: TNS_SP_Auth `code-rules` gives it the real minutes and tries, every code typed is "wrong" with the same tries left, then "locked", then "expired" on time. The step cookie is padded to one size (a user id has more digits than 0) and every forgot / code / new-code answer of a reset takes at least 0.6 s (a real e-mail does more work). A successful reset also lifts the wrong-password lock of that e-mail.
- **Mail codes:** Developer, Super Admin and Admin finish every sign-in with a 6-digit mailed code. Codes work 10 minutes and once, 5 wrong tries lock a code, and at most 5 codes go out per person per hour (`dbo.Settings`).
- **CSRF** (20-12-2026): every POST, PUT and DELETE of a signed-in person must carry the tab key in the `X-Tab-Key` header (`TabKey.From` takes `?tk=` only for GET and `/hubs`); without it the request has no token at all (401 `AUTH_REQUIRED`). The key is a 256-bit secret per sign-in, kept in the tab's sessionStorage and bound to the token (claim `tkh`); another website can neither read it nor send the header (CORS: `AllowedOrigins` only; the cookies are SameSite=Strict as well). The antiforgery cookies (`XSRF-TOKEN`, `tns.af`), `CsrfValidationFilter` and `CSRF_INVALID` were removed: one shared cookie can't belong to several people signed in in one browser. The public sign-in steps carry only their own SameSite=Strict step cookie and are rate limited.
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
- **Input:** DataAnnotations on every model; a 1 MB body limit (photo forms 584 KB, uploads 10 MB); parameterised SQL only.
- **Photos** (20-12-2026): see "Profile and photos". Checked again on the server (size, type, structure), stripped of
  hidden data, served only to the person and their managers, private browser cache only.

## Configuration & secrets

Never put secrets in `appsettings*.json` or git. Development uses **User Secrets**:
```powershell
cd TNServicesApp_API\TNServicesApp_API
dotnet user-secrets set "Jwt:Key" "<64+ random characters>"          # replaces the DEV_ONLY key
dotnet user-secrets set "Brevo:ApiKey" "xkeysib-..."
dotnet user-secrets set "Brevo:TestRecipient" "<your own inbox>"     # Development only: a hidden copy of every mail goes here
dotnet user-secrets set "Crypto:DataKey" "<base64 of 32 random bytes>" # encrypts the mail outbox; required, set once per server
..\Docs\Set-StratusKey.ps1                                              # file storage: guides you and saves Stratus:ClientId/ClientSecret/RefreshToken
```
In Production use environment variables (`Jwt__Key`, `Brevo__ApiKey`, `Crypto__DataKey`, `ConnectionStrings__Education`, …). The app refuses to start in Production with the `DEV_ONLY` JWT key.

**Email (17-12-2026: database outbox):** sign-in codes, reset codes and "password changed" mails (22-12-2026: the "New sign-in" mail was removed) are encrypted and saved in the domain database's `dbo.MailOutbox` (the procedures save a code mail in the same transaction as the code). `MailOutboxWorker` claims waiting mails (at once after a new one, otherwise every 30 s; `READPAST`, so two servers never take the same mail), decrypts them and sends them through Brevo. The text is wiped once sent or given up. Nothing is lost when the API restarts.
- `Brevo:SenderEmail` is in `appsettings.json` and must be a verified sender in Brevo. `Brevo:TestRecipient` (Development only; the API refuses to start with it elsewhere) adds a hidden copy (Bcc) of every mail; the mail still goes to the person (17-12-2026, was: instead of the person).
- Temporary failures (network, 401, 403, 408, 429, 5xx) are retried up to 5 times (`MailMaxTries`) with back-off and the same `idempotencyKey` (the row's `MailKey`), so nothing is delivered twice. Other 4xx answers mark the mail failed. The daily limit (`Email:DailyLimit`) pauses sending until the next UTC day.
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

1. Create the domain's own database. It needs its own `dbo.Users`, `dbo.UserSessions`, `dbo.MailCodes`, `dbo.MailOutbox` and `dbo.Settings`, and `TNS_SP_Auth` and `TNS_SP_MailOutbox` with the same query types and JSON shapes as Education.
2. Add its connection string, `ConnectionStrings:Sports`, and set `"Enabled": true` for `sports` under `Domains`.
3. Create `Domains/Sports/SportsModule.cs` (implementing `IDomainModule`) and its controllers with `[DomainAccess(DomainCodes.Sports)]`.
   [02-01-2027] Its health check `/health/sports` comes by itself from the `Domains` entry (nothing to add).
4. In `Program.cs`: `builder.Services.AddDomainModules(..., new EducationModule(), new SportsModule());`
5. Anything shared goes in `Common/`, never copied.

## Building without disturbing Visual Studio
```powershell
dotnet build TNServicesApp_API.csproj -o <scratch folder>
```

## User management (18-12-2026)
`api/education/users` — Developer, SuperAdmin, Admin, Coordinator (Staff: 403). Changes need the tab key header (CSRF). Every procedure checks
again who may see or change whom (`dbo.TNS_FN_ManageableUsers`).

| Method | Path | Does | Answer |
|---|---|---|---|
| POST | `list` | page of people + live state (PagedRequest; filters roleId, isActive, constituencyId; [27-12-2026] change 049: + districtId = the area's constituency in that district) | rows, total; (049) + `counts [{ roleId, n }]`: how many of each role I manage by the same isActive / constituencyId filters (never roleId, districtId or the search) - the category tabs' numbers |
| GET | `lists` | constituencies, districts | data |
| GET | `schools?search` | school picker (Developer: all, Coordinator: own) | id, code, name, hasLogin |
| GET | `{id}`, `{id}/today`, `{id}/sign-ins?page&pageSize<=50` | profile, today's periods, sign-ins | data |
| POST | `` | add (random first password mailed). 20-12-2026: multipart form (the fields + `photo` + `photoSmall`), the photo is required (400 `PHOTO_REQUIRED`) | message |
| PUT | `{id}` | change (rowVer). 20-12-2026: multipart form; `photo` + `photoSmall` optional (none = keep the photo) | "Saved." |
| PUT | `{id}/active` | switch off (reason) / on | message |
| POST | `{id}/new-password`, `{id}/sign-out` | new password mailed / sign out everywhere | message |

Changes answer with a message only; ended sessions are closed live (`SessionsEndedAsync`). 20-12-2026: rows and the
profile carry `photoFileId` (null = no photo yet); a photo change never ends a session.

**A new role, e-mail or area signs the person out at once (18-12-2026, change 017).** `PUT {id}`: the database trigger
`TR_Users_SecurityChange` ends every session of that person; the API pushes `sessionEnded` with `SESSION_ACCOUNT_CHANGED`
to all their open tabs, closes their sockets and marks the sessions dead in the 10 s cache, so the very next request,
a refresh or a new socket with the old cookie is refused (401 `SESSION_ACCOUNT_CHANGED`, plain message: sign in again
for the new access). Their next sign-in carries the new role. A name or phone change keeps them signed in.
Switch off / new password / sign out everywhere use `SESSION_REVOKED` as before.

Live status: `Common/Realtime/PresenceTracker.cs` (singleton + background job) counts sockets per person and writes
periods with `dbo.TNS_SP_Connections`. First socket -> `open`; last socket closed -> 30 s grace -> `close`;
sign-out / replaced / ended session -> close at once. Hub client method `presence`:
`{ userId, connectionId, online, startedAt, endedAt?, endReason?, device? }`, sent to groups `user:{domain}:{id}`
of the viewers the procedure returns. Start-up closes left-open periods (`lost`), shutdown marks `server_stopped`,
nightly `clean` at 02:00 IST. Single server only (counts live in memory).

## Profile and photos (20-12-2026, change 019)
`api/education/me` — every role, about the signed-in person only (the id comes from the token, never from the request).

| Method | Path | Does | Answer |
|---|---|---|---|
| GET | `` | own profile: name, e-mail, phone, role, area (constituency number + name), school, photoFileId, passwordChangedAt, rowVer | data |
| PUT | `` | body `{ name, phone, rowVer }` (e-mail, role, area are a manager's). Someone saved meanwhile: 409 `CHANGED_BY_SOMEONE` | "Saved." |
| PUT | `photo` | multipart `photo` + `photoSmall`, uploads limit (20/min) | message |
| GET | `sign-ins?page&pageSize<=50` | own sign-ins | rows, total |
| PUT | `theme` | [02-01-2027] change 058: body `{ theme: "light" \| "dark" \| "system" }` (else 400 with the field message); every role, own account only; TNS_SP_Users me-theme saves it in `dbo.UserPreferences` (not in `Users`, so the account's rowVer and open forms are not touched). GET `` gives it back as `theme` (light when never set). Nothing about the theme is kept in the browser | data |

`api/education/files` — for `<img src>` (add `?tk=`, one tab = one sign-in):

| Method | Path | Does |
|---|---|---|
| GET | `{fileId}` | the 512 x 512 photo (from the server's memory, else Zoho) |
| GET | `{fileId}/small` | the 128 x 128 copy from `dbo.Files.Thumbnail` (no Zoho call; used by tables and avatars) |

Who may open a photo: its person and everyone who manages them (`TNS_SP_Files` `get`); anyone else and a deleted
file get 404 (never 403, so ids can't be probed). Answer: `image/jpeg`, `Cache-Control: private, max-age=31536000,
immutable` (a new photo gets a new file id, so the address changes).

**Photo rules** (`Common/Storage/PhotoRules.cs`, the app's `shared/files/photo.ts` uses the same numbers): the browser
crops and sends two baseline JPEGs: `photo` exactly 512 x 512, at most 512 KB, and `photoSmall` exactly 128 x 128,
at most 8000 bytes. The API reads the JPEG structure itself and refuses anything else (400 `PHOTO_INVALID`): another
type, other sizes, progressive (more than one pass), CMYK, or any unknown block. It removes every APP / comment block
(camera, place, editing data) and cuts off bytes after the picture's end before storing. Form limit 584 KB (`MaxRequestBytes`).
**PhotoStore** (`Common/Storage/PhotoStore.cs`): 30 photos a day per signed-in person (429 `PHOTO_LIMIT`, in memory,
for the 1,000 free uploads a month) -> Zoho `{domain}/photos/{GUIDv7}.{random}` -> `dbo.TNS_INT_SP_SavePhoto` through
the caller's procedure (edu_api can't run the helper itself: DENY). If the database refuses, the new Zoho file is
deleted again; on success the replaced photo is deleted from Zoho. Saved / opened big photos stay in a 32 MB memory
cache (6 h unused). Zoho down: 503 `STORAGE_UNAVAILABLE` and nothing changes.
**Zoho connection** (`CommonServiceExtensions.cs`, `ZohoTokenProvider.cs`): one long-lived connection pool (kept 10
min, idle 5 min, connect timeout 10 s), the access token renewed in the background before it expires. Zoho speaks
HTTP/1.1 only (checked 20-12-2026), so no HTTP/2 settings. Measured on the dev bucket: first save 0.68 s, next 0.11 s,
big photo from memory 10-55 ms, small 12 ms, big from Zoho after a restart 0.4 s.

## Registration (20/21-12-2026, change 021)
All need a signed-in person (cookie + X-Tab-Key); the area always comes from the database, never from the request.
| Method + path | Who | Procedure |
|---|---|---|
| GET  /api/education/lists | everyone | TNS_SP_Lists all (genders, mediums, subjects, groups, relations, the ceremony) |
| GET  /api/education/constituencies | Developer, Super Admin | TNS_SP_Lists constituency-list (with schools + students counts) |
| POST /api/education/constituencies, PUT /api/education/constituencies/{id} | Developer, Super Admin | TNS_SP_Lists constituency-save |
| POST /api/education/schools/list | Developer, Super Admin, Admin | TNS_SP_Schools list (PagedRequest) |
| GET  /api/education/schools/picker | every role | TNS_SP_Schools picker (schools a person may register students in) |
| GET  /api/education/schools/{id} | as list | TNS_SP_Schools get |
| POST /api/education/schools, PUT /api/education/schools/{id}, PUT .../{id}/active | Developer, Super Admin, Admin | TNS_SP_Schools save / set-active |
| POST /api/education/students/list | every role (own area) | TNS_SP_Students list (PagedRequest) |
| GET  /api/education/students/{id} | every role (own area) | TNS_SP_Students get |
| GET  /api/education/students/dashboard | every role (own area) | TNS_SP_Students dashboard |
| POST /api/education/students/subject-toppers/{standard}/{groupId}/{code} | every role (own area) | TNS_SP_Students subject-toppers (PagedRequest; 27-12-2026, change 048) |
| POST /api/education/students (multipart: fields, marks[], photo, photoSmall, markSheet) | every role | TNS_SP_Students create |
| PUT  /api/education/students/{id} (multipart; files optional) | every role | TNS_SP_Students update |
Files: photo = the app's own JPEG (PhotoRules.cs); mark sheet = a plain PDF, at most 2 MB (PdfRules.cs, MARKSHEET_INVALID).
They are stored in Zoho Stratus first; the database saves only their keys. They are opened through /api/education/files (TNS_SP_Files
checks who may see that student). New answer codes: EDUCATION_DB_NOTES.txt section 9 / ErrorCodes.cs.

## Subjects and settings (21-12-2026, change 022)
EducationSetupController. A successful save drops the kept lists and pushes `Changed {kind: "lists"}` to open pages.
| Method + path | Who | Procedure |
|---|---|---|
| GET /api/education/subjects | Developer, Super Admin, Admin, Coordinator | TNS_SP_Subjects list (subjects of both standards with kind, isActive, students, groups; the 12th groups) |
| POST /api/education/subjects | same | TNS_SP_Subjects save `{standard, code, oldCode?, name, kind, isActive}` -> "Subject added." / "Saved." |
| DELETE /api/education/subjects/{standard}/{code} | same | TNS_SP_Subjects remove -> "Subject removed." |
| POST /api/education/subjects/groups | same | TNS_SP_Subjects group-save `{groupId?, name, subjects: 0 or 4 codes}` |
| DELETE /api/education/subjects/groups/{groupId} | same | TNS_SP_Subjects group-remove |
| GET /api/education/ceremonies | Developer, Super Admin | TNS_SP_Lists event-list |
| POST /api/education/ceremonies | Developer, Super Admin | TNS_SP_Lists event-save `{eventId?, year, title, registrationOpen, rankingOption?, details?}` ([01-01-2027] change 055: `details` = `{ceremonyDate "yyyy-mm-dd" \| null, reportingTime "hh:mm:ss" \| null, venueName 3-150 \| null, venueAddress 5-300 \| null}`, left out = kept; 400 `CEREMONY_DATE_PAST`, 409 `CEREMONY_DETAILS_NEEDED` / `CEREMONY_DETAILS_LOCKED`) |
| GET /api/education/settings | Developer, Super Admin | TNS_SP_Lists settings |
| PUT /api/education/settings/{key} | Developer, Super Admin (Super Admin: UploadLimitOn, UploadsPerDay, InvitationResendsPerDay only) | TNS_SP_Lists setting-save `{value}` ([25-12-2026] change 037: + `InvitationResendsPerDay` 1-10, else 400 `INVALID_INPUT`); [02-01-2027] change 066: `CodesPerHour`, `CodeMinutes`, `CodeMaxWrongTries` are gone, `NOT_FOUND`: see "Mailed codes per kind"; [02-01-2027] changes 068 + 069: + `SessionMinutes` 5-480 and `BackupLogMinutes` 5-60 (Developer only); a key with no range here (e.g. `MaxAdmins`, changed only through Accounts per role with the mailed code) or an unknown key now answers 400 `INVALID_INPUT` - before 069 the Developer could save such a key unchecked) |
Answer codes (409): SUBJECT_TAKEN, SUBJECT_IN_USE, SUBJECT_FIXED, SUBJECT_IN_GROUP, SUBJECT_LAST_LANGUAGE, GROUP_TAKEN,
GROUP_IN_USE, EVENT_YEAR_TAKEN, EVENT_CURRENT_NEEDED, EVENT_IN_USE.
Also changed: schools endpoints allow the Coordinator (own constituency; TNS_SP_Schools checks); a student save pushes
`Changed {kind: "students", schoolId, constituencyId, by}`; student photos + mark sheets follow the daily upload
limit (UploadLimitOn / UploadsPerDay; off = no limit; 200 when unset). Live message (hub, quiet, no toast):
`Changed(ChangedMessage(Kind, SchoolId?, ConstituencyId?, By?))` to the domain group.

Old dashboard: removed on 02-01-2027 (change 058) with its tables (EducationDashboardController, EducationDashboardRepository,
Models/StudentModels.cs; the app never used it). Its old lines: CHANGE_HISTORY.txt part 6.

## Results by + Results (24-12-2026, change 027)
The ceremony's ranking option ("Results by": 1 school-based, 2 student-based) and ceremony invitations. Ranks and Selected
(rank 1 to 3) are worked out by dbo.TNS_FN_RankedStudents; the API only passes them on.
| Method + path | Who | Procedure |
|---|---|---|
| POST /api/education/ceremonies/{eventId}/rules/code | Developer, Super Admin | TNS_SP_Lists event-rules-check, then TNS_SP_Auth code-create (purpose ceremony, intent eventId:option:inv) `{rankingOption, invitationsAllowed}` -> `{challengeId, minutes, maxTries}` "We've e-mailed you a 6-digit code." |
| PUT /api/education/ceremonies/{eventId}/rules | Developer, Super Admin | TNS_SP_Auth code-check (wrong tries count; the code must be the caller's, purpose ceremony), then TNS_SP_Lists event-rules `{rankingOption, invitationsAllowed, challengeId, code}` -> "The ceremony rules are saved." + notice mail to the other Developer / Super Admin + push `Changed {kind: "ceremony"}` |
| GET /api/education/students/results?standard=10\|12 | Developer, Super Admin, Admin, Coordinator | TNS_SP_Results overview (event, summary, constituencies ranked by best total) |
| GET /api/education/students/results/{constituencyId}?standard= | same (Coordinator: own constituency) | TNS_SP_Results constituency (ranked students: rank, selected, school, registered by + role) |
Answer codes: RANKING_LOCKED (409), HOME_NOT_ALLOWED (400), AUTH_CODE_WRONG / AUTH_CODE_INVALID / AUTH_CODE_EXPIRED,
AUTH_CODE_LIMIT, MAIL_UNAVAILABLE, INVALID_INPUT (nothing to change). POST ceremonies takes `rankingOption` for a new
ceremony only. Student get adds rankingOption, invitationsAllowed and ranking `{constituencyId, number, name, rank,
selected}`; a student save pushes `homeConstituencyId` too (a Coordinator matches either constituency).
Answers are kept 60 s per person and dropped at once by any setup change.
Change 028 (24-12-2026): the overview's `summary` {students, constituencies, schools, selected} counts the standard asked
for only; `students10`, `students12`, `selected10`, `selected12` cover both (the page's 10th / 12th tabs).

## Family members who come (24-12-2026, changes 029 + 030)
A Selected student's family list for the ceremony (dbo.FamilyMembers, dbo.TNS_SP_Invitations). Who may see it = who may
see the student (TNS_FN_CanSeeStudent: every role, Staff their school, a Coordinator their area); it changes only while the
ceremony's invitations are allowed and the student is Selected (rank 1 to 3). The limit is checked under a lock on the student.
| Method + path | Who | Procedure |
|---|---|---|
| GET /api/education/students/{studentId}/family | who sees the student | TNS_SP_Invitations list -> `{maxFamily, canEdit, invitationsAllowed, selected, members[{id, name, relationId, phone, aadhaarLast4, photoFileId, createdByName, createdByRoleId, createdAt, updatedByName, updatedAt, rowVer}]}` (never kept in the cache) |
| POST /api/education/students/{studentId}/family | same, while it may change | multipart `name, relationId, phone, aadhaar, photo, photoSmall` (all required); the photo is stored first (education/family/photos/, Files kind 5, the daily upload limit), then TNS_SP_Invitations save -> `{memberId}` "Family member added." + push `Changed {kind: "family"}` |
| PUT /api/education/students/{studentId}/family/{memberId} | same | multipart `name, relationId, phone, rowVer` + `aadhaar` / `photo, photoSmall` only when changed; the old photo is removed after the save -> "Saved." + push |
| DELETE /api/education/students/{studentId}/family/{memberId} | same | TNS_SP_Invitations remove (its photo removed) -> "Family member removed." + push |
Answer codes: INVITATIONS_CLOSED (409), NOT_SELECTED (409), FAMILY_LIMIT (409), FAMILY_AADHAAR_TAKEN (409, the same number
twice in one list; another student's list may have it), FAMILY_AADHAAR_STUDENT (400), AADHAAR_REQUIRED, PHOTO_REQUIRED,
PHOTO_INVALID, INVALID_LOOKUP (relation), CHANGED_BY_SOMEONE, NOT_FOUND (not visible to the caller), PHOTO_LIMIT.
Ceremony rules: `maxFamily` (1 to 10, optional: left out keeps the saved limit) joins `rankingOption` and
`invitationsAllowed` in POST rules/code and PUT rules; the code's intent becomes eventId:option:inv:max (change 030: TNS_SP_Auth
accepts both shapes). A limit below a list that already has more: FAMILY_LIMIT_BELOW (409). The ceremonies list adds
`maxFamily, familyChangedByName, familyChangedAt`. Family photos open only for those who may see the student (TNS_SP_Files).

## Aadhaar proof + storage sections (24-12-2026, change 031)
Every account gives its Aadhaar number with an Aadhaar proof: a photo (JPEG, PNG, WebP) or a plain PDF of the card, up to
2 MB (`ProofRules.cs`: the type comes from the file's first bytes; a PDF must pass `PdfRules`). The API encrypts it
(`DataCrypto`, AES-GCM) and stores it in `education/role-members/aadhaar/` (Files kind 4, IsEncrypted 1); a refused save
removes it again, a replaced one is removed after the save. TNS_SP_Users decides when it is needed: a new account, none saved
yet, or a new number (AADHAAR_PROOF_REQUIRED).
| Method + path | Change |
|---|---|
| POST /api/education/users | + multipart `aadhaarProof` (required) |
| PUT /api/education/users/{userId} | + multipart `aadhaarProof` (when none is saved yet or the number changes; otherwise only to replace) |
| PUT /api/education/me | now **multipart** (was JSON): `name, phone, rowVer`, Aadhaar + address fields, + `aadhaarProof`; upload rate limit, 7 MB request limit |
| GET /api/education/files/{fileId} | kind 4: decrypted, the original type, `Cache-Control: no-store`, inline; `?small=1` refused. Only the person and those who manage them (TNS_SP_Files, else 404); every opening writes AuditLog `aadhaar_proof.opened` |
Answers: list rows + `hasAadhaarProof`; GET users/{id} and GET me + `aadhaarProofFileId, aadhaarProofType ('pdf' | 'photo'),
aadhaarProofAt`. Codes: AADHAAR_PROOF_REQUIRED (400), AADHAAR_PROOF_INVALID (400), PHOTO_LIMIT (the daily count).
Storage sections (`PhotoStore.MembersFolder`): `{domain}/role-members/photos/` (own photos; was `{domain}/photos/`),
`role-members/aadhaar/`, `role-members/files/{id}/` (My files, removed 27-12-2026; was `{domain}/staff/{id}/`); students/photos, students/marks
and family/photos are unchanged.

Locked PDFs (24-12-2026): `PdfRules.Inspect` tells Safe / Locked (/Encrypt: the file has a password) / Invalid in one pass. A
locked PDF is refused at upload: AADHAAR_PROOF_LOCKED (400) for an Aadhaar proof (every e-Aadhaar download has a password),
MARKSHEET_LOCKED (400) for a mark sheet. The app shows proofs in its own viewer (fetched as bytes through the API client), so
GET /api/education/files/{id} keeps `frame-ancestors 'none'`.

## Gate Officer + ceremony attendance (25-12-2026, change 032)
Role `GateOfficer` (RoleId 6, `Roles.GateOfficer`): added only by the Developer / Super Admin (`UserSaveRequest.RoleId` 2-6; TNS_SP_Users
decides), no area, a mail code at every sign-in (`AuthService.NeedsCode`: roles 1-3 and 6; TNS_SP_Auth asks the same).

| Route | Who | Notes |
|---|---|---|
| GET /api/education/students/attendance?standard=10 | Developer, SuperAdmin, Admin, GateOfficer | NEW. TNS_SP_Results `attendance`: `{ event, standard, summary { students, constituencies, family }, rows [{ placeRank, rank, constituencyId, constituencyNumber, constituencyName, districtName, studentId, name, registerNo, genderId, photoFileId, total, percent, schoolCode, schoolName, family }] }`, the best constituency first. Never kept (exact after a family change). |
| GET /api/education/students/dashboard | every role | `[PermissionAccess]`; a Gate Officer gets every school. `recent` = the 6 newest of EACH standard. |
| POST /api/education/students/subject-toppers/{standard}/{groupId}/{code} | every role | NEW (27-12-2026, change 048): the dashboard's View all - one subject's whole first 3 ranks (the 3 highest marks) in my area, a page at a time. Body: PagedRequest (page, pageSize, search: name or school). `groupId` 0 = 10th. Answer `{ rows [{ rank, studentId, name, schoolCode, schoolName, mark, total, photoFileId }], total, places [{ rank, mark, n }], page, pageSize }`; a Gate Officer gets no photos. Not kept. |
| GET /api/education/students/results?standard= | + GateOfficer | the dashboard's Results band; the answer has `top { studentId, name, photoFileId, total, percent, constituencyNumber, constituencyName, tied }`. |
| GET /api/education/students/{id}/family | every role | `[PermissionAccess]`; a Gate Officer: Selected students of the current ceremony only, `canEdit` 0, no `phone`, no `rowVer`. |
| every other students route | Developer, SuperAdmin, Admin, Coordinator, Staff | the controller's default (a Gate Officer gets 403 FORBIDDEN). |

Files: a Gate Officer opens only a Selected student's photo (kind 2) and their family's photos (kind 5) (TNS_FN_GateCanSee).
## Gender of family members and accounts (25-12-2026, change 033)
`genderId` (dbo.Gender: 1 Male, 2 Female, 4 Others) is needed at every save. The model says `[Range(1, 255)]` with
"Choose the gender." (400, missing); TNS_SP_Users / TNS_SP_Invitations refuse a value not on the list (INVALID_INPUT, 400). Rows saved
before 033 have none (no `genderId` in the answer = "Not given yet") until their next save, which then asks for it.
| Method + path | Change |
|---|---|
| POST /api/education/users, PUT /api/education/users/{userId}, PUT /api/education/me | + multipart `genderId` (required; `StaffDetailsRequest.GenderId`) |
| POST /api/education/students/{studentId}/family, PUT .../family/{memberId} | + multipart `genderId` (required, new or changed; `FamilyMemberSaveRequest.GenderId`) |
| GET /api/education/users/{userId}, GET /api/education/me | + `genderId` |
| GET /api/education/students/{studentId}/family | members + `genderId` (a Gate Officer gets it too) |
A change of an account's gender is in its history (`gender`, by name). The names come from GET /api/education/lists (`genders`).

## Confirm invitations (25-12-2026, change 034)
A fifth Ceremony rule (`Events.ConfirmationsAllowed`, off at first, only while invitations are allowed). While it is on the rank
list is final: student create / update and a school's move to another constituency (results by the school) answer 409
`RANKS_FINAL`, and `registrationOpen` comes false in the lists and the dashboard. Admins then confirm each Selected student:
the API makes the PDF and mails it to whoever registered the student (TNS_SP_Invitations decides who; `NO_RECIPIENT` when nobody).

| Route | Who | What |
|---|---|---|
| POST /api/education/students/{studentId}/invitation/confirm | Developer, SuperAdmin, Admin (rate limit `upload`) | NEW. TNS_SP_Invitations `confirm-data` -> pass code (8 of `23456789ABCDEFGHJKMNPQRSTUVWXYZ`, crypto-random; an earlier try's is reused) -> every photo from storage (`PhotoStore.OpenAsync`; one unreadable -> 503 `STORAGE_UNAVAILABLE`, nothing sent) -> PDF (`Documents/InvitationPdf.cs`, QuestPDF) -> `MailOutbox.Pack(mail, pdf, "Invitation-{registerNo}.pdf")` -> TNS_SP_Invitations `confirm` (`PASS_CODE_TAKEN` -> a new code, at most 3 tries) -> `{status: 1}` "Sending the invitation to {name}..." + push `Changed {kind: "invitation"}`. Errors: 403 `FORBIDDEN`, 409 `INVITATIONS_CLOSED`, `CONFIRMATIONS_CLOSED`, `NOT_SELECTED`, `INVITATION_CONFIRMED`, `NO_RECIPIENT`, `CHANGED_BY_SOMEONE`. |
| POST /api/education/ceremonies/{id}/rules/code, PUT .../rules | Developer, SuperAdmin | + `confirmationsAllowed` (bool; sent with `maxFamily`; left out = kept). The code's intent gains `:0|1`. 400 `CONFIRMATIONS_NEED_INVITATIONS` when on while invitations end up off. |
| GET /api/education/lists, GET .../students/dashboard | everyone | `event.registrationOpen` = the effective one (false while the rule is on) + `event.confirmationsAllowed` |
| GET /api/education/ceremonies | Developer, SuperAdmin | + `confirmationsAllowed, confirmationsChangedByName, confirmationsChangedAt` (`registrationOpen` = the stored setting) |
| GET /api/education/students/results?standard= | as before | + `canConfirm` (this person may click Confirm invitation now), `event.confirmationsAllowed` |
| GET /api/education/students/results/{constituencyId}?standard= | as before | rows + `invitationStatus` (1 sending, 2 confirmed, 3 not sent; missing = not confirmed) |
| GET /api/education/students/attendance?standard= | as before | rows + `invitationStatus`, `passCode` (only once sent) |
| GET /api/education/students/{id}/family | as before | + `confirmation {status, passCode (status 2), confirmedAt, confirmedByName, toName, toRoleId, sentAt}`; a confirmed student: `canEdit` 0, save / remove 409 `INVITATION_CONFIRMED` |

The mail (`EmailTemplates.InvitationConfirmed`, template `invitation_confirmed`) carries the pass code, the student, who comes and
the gate rules; the PDF is one A4 page (pass code, student + photo, rank, family cards with photo, relation, gender, Aadhaar
XXXX XXXX 1234; no phone numbers). The PDF is stored encrypted in `MailOutbox.Attachment` (DataCrypto) and wiped once sent.
The mail sender claims without the bytes, fetches them (`TNS_SP_MailOutbox attachment`) when sending, and sends them as a Brevo
`attachment`. When the mail is sent (confirmation 2) or given up (3) it pushes `Changed {kind: "invitation"}` itself.

## Family e-mail + the invitation PDF (25-12-2026, change 035)
One family member's e-mail per family (`FamilyMembers.Email`), checked with a 6-digit code mailed to it. Confirm invitation
needs it and sends two mails with the same PDF (the registrar's and the family's); the status is 2 only once both have gone, 3
when either was given up (a try again re-sends only that one). Once confirmed, the PDF can be downloaded again.

| Route | Who | What |
|---|---|---|
| POST /api/education/students/{studentId}/family/email-code | every role (the procedure decides; rate limit `login`) | NEW. Body `{email, memberId?, name?}`. `MailMonitor.CanSendAsync` (else 503 `MAIL_UNAVAILABLE`) -> a code (`AuthService.NewCode`), fingerprint `crypto.CodeHash(challengeId, code + ":" + email)` -> mail `EmailTemplates.FamilyEmailCode` -> TNS_SP_Invitations `email-code` -> `{challengeId, minutes, maxTries}` "We've e-mailed a 6-digit code to ma**@...". Errors: 409 `FAMILY_EMAIL_ONE`, `INVITATIONS_CLOSED`, `NOT_SELECTED`, `INVITATION_CONFIRMED`; 429 `AUTH_CODE_LIMIT` (per family an hour); 400 `INVALID_INPUT`. |
| POST /api/education/students/{studentId}/family/email-code/verify | every role (rate limit `login`) | NEW (25-12-2026, the Verify button). Body `{email, challengeId, code}`. TNS_SP_Auth `code-check` with the address-bound fingerprint (wrong tries count), the code must be this person's `family-email` code -> "E-mail verified. Press Save changes to keep it." Nothing is saved; the save checks the code again (a proven code stays right, no try counted) and TNS_SP_Invitations uses it up within 30 minutes. Errors: 400 `AUTH_CODE_WRONG` (tries left), `AUTH_CODE_EXPIRED`, `AUTH_CODE_LOCKED`, `FAMILY_EMAIL_CODE_INVALID`. |
| POST / PUT /api/education/students/{studentId}/family[/{memberId}] | as before | + form fields `email` (ALWAYS sent; empty = none: a save without it removes the e-mail), `emailChallengeId`, `emailCode` (a new or changed address). The code is proven first (TNS_SP_Auth `code-check`: 400 `AUTH_CODE_WRONG` with the tries left; `FAMILY_EMAIL_CODE_INVALID` when it is gone or not this person's / address's), before any photo is stored; TNS_SP_Invitations uses it up. |
| GET /api/education/students/{studentId}/family | as before | members + `email` (not for the Gate Officer); `confirmation` + `toMailStatus`, `familyName`, `familyEmail` (not for the Gate Officer), `familyMailStatus` (1 sending, 2 sent, 3 not sent) |
| POST /api/education/students/{studentId}/invitation/confirm | as before | 409 `FAMILY_EMAIL_REQUIRED` without the family's e-mail. Two mails: `EmailTemplates.InvitationConfirmed` (the family list, the PDF card, "the family got its own copy") + `InvitationForFamily`, both with `Invitation-{registerNo}.pdf`. Message "Sending the invitation to {staff} and {family member}...". |
| GET /api/education/students/{studentId}/invitation/pdf | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `upload`) | NEW. TNS_SP_Invitations `pdf-data` (whoever may see the student; Gate Officer 403) -> the photos -> `InvitationPdf.Build` with the stored pass code and confirmation time -> `application/pdf`, `Invitation-{registerNo}.pdf`, `Cache-Control: no-store`; audit `invitation.downloaded`. Errors: 409 `INVITATION_NOT_CONFIRMED` (before both mails went), `INVITATIONS_CLOSED`, `NOT_SELECTED`; 404; 503 `STORAGE_UNAVAILABLE`. |
| GET /api/education/students/results/{constituencyId}?standard= | as before | rows + `familyEmail` (bool: Confirm invitation is possible) |
| GET /api/education/students/results?standard= | as before | [25-12-2026] change 037: + `resendsPerDay` (Settings `InvitationResendsPerDay`, 3 when missing): the Send again question says it. |
| POST /api/education/students/{studentId}/invitation/resend | Developer, SuperAdmin, Admin (rate limit `upload`) | NEW (25-12-2026, change 036). The same path as confirm (`SendInvitationAsync`) with `resend: true`: TNS_SP_Invitations `confirm-data` -> a NEW PDF from what is saved now with the STORED pass code -> `confirm` queues both mails again ("Updated invitation: ...", an "updated copy" note first) -> status 1, then 2 once both went; audit `invitation.resent`. Errors: 409 `INVITATION_NOT_SENT` (before both mails of the last send went), 429 `RESEND_LIMIT` (Settings `InvitationResendsPerDay` times in 24 hours per student, default 3; change 037), `CHANGED_BY_SOMEONE`, and confirm's rules (`INVITATIONS_CLOSED`, `CONFIRMATIONS_CLOSED`, `NOT_SELECTED`, `FAMILY_EMAIL_REQUIRED`, `NO_RECIPIENT`). |

Fonts: QuestPDF 2026.9 uses no fonts of the computer. Noto Sans Tamil (Regular, Bold) is embedded in the API
(`Domains/Education/Documents/Fonts`, OFL) and registered once with Lato; the fix for the first 500 on confirm.
[25-12-2026] Every page starts with the app's own header (`InvitationPdf.AppHeader`): the emblem and the Chief Minister's photo
(`Documents/Images`, embedded, loaded once) and the title in Bruno Ace SC (`Documents/Fonts`). The pass code is unique for good:
`UX_InvitationConfirmations_Pass` over all confirmations (never deleted) -> `PASS_CODE_TAKEN` -> the API draws a new code (3 tries).

## School staff invitations + Selected schools (25-12-2026, change 038)
A school is Selected while one of its students ranks 1 to 3 (`TNS_FN_SelectedSchools`, worked out on every call). Only then can
its staff come: the school's Staff login (ticked, needs photo + Aadhaar) and new members (as family members: designation, one
code-checked e-mail per school), at most `Events.MaxStaffPerSchool` (Settings > Ceremony rules, 1-10, default 2), the Staff login
counted when ticked. One invitation per school: one PDF, one pass code (`dbo.PassCodes` keeps codes unique across students and
staff), the same confirm / pdf / resend path as students. `CeremonyControllerBase` holds what both controllers share (e-mail code
send / verify, person save / remove with photos, pass-code retries, live push); the students' routes and answers are unchanged.
Live push: `changed` kind `staff` {schoolId, constituencyId} (the school lists, staff drawers, the staff attendance list).

| Route | Who | What |
|---|---|---|
| POST /api/education/schools/list | Developer, SuperAdmin, Admin, Coordinator, **Staff** | TNS_SP_Schools list: + filter `{field:"selected", value:"true"}`, sort `selected`; rows + `selected` (Selected students, 0 = not), `staffComing`, `staffInvitationStatus`; + `counts {all, selected}` (the constituency filter + the person's area, the search left out). Staff: their own school only. |
| GET /api/education/schools/{id} | + **Staff** (own school) | + `selected`, `staffComing`, `staffInvitationStatus`. Changes stay Developer / SuperAdmin / Admin / Coordinator. |
| GET /api/education/schools/{schoolId}/staff | every role (TNS_SP_SchoolStaff decides; Gate Officer only for a Selected school, no phones / e-mails) | TNS_SP_SchoolStaff list: school, selected, selectedStudents, maxStaff, canEdit, invitationsAllowed, confirmationsAllowed, canConfirm, resendsPerDay, login {userId, name, genderId, phone, email, photoFileId, aadhaarLast4, coming, markedBy/At}, members, confirmation. |
| PUT /api/education/schools/{schoolId}/staff/login | Developer, SuperAdmin, Admin, Coordinator, Staff | Body `{coming}`. 409 `NO_STAFF_LOGIN`, `STAFF_LOGIN_INCOMPLETE` (no photo / Aadhaar), `STAFF_LIMIT`, `SCHOOL_NOT_SELECTED`, `STAFF_CONFIRMED`, `INVITATIONS_CLOSED`. |
| POST / PUT /api/education/schools/{schoolId}/staff[/{memberId}] | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `upload`) | multipart: name, designationId, genderId, phone, aadhaar (encrypted, AES-GCM), rowVer, email (always; "" = none), emailChallengeId, emailCode, photo + photoSmall (folder `education/school-staff/photos/`). 409 `STAFF_LIMIT`, `STAFF_AADHAAR_TAKEN`, `STAFF_AADHAAR_LOGIN`, `STAFF_EMAIL_ONE`; 400 `STAFF_EMAIL_CODE_INVALID`; `CHANGED_BY_SOMEONE`. |
| DELETE /api/education/schools/{schoolId}/staff/{memberId} | Developer, SuperAdmin, Admin, Coordinator, Staff | Removes the member and its photos. |
| POST /api/education/schools/{schoolId}/staff/email-code (+ /verify) | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `login`) | As the family e-mail code: MailCodes purpose `staff-email` (Intent = schoolId), the code bound to the address. |
| POST /api/education/schools/{schoolId}/staff/invitation/confirm | Developer, SuperAdmin, Admin (rate limit `upload`) | TNS_SP_SchoolStaff confirm-data -> the staff PDF (`InvitationPdf.BuildStaff`) -> confirm (pass code; `PASS_CODE_TAKEN` -> 3 tries) -> two mails: "School staff invitation: <school>" to the Staff login (else the Coordinator) + "Your ceremony staff invitation: <school>" to the new member. 409 `STAFF_NONE`, `STAFF_EMAIL_REQUIRED` (26-12-2026, change 039: only while the Staff login does not come, and only at the first confirm; with the login coming and no member e-mail, one mail to the Staff login, `memberTo` null), `CONFIRMATIONS_CLOSED`. Audit `staff_invitation.confirmed`. |
| POST /api/education/schools/{schoolId}/staff/invitation/resend | Developer, SuperAdmin, Admin (rate limit `upload`) | A new PDF, the same pass code, "Updated staff invitation: <school>"; 409 `INVITATION_NOT_SENT`, 429 `RESEND_LIMIT` (Settings `InvitationResendsPerDay`). Audit `staff_invitation.resent`. |
| GET /api/education/schools/{schoolId}/staff/invitation/pdf | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `upload`, no-store) | `Staff-invitation-{schoolCode}.pdf` once both mails went (`INVITATION_NOT_CONFIRMED`). Audit `staff_invitation.downloaded`. |
| GET /api/education/staff-attendance | Developer, SuperAdmin, Admin, GateOfficer | One row per Selected school: school, constituency, district, selectedStudents, people, invitationStatus, passCode; summary {schools, people, confirmed}. |
| GET /api/education/staff-results | Developer, SuperAdmin, Admin, Coordinator | [26-12-2026] NEW (change 040), the Results page's School staff tab. TNS_SP_SchoolStaff `results` (never kept): `{event, role, canConfirm, resendsPerDay, summary {constituencies, schools, people, confirmed}, rows [{id, number, name, districtName, stateCode, schools, people, confirmed, items [{schoolId, schoolCode, schoolName, selectedStudents, people, loginComing, loginName, members, memberEmail, invitationStatus}]}]}`; a Coordinator gets their constituency only. Confirm / Send again / PDF: the `staff/invitation/*` routes above. 403 for Staff and the Gate Officer. |
| POST /api/education/ceremonies/{eventId}/rules/code + PUT /api/education/ceremonies/{eventId}/rules | Developer, SuperAdmin | + `maxStaff` (1-10); the mailed code covers it (intent's 6th part); 409 `STAFF_LIMIT_BELOW` when a school already has more. |

## The coordinator's check of each registration (26-12-2026, change 041)
A registration by Staff is Pending (status 3) until checked: approve -> Submitted (2); reject with a reason -> Rejected (5, back
with the school's Staff, whose save sends it again -> 3). A save by Developer / SuperAdmin / Admin / Coordinator is Submitted at
once (approved by them). Only Submitted students are ranked and counted (ranks, Selected, Results, invitations, the dashboard).
Pop-ups: `CeremonyControllerBase.Tell` -> `NotifyUserAsync` to each id in the procedure's `notifyUserIds` (`student.pending` to the
Coordinator(s) of the student's place, `student.approved` / `student.rejected` to the school's Staff login); live only, never
stored. Every save and review also sends the usual `changed` push of kind `students` (lists, panels, dashboard, Results).

| Route | Who | What |
|---|---|---|
| POST /api/education/students/{studentId}/review | Developer, SuperAdmin, Admin, Coordinator | NEW. Body `{approve, reason?, rowVer}` (reason 5-300 letters for a reject; rowVer = the one opened). TNS_SP_Students `review` -> `{studentId, status}` + "Approved: it now counts in the ranks." / "Rejected: it is back with the school's staff for correction."; audit `student.approved` / `student.rejected`. Errors: 403 (Staff, Gate Officer), 404 (outside the area), 409 `CHANGED_BY_SOMEONE`, 409 `STUDENT_NOT_PENDING`, 400 `REASON_REQUIRED`, 409 `RANKS_FINAL`. |
| POST /api/education/students, PUT /api/education/students/{studentId} | as before | The answer + `status` (2 or 3); for 3 the message is "Registered. It now waits for the coordinator's check." / "Saved. It waits for the coordinator's check."; 409 `STUDENT_LOCKED` = a Staff login changing a Submitted student. |
| POST /api/education/students/list | as before | Rows + `statusReason, reviewedByName, reviewedByRoleId, reviewedAt`; filter `status` 2 / 3 / 5 (the page's tabs); + `counts {submitted, pending, rejected}` for the same area, standard and constituency (not the search). |
| GET /api/education/students/{studentId} | as before | + `statusReason, reviewedByName, reviewedByRoleId, reviewedAt, canEdit, canReview`. |
| POST .../ceremonies/{eventId}/rules/code + PUT .../rules | Developer, SuperAdmin | 409 `STUDENTS_PENDING` when Confirm invitations goes on while any registration is Pending (checked before the code is mailed). |

## Invitation confirmed / pending on Results + confirmed-only attendance (26-12-2026, changes 042 + 043)
No new route. The Results page filters the Selected students (and schools) by their final invitation: confirmed = status 2
(both mails went), pending = every other Selected one. The Ceremony attendance list gets confirmed invitations only (owner:
"Only confirmed invitation data should be available in this menu not pending ones").

| Route | Who | What |
|---|---|---|
| GET /api/education/students/results?standard= | as before | [042] `summary.confirmed` and `rows[].confirmed`: the Selected students of that standard (per constituency) whose invitation is confirmed; pending = `selected - confirmed`. The constituency route is unchanged (`invitationStatus` per student). |
| GET /api/education/students/attendance?standard= | as before | [043] rows and summary count confirmed invitations only (status 2); every row has `passCode`. The constituency order still follows every Selected student's best. |
| GET /api/education/staff-attendance | as before | [043] only the Selected schools whose staff invitation is confirmed; `summary.confirmed` = `summary.schools`; every row has `passCode`. `staff-results` still lists every Selected school. |

Kept answers: `EducationRegistryRepository.KeptAsync` (Results overview + constituency, 60 s per person) now keys on
`IRealtimeNotifier.Changes`, a counter raised by every `ChangedAsync` push (a save, a rule change, the mail sender's "sent"),
so a pushed change is never answered from an older copy (before: a sent invitation could show "Sending..." for up to 60 s).

## Live attendance at the ceremony gate (26-12-2026, change 044)
NEW `EducationAttendanceController`, route `api/education/attendance` (Developer, SuperAdmin, Admin, GateOfficer; others 403).
Procedure `TNS_SP_Attendance`; never kept (every gate sees the newest marks). Only the people of confirmed invitations
(a Selected student + family members, a Selected school's coming staff); no phones or e-mails in any answer.

| Route | Who | What |
|---|---|---|
| GET /api/education/attendance/board | as above | `{ event {id, year, title}, categories [{category 10 \| 12 \| 0, people, present, groups, arrived}], lastCheck? {at, byName} }`. A category with nobody expected is left out; absent = people - present; arrived = a student group whose student is in / a school with anyone in. |
| GET /api/education/attendance/people?category=10\|12\|0&present=true\|false | as above | `{ category, present, rows [{groupKind, groupId, personKind, personId, name, photoFileId, genderId, role, groupName, groupCode, constituencyNumber, constituencyName, passCode, present, markedByName, markedAt}] }`: one row per person; present = newest first, absent = by constituency, group, person. Another category: 400 `INVALID_INPUT`. |
| GET /api/education/attendance/students/{studentId}, .../schools/{schoolId} | as above | `{ groupKind, groupId, token, people [{kind 1 student \| 2 family \| 3 staff, id, userId?, present, markedByName?, markedAt?}] }`; token = the group's version ("0" before the first save). 404 `NOT_FOUND`: not a confirmed invitation of the current ceremony. |
| POST /api/education/attendance/students/{studentId}, .../schools/{schoolId} | as above | Body `{ token, people [{kind, id, present}] }` (1-60 people: the WHOLE group). `{ groupKind, groupId, token, people, present, changed, schoolId, constituencyId }` + message "Attendance saved: everyone is in." / "Attendance saved: N of M checked in.". 409 `ATTENDANCE_CHANGED` = another gate saved this group since the token was read, or the list is not the group's people now (nothing saved). 400 `INVALID_INPUT` = a person twice, a value missing. |
| GET /api/education/students/attendance?standard=, GET /api/education/staff-attendance | as before | [044] rows + `present` (checked in of 1 + family / of people), `summary.present`. |

Live push: `changed` kind `attendance` {schoolId, constituencyId}, only when a save changed something. The app reloads the
board, the gate lists, the attendance lists and an open group within ~1 s; it is never skipped as "their own save" (one gate
login may be open at two gates). Consistency: the token is checked again inside the procedure under UPDLOCK + HOLDLOCK on the
group, and the table keys (one row per person) turn any race into `ATTENDANCE_CHANGED` too.

## Check-in at the gate is a rule (26-12-2026, change 045)
Owner: check-in only while a Developer or Super Admin has switched it on in Settings (Ceremony rules), with the mailed code like
the other rules; not by date. Off at first.

| Route | Who | What |
|---|---|---|
| POST /api/education/ceremonies/{eventId}/rules/code + PUT .../rules | Developer, SuperAdmin | + `attendanceAllowed` (bool; sent with `maxStaff`; left out = kept). The code's intent gains `:0\|1` (7th part); the code mail and the notice mail say "check-in at the ceremony gate on / off". |
| GET /api/education/ceremonies (event-list) | Developer, SuperAdmin | + `attendanceAllowed`, `attendanceChangedByName`, `attendanceChangedAt`. |
| GET /api/education/attendance/board | as 044 | `event` + `attendanceAllowed`. |
| GET /api/education/attendance/students/{id}, .../schools/{id} | as 044 | + `allowed` (the app shows the marks as text, no ticks, no Save, while false). |
| POST /api/education/attendance/students/{id}, .../schools/{id} | as 044 | 409 `ATTENDANCE_OFF` while the rule is off: nothing saved ("Check-in at the gate is switched off, so nothing was saved. A Developer or Super Admin can switch it on in Settings (Ceremony rules)."). The rule is read again inside the save under a shared lock, so a switch-off waits for a save in progress and no save slips through after it. |

The switch pushes `changed` kind `ceremony` (as every rule): every open page reloads, so the gate pages follow at once.

## Previous ceremonies (27-12-2026, change 050)
Owner: a menu for each closed ceremony's registered students and final ranks; "this menu only for developer role only right now, in the future we may give access to the super admin"; "only students data is enough for the FE view". A close keeps the ceremony's final ranks (dbo.CeremonyResults, written by TNS_SP_Lists event-status; a reopen removes them), so every answer about a closed ceremony is that kept list.

| Route | Who | What |
|---|---|---|
| GET /api/education/students/past-results | Developer | TNS_SP_Results ceremonies: the closed ceremonies, newest first `[{ id, year, title, rankingOption, closedAt, closedByName, closedByRoleId }]`. |
| GET /api/education/students/past-results/{eventId}?standard=10\|12 | Developer | TNS_SP_Results overview of that closed ceremony (the Results overview's answer, `canConfirm` false). Unknown or not closed: 404 NOT_FOUND; another standard: INVALID_INPUT. |
| GET /api/education/students/past-results/{eventId}/{constituencyId}?standard= | Developer | TNS_SP_Results constituency of that closed ceremony: its ranked students, as Results (the app shows no invitation or profile). |

Not kept by the API: each answer is read when asked (the page keeps it 5 minutes and reloads on the `ceremony` push of a close or reopen). `[PermissionAccess(Roles.Developer)]` on each action; TNS_SP_Results refuses any other role (FORBIDDEN) whatever the API does. Super Admin later: the three attributes, TNS_SP_Results's role check and the app's menu + route. Every other route about a closed ceremony (Results, the dashboard, the gate, the PDFs, a student's rank) now reads the kept list too; none of them changed.

## Sign-in history delete (27-12-2026, change 051)
Owner: "Need to implement special feature for developer role only in the setting page at the bottom as follows: -need to delete all the "Your sign-ins" history data of all the users to clear the storage place whenever needed so make it accessible through FE and before it does work need to verify users through passcode as usual." Settings' last card, the Developer only: deletes the ended sign-ins of every account (dbo.UserSessions; the "Your sign-ins" lists), never the ones in use or today's.

| Route | Who | What |
|---|---|---|
| GET /api/education/settings/sign-ins | Developer | TNS_SP_Lists signins-summary `{ signIns, rows, kept, oldest, newest, lastClear: { at, byName, signIns } }`: what a delete would take (sign-ins, their rows), the sign-ins always kept, the last delete. |
| POST /api/education/settings/sign-ins/code | Developer | The summary first: nothing to delete -> 409 `SIGNINS_NONE`, no mail. Then TNS_SP_Auth code-create (purpose `settings`, intent `signins-clear`, never resent) and the mail "Your code to delete the sign-in history" -> `{challengeId, minutes, maxTries}` "We've e-mailed you a 6-digit code." |
| POST /api/education/settings/sign-ins/clear | Developer | `{challengeId, code}` (SettingsCodeRequest): TNS_SP_Auth code-check (wrong tries count; the caller's own `settings` code), then TNS_SP_Lists signins-clear: uses the code up (checked in the last 15 minutes) and writes the audit line in one step, then deletes in batches of 1000 -> `{signIns, rows, kept}` "N sign-ins deleted. Sign-ins still in use and today's are kept." + push `Changed {kind: "signins"}` (every open sign-ins list reloads). |

Kept: every sign-in with a row in use and every sign-in an open connection, or one ended today (India time, as TNS_SP_Connections), points to; sign-ins started after the count are never touched. `[PermissionAccess(Roles.Developer)]` on each action; TNS_SP_Auth and TNS_SP_Lists refuse any other role whatever the API does. Not kept by the API: each answer is read when asked. The audit log gets `signins.cleared` (Entity `sign-ins`, the counts); its `signed_in` lines stay. SIGNINS_NONE: "There is no sign-in history to delete right now. Only sign-ins still in use and today's are left, and those are always kept."

## Accounts per role (27-12-2026, change 052)
Owner: "Aim is to control the each roles count to max through settings page. Like Super Admin should be 1 account(right now) but in future it may be increased so like wise for each roles: Super Admin, admin,coordinator,staff,gate officer This configuration will be controlled by Developer account only." + "staff will have only one login per school, no change just fixed but give control to increase in the future for all the roles through developer settings page." Settings > Accounts per role, the Developer only: the most SWITCHED-ON accounts of each role. The Developer (one) and the Staff login (one per school) stay fixed.

| Route | Who | What |
|---|---|---|
| GET /api/education/settings/role-limits | Developer | TNS_SP_Lists role-limits `{ superAdmins: {max, now}, admins: {max, now}, coordinators: {max, now}, gateOfficers: {max, now}, staffLogins, lastChange?: {at, byName} }`: max 0 = no limit (Admins, Gate Officers); coordinators.now = the most in one constituency. |
| POST /api/education/settings/role-limits/code | Developer | `{superAdmins 1-10, admins 0-999, coordinators 1-10, gateOfficers 0-999}` (RoleLimitsRequest): TNS_SP_Lists role-limits-check first (nothing to change -> `INVALID_INPUT`; below the accounts switched on -> 409 `ROLE_LIMIT_BELOW`; no mail), then TNS_SP_Auth code-create (purpose `settings`, intent `role-limits:sa:ad:co:go`) and the mail "Your code to change the accounts per role" (each change in words) -> `{challengeId, minutes, maxTries}`. |
| PUT /api/education/settings/role-limits | Developer | The 4 numbers + `{challengeId, code}` (RoleLimitsSaveRequest): TNS_SP_Auth code-check (the caller's own `settings` code), then TNS_SP_Lists role-limits-save (the same checks under the applock TNS_RoleLimits; the code is used up only for exactly these numbers; audit `roles.limits_changed`) -> "The accounts per role are saved." + push `changed` kind `roles` (every open Settings card and user form reloads). |

Every save that adds an account, gives a switched-on account a new role (or a Coordinator a new constituency) or switches one on is checked inside its transaction (TNS_INT_SP_RoleLimit): a full role -> 409 `ROLE_ALREADY_FILLED`, a full constituency -> 409 `AREA_ALREADY_FILLED` (both reworded: "as many switched-on accounts as allowed"). Lowering a number never switches anyone off. `[PermissionAccess(Roles.Developer)]` on each action; TNS_SP_Lists refuses any other role too.

## The menus per role (01-01-2027, change 054)
Owner: "need to store the navlinks based on the roles and roleid. so FE just fetching the api once" + "the user must be logged [out] from everywhere if the role's navlinks gets updated or changed. so through socket". TNS_SP_Navigation decides; EducationNavigationController.

| Route | Who | What |
|---|---|---|
| GET /api/education/navigation | anyone signed in | TNS_SP_Navigation menu `[{key, path, title, download}]`: my role's pages that are on, in menu order; download (change 063) = the page's Download button is on for my role. The app asks once per sign-in (push "navigation" reloads it). |
| GET /api/education/settings/navigation | Developer | TNS_SP_Navigation matrix `{roles:[{id,code,name}], pages:[{key,title,cells:[{roleId,isOn,isLocked,download}]}], lastChange, lastDownloadChange}`. No cell = not made for that role; no download (change 063) = no Download switch for that cell. |
| POST /api/education/settings/navigation/code | Developer | `{items:[{roleId 1-6, pageKey, isOn}]}` (NavigationRequest, 1-100). TNS_SP_Navigation check first (a locked cell, a cell not made for the role or nothing to change: INVALID_INPUT), then a 6-digit code mailed for exactly this change (intent nav:fingerprint). |
| PUT /api/education/settings/navigation | Developer | The items + `{challengeId, code}`. Saved (audit navigation.changed); every session of a changed role ends (not the Developer's): sockets closed with SESSION_ACCESS_CHANGED; push "navigation". Answers `{changed, signedOut}` only. |

[NavPage("key")] (NavigationAccess keeps TNS_SP_Navigation access; dropped on save, at most 5 minutes): FORBIDDEN when the page is off for the role, 503 when the database can't be read. On: attendance (EducationAttendanceController, students/attendance), users (EducationUsersController), constituencies (GET/POST/PUT constituencies), results (students/results/{id}, staff-results), previous-ceremonies (students/past-results*). It adds to [PermissionAccess], never widens it.

### The Download button per role and page (02-01-2027, change 063)
Owner: "i would like to control the download option through settings page of developer account. like navlink doing through
setting page. so configure the download option customizable to show to user based on the demand."

| Route | Who | What |
|---|---|---|
| POST /api/education/settings/navigation/downloads/code | Developer | `{items:[{roleId 1-6, pageKey, isOn}]}` (NavigationRequest; isOn = the page's Download). TNS_SP_Navigation download-check first (a switch that doesn't exist, e.g. the Dashboard or a page the role doesn't have, or nothing to change: INVALID_INPUT; a switch twice: DUPLICATE), then a 6-digit code mailed for exactly this change (EmailTemplates.DownloadsCode; intent nav: + its own fingerprint, so a menus code can't save it). |
| PUT /api/education/settings/navigation/downloads | Developer | The items + `{challengeId, code}`. download-save (audit downloads.changed); nobody is signed out; NavigationAccess forgotten; push "navigation" (every open app reloads its menu, so the buttons follow at once). Answers `{changed}`, "The downloads are saved." |

The switches live in dbo.RoleDownloadPages (34 at the start, all on; 35 since change 065: Staff on Students). The menu's `download` tells the app whether to show the
page's Download button (missing = off). POST /api/education/export/pdf refuses a switched-off page with 403 `DOWNLOAD_OFF`
("Downloading is switched off for this page. Please ask the Developer if you need it."): `NavigationAccess.CanDownloadAsync`
first (503 when it can't be read: fail closed), then `TNS_SP_Exports` log again.
(02-01-2027, owner: "when download option is being edited then respective change must be updated in the ui of user faster") The
app applies a "navigation" push at once (other live updates wait up to 3 seconds to bundle a burst): each open app asks for its
menu again right away, so a switched Download button appears or goes within a moment.

## The Add / change form's room per role (28-12-2026, change 053)
Owner: "Make sure this configuration settings counts must be integrated while creating new users in the user management page. Add the max indication and restrict the role selection if it has reached the max limit of the respective role."

| Route | Who | What |
|---|---|---|
| GET /api/education/users/role-room | Developer, Super Admin, Admin, Coordinator (the controller's roles) | TNS_SP_Users role-room `{ roles: [{roleId, max, now?}], fullConstituencies?: [id] }`: only the roles the caller may give (create's rule); max 0 = no limit; no `now` for the Coordinator and the Staff login (they count per place); fullConstituencies (those who may add a Coordinator) = the constituencies at their Coordinator number. Read when the form opens, not kept; the save checks again. |

The form offers only roles with room (a full one is shown as text) and leaves full constituencies out. Several Coordinators per constituency need nothing more than a bigger `coordinators` number (6.19 of the DB notes: nothing assumes one).

## The ceremony's date, reporting time and venue (01-01-2027, change 055)
Owner: "through developer, SA we can add those details once the venue is confirmed ... through settings page by respective role earlier or inbetween ceremony data collection process"; 1a "yes" (needed before Confirm invitations), 1b "yes" (send the updated invitation to everyone). DB notes 6.21.

| Route | Who | What |
|---|---|---|
| POST /api/education/ceremonies | Developer, Super Admin | + `details` (above). GET ceremonies + `ceremonyDate, reportingTime, venueName, venueAddress, detailsChangedByName, detailsChangedAt, outdatedInvitations`; GET lists `event` + the four. |
| POST /api/education/ceremonies/{id}/rules/code, PUT .../rules | Developer, Super Admin | Confirm invitations on without all four: 409 `CEREMONY_DETAILS_NEEDED` (before any code is mailed). |
| POST /api/education/ceremonies/invitations/update | Developer, Super Admin | TNS_SP_Lists invitations-outdated, then InvitationSender sends each invitation that went at or before the last change again (TNS_SP_Invitations / TNS_SP_SchoolStaff confirm with `onlyOutdated`), one after another in the background; answers at once `{count}` + "Sending N updated invitations...". 409 `INVITATIONS_UPDATING` (already running), 409 `INVITATION_UP_TO_DATE` (none), 409 `CEREMONY_NOT_LIVE`. The end: notification `invitations-updated` to the caller + live updates "invitation", "staff". |
| POST /api/education/students/{studentId}/invitation/resend, POST /api/education/schools/{schoolId}/staff/invitation/resend | Developer, Super Admin, Admin | Unchanged routes (the steps now in InvitationSender). An out-of-date invitation is not counted toward `RESEND_LIMIT` (audit `invitation.updated` / `staff_invitation.updated`). The PDF and the four mails show the date, reporting time and venue. |

## The file check: Microsoft Defender checks every upload (01-01-2027, Group 1 point 3)
Owner: "Ok as to be safe and secure based on your wish" (refuse uploads when the check can't run). Common/Storage/FileScanner.cs, called by PhotoStore for every photo (both copies), mark sheet and Aadhaar proof (before encryption), after the file's own rules and before the daily count and the upload. AMSI in memory (amsi.dll from System32 only); the proof: Microsoft's AMSI test text must be found at start-up, then before an upload once 6 hours old, every 5 minutes while off.

| Route | Who | What |
|---|---|---|
| GET /api/files/safety | Administrators (everyone signed in, in Development) | `{state: checking \| connected \| problem \| off, problem, checkedAt, refused, lastRefusedAt}` for the avatar menu's "File check". No file names, no people. |
| every upload route (students, family, staff, users, profile, photo) | as before | + 422 `FILE_UNSAFE` (a threat; logged with user and folder, never the file) and 503 `FILE_CHECK_UNAVAILABLE` (the check is off or didn't answer: nothing saved). |

## Student Aadhaar proof + address check (01-01-2027, change 056)
Owner: "aadhar must be verified during initial registeration"; "all must be mandatory before approving the form".

| Route | Who | What |
|---|---|---|
| POST /api/education/students, PUT /api/education/students/{id} | every role | + multipart `aadhaarProof` (a JPG / PNG / WebP photo or a PDF, at most 2 MB, no password-locked PDF: `ProofRules`) and `addressChecked` (bool). Create without it: `AADHAAR_PROOF_REQUIRED` before anything is stored; an update of a student with none saved: the same from TNS_SP_Students. The file check, then encrypted (`PhotoStore.SaveSecretAsync`), stored under `education/students/aadhaar/`, Files kind 6. 400 `ADDRESS_CHECK_NEEDED` when an approver's save leaves the student Submitted and it is new, never checked, has a new proof or its address changed. A replaced proof is removed from storage after the save. Request limit: `PdfRules.MaxRequestBytes` + 2 MB. |
| POST /api/education/students/{studentId}/review | Developer, SuperAdmin, Admin, Coordinator | + `addressChecked` (bool). Approve: 409 `AADHAAR_PROOF_MISSING` (no proof), 400 `ADDRESS_CHECK_NEEDED` (no tick); an approve stamps who checked, a reject clears it. |
| GET /api/education/students/{studentId} | every role (own area) | + `aadhaarProofFileId, aadhaarProofType ('pdf' \| 'photo'), aadhaarProofAt, addressCheckedByName, addressCheckedByRoleId, addressCheckedAt` |
| GET /api/education/files/{fileId} | whoever may see the student | kind 6: decrypted, `Cache-Control: no-store`; TNS_SP_Files logs `student_aadhaar_proof.opened`; anyone else 404 `FILE_NOT_FOUND`. |

## A student who can't come + the next in rank (01-01-2027, change 057)
Owner: "If a Selected student does not come, the next in rank is invited"; "right now invite all of the same rank holders". All four: Developer, SuperAdmin, Admin; TNS_SP_Selection; only while the student's ceremony is live and current with invitations allowed and Confirm invitations on. Each change pushes live kinds `students` and `invitation`.

| Route | What |
|---|---|
| POST /api/education/students/{id}/cant-come | Body `{reason}` (5-300 letters, else 400 `CANT_COME_REASON`). Reads `cant-come-data`; when the invitation went or is going, queues "Invitation cancelled" (`invitation_cancelled`) to the person who got it and `invitation_cancelled_family` to the family's checked e-mail, inside the same transaction; otherwise a pop-up `selection.cant_come` to the school's Staff and the Coordinators. 409 `CANT_COME_ALREADY`, `NOT_SELECTED`, `ALREADY_CHECKED_IN`, `CHANGED_BY_SOMEONE` (the recipients changed meanwhile). |
| POST /api/education/students/{id}/cant-come/undo | 409 `CANT_COME_MISSING`, `REPLACEMENT_DONE`. The message says to use Send again when the invitation had gone. |
| GET /api/education/students/{id}/next-rank | `{rank, standard, constituency, students[{studentId, name, registerNo, total, photoFileId, schoolCode, schoolName}]}`. 409 `CANT_COME_MISSING`, `REPLACEMENT_DONE`, `NO_NEXT_RANK`. |
| POST /api/education/students/{id}/next-rank | Invites every student of that rank in this one's place; pop-up `selection.invited_next` to their schools' Staff and the Coordinators. Same refusals. |
| GET /api/education/students/{id} | + `cantCome {reason, byName, byRoleId, at} \| null`, `inPlaceOf {studentId, name, byName, byRoleId, at} \| null`, `replacedBy [{studentId, name}]`, `canChangeSelection` |
| GET /api/education/students/results/{constituencyId}?standard= | rows + `cantCome`, `inPlaceOfName`; `selected` = rank 1-3 or in place, not can't come |
| PUT /api/education/ceremonies/{eventId}/rules (+ rules/code) | Confirm invitations off while the ceremony has such changes: 409 `SELECTION_CHANGED` |

## Health per domain, the theme with the account, the Gate Officer's rule, no old dashboard (02-01-2027, change 058)
- Health: `/health` (the server) and `/health/{domain}` (that domain's database), above.
- Theme: `PUT /api/education/me/theme`, above. The app keeps nothing in localStorage; sessionStorage holds only the tab key.
- [02-01-2027] (owner: faster theme) `SessionInfo.theme` is filled again in `GET /api/auth/session` and in the signed-in step
  (`next: "done"`): Common `ISessionThemeSource`, one per domain (keyed, like `IMailTitleSource`); Education's is
  EducationUsersRepository (TNS_SP_Users `me`, its `theme` only). Any problem = `null` (the profile brings it later).
  Refresh answers stay `null`, so a theme change still being saved is never undone.
- Gate Officer (database only, no route changed): `TNS_FN_GateCanSee` (students) and the new `TNS_FN_GateCanSeeSchool`
  (schools) let a Gate Officer open a family, the school staff and their photos only for a confirmed invitation (Status 2),
  as the attendance list; anything else answers 404 as a file or person they may not see. Other roles are unchanged.
- The old dashboard routes and their tables are gone (above).

## Deleting a past ceremony's personal data (02-01-2027, change 059, owner point 5)
Owner: delete after the ceremony is completed, once the higher authority approves, keeping only the ranking; 5a Developer and
Super Admin (only this deletion: clearing the sign-in history stays the Developer's); 5b the signed approval letter as a PDF;
5c kept: name, school, constituency, standard, total, rank (no marks per subject). `TNS_SP_CeremonyData` refuses any
other role (FORBIDDEN) whatever the API does.

| Route | What |
|---|---|
| GET /api/education/ceremonies/{eventId}/personal-data | `[PermissionAccess(Developer, SuperAdmin)]`. TNS_SP_CeremonyData purge-check -> `{eventId, year, title, closedAt, students, familyMembers, ceremonyStaff, files, kept}`. 404 `NOT_FOUND`, 409 `CEREMONY_NOT_CLOSED` (only Closed), 409 `CEREMONY_PURGED` (deleted or being deleted). |
| POST .../personal-data/code | The same checks, then a 6-digit code (purpose ceremony, intent `P:{eventId}`) -> `{challengeId, minutes, maxTries}` "We've e-mailed you a 6-digit code." 503 `MAIL_UNAVAILABLE`, 429 `AUTH_CODE_LIMIT`. |
| POST .../personal-data | Multipart `challengeId, code, letter` (Upload rate limit). The letter first (400 `APPROVAL_LETTER_REQUIRED` / `APPROVAL_LETTER_INVALID`: a PDF of 1 byte-2 MB / `APPROVAL_LETTER_LOCKED`: a password), then the code (mine, purpose ceremony; `AUTH_CODE_WRONG` with tries left, `AUTH_CODE_INVALID`), then purge-check; the letter is scanned and stored encrypted in Zoho `education/ceremonies/approvals/` (5 a day per person); purge-start (the code used up with intent `P:{eventId}`; a CeremonyPurges row, status 1; the letter's Files row, kind 7; audit `event.purge_started`; notice mails to the other Developers and Super Admins) -> "Deleting the personal data has started..." + push `Changed {kind: "ceremony"}`. A refusal after the upload removes the new file. |
| GET /api/education/files/{approvalFileId} | The letter (kind 7), decrypted: Developer and Super Admin only (else 404); audit `approval_letter.opened`. |
| GET /api/education/ceremonies | + `purgeStatus` (null, 1 being deleted, 2 deleted), `purgeByName, purgeByRoleId, purgeRequestedAt, purgedAt, approvalFileId, purgedStudents, purgedFamily, purgedStaff, purgedFiles`. Reopen of such a ceremony: 409 `CEREMONY_PURGED`. |
| GET /api/education/students/past-results | + `dataDeleted, dataDeletedAt`; the kept rows keep the name and school (CeremonyResults.StudentName, SchoolId). |

**CeremonyDataWorker** (`Domains/Education/CeremonyDataWorker.cs`, a hosted service): woken by the start (and at API start),
it runs TNS_SP_CeremonyData purge-running, then purge-step until done (attendance, selection, staff invitations, staff, students 500 at a
time, then the mails, codes and files no longer used; each step a short transaction), pushes `ceremony`, then storage-list
(100 at a time) -> `IFileStorage.DeleteAsync` (already gone = done) -> storage-done. On a failure it tries again after 15
minutes; otherwise it waits to be woken. Nothing asks for the status: the pages hear the push. Accounts, users' files, the
pass codes of other ceremonies and the audit log are not touched.

## Download as PDF (02-01-2027)
Owner: a Download on Students (Developer, Super Admin, Admin, Coordinator), Results (the open tab), Attendance, Profile, Previous
ceremonies, User management, Constituencies, Subjects and Schools: a preview first, then a PDF of exactly the rows the page shows
(its tab, search, column filters and sort), never cut between pages. The app gathers the rows with the page's own calls and the
API only draws them; every file is recorded (changes 061 + 062, below).

| Route | What |
|---|---|
| POST /api/education/export/pdf | `EducationExportController`, `[Authorize] [DomainAccess(Education)]`, the Upload rate limit (20 a minute per person), `RequestSizeLimit` 12 MB. Body `ExportRequest` {kind, title, subtitle, filters, summary, columns, rows or groups, sections} (Models/ExportModels.cs). Answer: `application/pdf` (`Cache-Control: no-store`), file name `<Title>-dd-MM-yyyy-HHmm.pdf` (India time). |

Rules, in this order:
1. `kind` names the page it comes from: students, results, attendance, previous (previous-ceremonies), users, constituencies,
   subjects, schools, profile. students: every role that has the page (02-01-2027, change 065; was Developer, Super Admin, Admin,
   Coordinator only).
2. That page must be on for the person's role (`NavigationAccess.AllowsAsync`, the menus per role, change 054): off = 403
   `FORBIDDEN`; the menu settings can't be read = 503 (it fails closed).
   (02-01-2027, change 063) The page's Download must be on for the role too (Settings > Downloads per role): off = 403
   `DOWNLOAD_OFF`; see "The Download button per role and page".
3. `ExportPdf.Check`: more than 20,000 rows = 413 `EXPORT_TOO_LARGE` ("This list is too long for one file (more than 20,000
   rows). Please narrow it with the search, a tab or a filter, then download again."); a row whose cells don't match the columns,
   a table without columns, nothing at all, or a cell over 1,000 letters = 400 `INVALID_INPUT`. Model limits: 14 columns, 2,000
   groups, 12 chips, 8 summary tiles, 12 detail groups of 40 fields.
4. `ExportPdf.Build` (Documents/ExportPdf.cs, QuestPDF, the invitation's fonts Lato + Noto Sans Tamil): A4, landscape past 6
   columns (or widths above 7.5); the app header on page 1, a slim running title after; the title band with the row count, the
   chips, the summary tiles, the detail groups (each kept whole), then the table: its header row repeats on every page, a row is
   never split, zebra rows, "\n" = a new line in a cell; a group's bar heads each page its rows run onto ("continued"). Empty = a
   "Nothing to show" box. Every page's footer: "Downloaded by <name> (<role>) on dd-MM-yyyy, h:mm am IST ... personal data: keep
   it safe" (the name and role from the sign-in, never from the body) + "Page x of y".

What each page sends (the app): Students, Schools, User management: every page of the server table (200 a call, in turn);
Constituencies, Subjects, Attendance: the client table's shown rows (`getShownRows`); Results / Previous ceremonies: each shown
constituency's students through the page's own cache, 3 at a time (a file of more than ~250 constituencies in one minute can meet
the general 300-a-minute limit: the plain `RATE_LIMITED` message, and Try again goes on from the cache); Profile: my details, my
last 10 changes and every sign-in (GET /api/education/me/sign-ins, 50 a call). Attendance carries the pass codes (02-01-2027,
owner: the gate team's paper backup; a chip on the file says to keep the print safe). The file itself is never kept on the server.

### The download record and the download history (02-01-2027, database changes 061 + 062)
Owner: "Keeping a record of who downloaded what ... you can implement" + "let developer and SA able to see the downloaded
history in their settings page".

| Route | What |
|---|---|
| POST /api/education/export/pdf | after `ExportPdf.Build` and before the file goes out: `TNS_SP_Exports` log {actorUserId (sign-in), kind, title, rows (`ExportPdf.RowCount`), chosen (the subtitle and the chips, first 400 letters), ipAddress}. The procedure checks again that the person is active, that the page is on for their role (RoleNavPages; 403 `FORBIDDEN`; change 065: no fixed students rule), then writes one AuditLog row `export.downloaded` (Entity export, EntityId = the page). Refused or the database unreachable = that error and no file (fail closed). Then the quiet live update `changed` {kind: "downloads"} (no details) to the Education pages. |
| GET /api/education/export/history | `[PermissionAccess(Developer, SuperAdmin)]`; query page (1-10000), pageSize (1-50, default 10), search (up to 60), pageKey (one of the 9 pages, else 400 `INVALID_INPUT`) -> `TNS_SP_Exports` list (Developer / Super Admin again, else 403). Answer `{rows: [{auditId, at, name, roleName, pageKey, pageTitle, title, rows, chosen, ipAddress}], total, page, pageSize}`, newest first; name = today's, roleName = the role at the download; search = the name, role, page, title, what was chosen, the address or the date as shown (dd-mm-yyyy). |

The app: Settings > Download history (`settings/DownloadHistory.tsx`, Developer and Super Admin), 10 a page, the search and a
page filter; a `downloads` push reloads an open history (only it asks again). Audit rows can't be changed or deleted.

## Mailed codes per kind (02-01-2027, change 066)

Owner: "all the levels of code must be configured cleanly to increase and decrease the options through settings page" +
"for this process no need code verification before applying changes".

| Route | Who | What |
|---|---|---|
| GET /api/education/settings/code-limits | Developer | TNS_SP_Lists code-limits `{kinds: [{purpose, perHour, minutes, maxWrongTries, updatedByName, updatedAt}]}`, one per kind: sign-in, reset, ceremony, settings, family-email, staff-email. |
| PUT /api/education/settings/code-limits | Developer | `{kinds: [{purpose, perHour 3-20, minutes 5-30, maxWrongTries 3-10}]}` (CodeLimitsRequest, 1-6 kinds; a number out of its range: 400 with its plain message, e.g. "Codes an hour: choose 3 to 20."). No mailed code. TNS_SP_Lists code-limits-save: 400 `INVALID_INPUT` for a kind twice, an unknown kind or nothing changing; one audit row `code-limit.changed` per changed kind (before / after). "Saved. New codes follow these numbers at once." Then the live update `changed` {kind: "lists"}: every open Settings page reloads the card. |
| POST /api/education/settings/codes-reset | Developer | (24-12-2026, change 026) CodesCountFrom = now: codes made before it count toward no hourly limit, of every kind. |

Each kind has its own hourly count: sign-in, reset, ceremony and settings codes per person; family-email per family and
staff-email per school (with change 018's rule: only codes whose mail could reach the person count). Every code route
answers `{challengeId, minutes, maxTries}` from its kind's row, and `AUTH_CODE_LIMIT` when that kind's hour is used up.
The app: Settings > Mailed codes (`settings/SettingsPage.tsx` MailedCodes, the Developer only).

## Sign-in length and data recovery (02-01-2027, changes 067-069)

Owner: "configure the session expiry minutes through settings page(dev only)" + "show that back up(data recovery
process is on) functionality is being started in the settings page of dev only and also make sure the minutes are
customizable through settings page by dev only ... show the status about this like data recovery is on batch in the
dev's setting page only".

Change 067 dropped the 17 bridge synonyms `dbo.TNS_0NN_SP_*` (change 060's old procedure names); the API already
calls only the new names.

**Sign-in length (068).** `dbo.Settings` `SessionMinutes` (5-480; 5 on this PC) comes with the account from
TNS_SP_Auth find / find-by-id / session-refresh (`sessionMinutes`, `Account.SessionMinutes`).
`JwtTokenService.Issue(..., sessionMinutes)` uses it when it is 5-480 and longer than
`Jwt:WarningBeforeExpiryMinutes`, else `Jwt:ExpiryMinutes` (now only the fallback). It counts from the next sign-in
or "Stay signed in" (`expiresAt` in the answer; the app's timer follows it). Saved with PUT settings/SessionMinutes.

**Data recovery (069).** Table `dbo.BackupRuns`, Settings `BackupOn` (0) and `BackupLogMinutes` (15), procedure
`dbo.TNS_SP_Backup` (`WITH EXECUTE AS OWNER`: it backs up and switches the recovery model; the database must belong
to a login, here `sa`: DEPLOYMENT_GUIDE.txt section 6).

| Route | Who | What |
|---|---|---|
| GET /api/education/settings/backup | Developer | TNS_SP_Backup status `{isOn, logMinutes, recovery, folder, changedAt, changedByName, lastFull, lastLog, problem}` (`lastFull` / `lastLog`: `{at, file}`; `problem`: `{at, kind}` when the newest run failed). Anyone else: 403. |
| PUT /api/education/settings/backup | Developer | `{on: true/false}` (BackupSwitchRequest; missing: 400 "Choose on or off."). No mailed code (the page asks first). TNS_SP_Backup switch: on = `ALTER DATABASE CURRENT SET RECOVERY FULL`, off = SIMPLE; audit `backup.on` / `backup.off`. "Data recovery is on. The first full backup starts now." / "Data recovery is off. No more backups are made." The worker plans again at once; live update `changed` {kind: "backup"} (no `by`: the Developer's other tabs follow too). |

`BackupWorker` (hosted service, `Domains/Education/BackupWorker.cs`): asks TNS_SP_Backup plan, sleeps until the next
backup is due (no timer while off), then run: a full backup at the switch-on and at the next 01:00 India time after the
last full one, a log backup `BackupLogMinutes` after the newer of the last full / log. run turns a log backup into a
full one when there is no full one since the switch-on, the newest run failed or the recovery model is not FULL; it
skips while off, while another run holds the lock, or the same kind within 60 s. A failed BACKUP is recorded (Problem)
and tried again after 5 minutes. Files in the SQL Server's default backup folder: `<db>_full_<Mon..Sun>.bak` (INIT)
and `<db>_log_<Mon..Sun>.trn` (INIT on the day's first log backup), so 7 days are kept with no deletes; a full run
trims BackupRuns rows older than 30 days. After each run: live update `changed` {kind: "backup"} (it does not count as
a data change for the cached lists). PUT settings/BackupLogMinutes wakes the worker too. Restore steps:
DEPLOYMENT_GUIDE.txt A9. The app: Settings > Data recovery and Sign-in length, and the "Data recovery on / check / off"
badge in the page title (`settings/SettingsPage.tsx`, the Developer only).
