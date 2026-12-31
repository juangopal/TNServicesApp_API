# TNServicesApp API

.NET 10, ADO.NET and stored procedures. The JWT lives in an HttpOnly cookie. Also uses SignalR, Brevo and Zoho Catalyst Stratus. No NuGet packages beyond those in the csproj.

## Databases: one per domain, no common database

| Domain | Connection string | Database |
|---|---|---|
| education | `ConnectionStrings:Education` | `GradeManagementSystem` |

The login code is shared, but the data is not. The domain chosen at sign-in, which is the `domain` claim in the token afterwards, decides which database every call uses. The list of domains is in appsettings under `Domains` (code, name, enabled, connection string name). `DomainRegistry` validates it at start-up. An enabled domain without a connection string stops the app from starting.

Auth uses these procedures in each domain database (17-12-2026: they replaced `TNS_006` / `TNS_007`, removed with change 011). Flows and answer codes: `Database/Education/EDUCATION_DB_NOTES.txt` sections 6.1 and 6.6.

| Procedure | Query types used | Called by | For |
|---|---|---|---|
| `dbo.TNS_008_SP_Auth` | `find`, `find-by-id`, `session-start`, `session-active`, `session-refresh`, `session-end`, `code-create`, `code-resend`, `code-check`, `password-set` | `AuthStore` (`AuthService`, `SessionValidator`) | people (`dbo.Users`), sessions (`dbo.UserSessions`), mail codes (`dbo.MailCodes`) |
| `dbo.TNS_013_SP_MailOutbox` | `add`, `status`, `claim`, `sent`, `retry`, `failed` | `MailOutbox`, `MailOutboxWorker` | the mail outbox (`dbo.MailOutbox`) |

Only fingerprints reach the database: `UserSessions.TokenHash` is the token's SHA-256 (64 hex characters) and `MailCodes.CodeHash` is an HMAC-SHA256 of the code with a key derived from `Crypto:DataKey`, so a copy of the database can't work a code out. Mail bodies are encrypted with AES-GCM (`DataCrypto`) before they are saved.

## Structure

```
TNServicesApp_API/
├── Program.cs                    composition root
├── Common/                       code shared by EVERY domain (each domain keeps its own DB)
│   ├── Auth/                     AuthController (login, code, code/resend, password, forgot, session, refresh, logout), AuthService, AuthStore (TNS_008), JwtTokenService, AuthCookies
│   ├── Security/                 SecurityServiceExtensions (JWT from the tab's cookie, CORS, rate limits, headers), SessionValidator, LoginThrottle,
│   │                             GlobalExceptionHandler, SecurityHeadersMiddleware, PermissionAccess / DomainAccess, AppClaims + Roles
│   ├── Data/                     DomainRegistry (domain → DB), SqlDataAccess (stored-procedure contract)
│   ├── Http/                     ApiResponse envelope, ErrorCodes, ApiControllerBase, Paging
│   ├── Realtime/                 NotificationHub (/hubs/notifications), RealtimeNotifier, LiveConnections (open sockets, to close them; 18-12-2026: RealtimeController removed)
│   ├── Mail/                     MailOutbox + MailOutboxWorker (database outbox, TNS_013), BrevoEmailSender, EmailTemplates, MailHeadings (every mail's heading per domain: Government of Tamil Nadu / service / title, 27-12-2026), MailMonitor + MailController (status)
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
| GET | `/health` | public | `Healthy` (200) when every enabled domain DB answers `SELECT 1` within 3 s, else 503. Callers share one database check per second, so it can't be used to overload the database (16-12-2026). The front end signs users out when it fails, so the proxy/host must expose it. Before enabling a second domain, make this check per domain, or one domain's outage can sign out another's users |
| GET | `/api/public/domains` | public | from appsettings `Domains` |
| POST | `/api/auth/login` | public, 10/min per address | body `{ username: e-mail, password, domain }`. Answers a step (17-12-2026): `{ next: "done", session }`, `{ next: "code", sentTo, minutes }` (Developer, Super Admin, Admin) or `{ next: "password", purpose: "sign-in" }` (first sign-in). 20-12-2026: every step answer (also code, resend, password, forgot) has `tabKey`, made when the sign-in starts; the next step must send it as `X-Tab-Key`. 409 `AUTH_TOO_MANY_SIGN_INS` when the browser already holds 6 other live accounts |
| POST | `/api/auth/code` | public, 10/min, step cookie | body `{ code }` (6 digits). Wrong: 400 `AUTH_CODE_WRONG` with the tries left |
| POST | `/api/auth/code/resend` | public, 10/min, step cookie | a new code; the old one stops working |
| POST | `/api/auth/password` | public, 10/min, step cookie | body `{ password }` (8-128, a letter and a number). First sign-in: then signed in; forgot password: `{ next: "signin" }` |
| POST | `/api/auth/forgot` | public, 10/min | body `{ email, domain }`. The same answer whether the e-mail has an account or not (17-12-2026: also the same cookie size and time, see below) |
| POST | `/api/auth/cancel` | public | 17-12-2026: "Back to sign in". Removes the step cookie, nothing else |
| GET | `/api/auth/session` | signed in | current session; no DB call beyond the session check (20-12-2026: no CSRF token any more) |
| POST | `/api/auth/refresh` | signed in | re-reads the profile, then rotates the session and token |
| POST | `/api/auth/password/change` | signed in, 10/min | 20-12-2026, Profile page. Body `{ currentPassword, password }` (same rules as the first own password). This tab's session is kept as it is (no new token); every other session of the person ends with 401 `SESSION_PASSWORD_CHANGED` and a socket `sessionEnded`. 400 `AUTH_PASSWORD_WRONG` (counts toward the 5-wrong lock, then 423 `AUTH_ACCOUNT_LOCKED`), 400 `AUTH_PASSWORD_SAME`. Mail "password changed" |
| POST | `/api/auth/logout` | any | idempotent; clears cookies. 503 with the cookie kept when the DB is unreachable, so the app can retry (16-12-2026) |
| GET | `/api/education/dashboard/sslc-summary`, `hsc-summary` | education, all roles | |
| POST | `/api/education/dashboard/sslc`, `hsc` | education, SuperAdmin/Admin | validated models |
| WS | `/hubs/notifications` | signed in, allowed origins only | server → client: `connected` (who the server says you are), `sessionEnded`, `notification` |
| GET | `/api/mail/status` | SuperAdmin/Admin (Development: every signed-in user) | mail connection and result of the last mail: `{ state, problem, sender, testInbox, last }` (16-12-2026) |
| — | `/api/files` list, upload, `{id}/check`, `{id}`, `{id}?download=true`, DELETE `{id}` | — | [27-12-2026] removed with "My files" (the old rows: CHANGE_HISTORY.txt part 1 "MY FILES REMOVED"); with them the codes FILE_TOO_LARGE, FILE_TYPE_NOT_ALLOWED and FILE_EMPTY |
| GET | `/api/files/status` | SuperAdmin/Admin (Development: every signed-in user) | storage connection and last action: `{ state, problem, last }`. Amounts used are only in the API log (16-12-2026) |

Student, school and constituency registration: see "Registration" at the end (20/21-12-2026, change 021).

## Security controls

- **Session:** JWT (HS256, key of 32+ bytes, zero clock skew) in a cookie that is HttpOnly, Secure and SameSite=Strict. 20-12-2026: one cookie per signed-in ACCOUNT, `tns_a_{slot}`, slot = the first 16 hex of SHA-256(tab key) (was the one `auth_token`); the API reads only the cookie the request's tab key names (`AuthCookies.cs`, `TabKey.cs`).
  - **Several people per browser** (owner, 20-12-2026): each in their own tab, at the same time, up to `AuthCookies.MaxSignIns` = 6 live accounts (every request carries all their cookies, about 0.7 KB each); a 7th gets 409 `AUTH_TOO_MANY_SIGN_INS` and nobody is signed out. Each sign-in removes the browser's dead cookies (signature wrong, session ended or expired) and the earlier version's cookies (`auth_token`, `XSRF-TOKEN`, `tns.af`, `tns_step`). Sign-out and a dead token remove only that tab's cookie.
  - The claims are `sub` (17-12-2026: `dbo.Users.UserId`, was the e-mail), `email`, `domain`, `role` (the `dbo.Roles` code: Developer, SuperAdmin, Admin, Coordinator, Staff), `name` and `sid`.
  - Every request is also checked against the domain's `UserSessions` table through TNS_008 `session-active`, which also says why a session ended (replaced, ended, revoked, expired). A positive answer is cached for up to 10 s; ends caused by this API apply instantly.
- **Sign-in steps** (17-12-2026): between the password and the end of sign-in, the step (which person, which code) lives in the `tns_step_{slot}` cookie (20-12-2026: per tab, so two tabs can sign in at once): protected by ASP.NET Data Protection, valid 30 minutes, HttpOnly, Secure, SameSite=Strict, path `/api/auth`. The page never sees it, and a step can't be moved to another browser.
  - If the domain DB can't be reached, the request is refused with 503 `SERVICE_UNAVAILABLE` (16-12-2026; was 401). The cookie is kept because logout needs it to end the session row later.
- **One active session per person.** TNS_008 `session-start` ends the person's other sessions, so the newest login wins. It returns the ended session ids, and those browsers are told over the WebSocket at once: `SESSION_OTHER_TAB` when the ended sign-in's cookie came with this sign-in (the same browser, "Signed in again on another tab"), else `SESSION_REPLACED`. 20-12-2026: other people's sign-ins in the same browser are never ended (was: one sign-in per browser). Change 020: the database itself keeps it: `UX_UserSessions_Active` (UserId where live) is unique, and session-start and session-refresh both lock the person's row first, so two sign-ins (or a sign-in and "Stay signed in") of one person at the same moment queue: never two live sessions, never a deadlock.
- **WebSocket** (16-12-2026): clients can't call any hub method. Other websites are refused by the `AllowedOrigins` check, because CORS doesn't cover WebSockets. The server closes a socket when its session is replaced, logged out or expired. Connects and disconnects are logged (level Information, so off in Production). `LiveConnections` is in memory, per API server.
- **Trigger `TR_Users_SecurityChange`** (17-12-2026). Switching a person off, or changing their password, role, e-mail or area, ends their sessions immediately. This includes edits made directly in SSMS.
- **Switched-off accounts** are refused after the password is proven, with the reason their manager gave. A mailed first password older than 7 days is refused (`AUTH_TEMP_PASSWORD_EXPIRED`).
- **Forgot password can't be used to test e-mails** (17-12-2026). For an e-mail without a switched-on account (also: over the hourly code limit, or a code that a newer request ended) the API runs the same steps without a code: TNS_008 `code-rules` gives it the real minutes and tries, every code typed is "wrong" with the same tries left, then "locked", then "expired" on time. The step cookie is padded to one size (a user id has more digits than 0) and every forgot / code / new-code answer of a reset takes at least 0.6 s (a real e-mail does more work). A successful reset also lifts the wrong-password lock of that e-mail.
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

1. Create the domain's own database. It needs its own `dbo.Users`, `dbo.UserSessions`, `dbo.MailCodes`, `dbo.MailOutbox` and `dbo.Settings`, and `TNS_008_SP_Auth` and `TNS_013_SP_MailOutbox` with the same query types and JSON shapes as Education.
2. Add its connection string, `ConnectionStrings:Sports`, and set `"Enabled": true` for `sports` under `Domains`.
3. Create `Domains/Sports/SportsModule.cs` (implementing `IDomainModule`) and its controllers with `[DomainAccess(DomainCodes.Sports)]`.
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
periods with `dbo.TNS_014_SP_Connections`. First socket -> `open`; last socket closed -> 30 s grace -> `close`;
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

`api/education/files` — for `<img src>` (add `?tk=`, one tab = one sign-in):

| Method | Path | Does |
|---|---|---|
| GET | `{fileId}` | the 512 x 512 photo (from the server's memory, else Zoho) |
| GET | `{fileId}/small` | the 128 x 128 copy from `dbo.Files.Thumbnail` (no Zoho call; used by tables and avatars) |

Who may open a photo: its person and everyone who manages them (`TNS_012_SP_Files` `get`); anyone else and a deleted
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
| GET  /api/education/lists | everyone | TNS_010 all (genders, mediums, subjects, groups, relations, the ceremony) |
| GET  /api/education/constituencies | Developer, Super Admin | TNS_010 constituency-list (with schools + students counts) |
| POST /api/education/constituencies, PUT /api/education/constituencies/{id} | Developer, Super Admin | TNS_010 constituency-save |
| POST /api/education/schools/list | Developer, Super Admin, Admin | TNS_015 list (PagedRequest) |
| GET  /api/education/schools/picker | every role | TNS_015 picker (schools a person may register students in) |
| GET  /api/education/schools/{id} | as list | TNS_015 get |
| POST /api/education/schools, PUT /api/education/schools/{id}, PUT .../{id}/active | Developer, Super Admin, Admin | TNS_015 save / set-active |
| POST /api/education/students/list | every role (own area) | TNS_016 list (PagedRequest) |
| GET  /api/education/students/{id} | every role (own area) | TNS_016 get |
| GET  /api/education/students/dashboard | every role (own area) | TNS_016 dashboard |
| POST /api/education/students/subject-toppers/{standard}/{groupId}/{code} | every role (own area) | TNS_016 subject-toppers (PagedRequest; 27-12-2026, change 048) |
| POST /api/education/students (multipart: fields, marks[], photo, photoSmall, markSheet) | every role | TNS_016 create |
| PUT  /api/education/students/{id} (multipart; files optional) | every role | TNS_016 update |
Files: photo = the app's own JPEG (PhotoRules.cs); mark sheet = a plain PDF, at most 2 MB (PdfRules.cs, MARKSHEET_INVALID).
They are stored in Zoho Stratus first; the database saves only their keys. They are opened through /api/education/files (TNS_012
checks who may see that student). New answer codes: EDUCATION_DB_NOTES.txt section 9 / ErrorCodes.cs.

## Subjects and settings (21-12-2026, change 022)
EducationSetupController. A successful save drops the kept lists and pushes `Changed {kind: "lists"}` to open pages.
| Method + path | Who | Procedure |
|---|---|---|
| GET /api/education/subjects | Developer, Super Admin, Admin, Coordinator | TNS_017 list (subjects of both standards with kind, isActive, students, groups; the 12th groups) |
| POST /api/education/subjects | same | TNS_017 save `{standard, code, oldCode?, name, kind, isActive}` -> "Subject added." / "Saved." |
| DELETE /api/education/subjects/{standard}/{code} | same | TNS_017 remove -> "Subject removed." |
| POST /api/education/subjects/groups | same | TNS_017 group-save `{groupId?, name, subjects: 0 or 4 codes}` |
| DELETE /api/education/subjects/groups/{groupId} | same | TNS_017 group-remove |
| GET /api/education/ceremonies | Developer, Super Admin | TNS_010 event-list |
| POST /api/education/ceremonies | Developer, Super Admin | TNS_010 event-save `{eventId?, year, title, registrationOpen, isCurrent}` |
| GET /api/education/settings | Developer, Super Admin | TNS_010 settings |
| PUT /api/education/settings/{key} | Developer, Super Admin (Super Admin: UploadLimitOn, UploadsPerDay, InvitationResendsPerDay only) | TNS_010 setting-save `{value}` ([25-12-2026] change 037: + `InvitationResendsPerDay` 1-10, else 400 `INVALID_INPUT`) |
Answer codes (409): SUBJECT_TAKEN, SUBJECT_IN_USE, SUBJECT_FIXED, SUBJECT_IN_GROUP, SUBJECT_LAST_LANGUAGE, GROUP_TAKEN,
GROUP_IN_USE, EVENT_YEAR_TAKEN, EVENT_CURRENT_NEEDED, EVENT_IN_USE.
Also changed: schools endpoints allow the Coordinator (own constituency; TNS_015 checks); a student save pushes
`Changed {kind: "students", schoolId, constituencyId, by}`; student photos + mark sheets follow the daily upload
limit (UploadLimitOn / UploadsPerDay; off = no limit; 200 when unset). Live message (hub, quiet, no toast):
`Changed(ChangedMessage(Kind, SchoolId?, ConstituencyId?, By?))` to the domain group.

Old dashboard (21-12-2026): GET /api/education/dashboard/sslc-summary and /hsc-summary are whole-state figures from the
old tables, so only Developer, Super Admin, Admin may read them (Coordinator and Staff removed). Not used by the app;
removed later.

## Results by + Results (24-12-2026, change 027)
The ceremony's ranking option ("Results by": 1 school-based, 2 student-based) and ceremony invitations. Ranks and Selected
(rank 1 to 3) are worked out by dbo.TNS_FN_RankedStudents; the API only passes them on.
| Method + path | Who | Procedure |
|---|---|---|
| POST /api/education/ceremonies/{eventId}/rules/code | Developer, Super Admin | TNS_010 event-rules-check, then TNS_008 code-create (purpose ceremony, intent eventId:option:inv) `{rankingOption, invitationsAllowed}` -> `{challengeId, minutes, maxTries}` "We've e-mailed you a 6-digit code." |
| PUT /api/education/ceremonies/{eventId}/rules | Developer, Super Admin | TNS_008 code-check (wrong tries count; the code must be the caller's, purpose ceremony), then TNS_010 event-rules `{rankingOption, invitationsAllowed, challengeId, code}` -> "The ceremony rules are saved." + notice mail to the other Developer / Super Admin + push `Changed {kind: "ceremony"}` |
| GET /api/education/students/results?standard=10\|12 | Developer, Super Admin, Admin, Coordinator | TNS_018 overview (event, summary, constituencies ranked by best total) |
| GET /api/education/students/results/{constituencyId}?standard= | same (Coordinator: own constituency) | TNS_018 constituency (ranked students: rank, selected, school, registered by + role) |
Answer codes: RANKING_LOCKED (409), HOME_NOT_ALLOWED (400), AUTH_CODE_WRONG / AUTH_CODE_INVALID / AUTH_CODE_EXPIRED,
AUTH_CODE_LIMIT, MAIL_UNAVAILABLE, INVALID_INPUT (nothing to change). POST ceremonies takes `rankingOption` for a new
ceremony only. Student get adds rankingOption, invitationsAllowed and ranking `{constituencyId, number, name, rank,
selected}`; a student save pushes `homeConstituencyId` too (a Coordinator matches either constituency).
Answers are kept 60 s per person and dropped at once by any setup change.
Change 028 (24-12-2026): the overview's `summary` {students, constituencies, schools, selected} counts the standard asked
for only; `students10`, `students12`, `selected10`, `selected12` cover both (the page's 10th / 12th tabs).

## Family members who come (24-12-2026, changes 029 + 030)
A Selected student's family list for the ceremony (dbo.FamilyMembers, dbo.TNS_019_SP_Invitations). Who may see it = who may
see the student (TNS_FN_CanSeeStudent: every role, Staff their school, a Coordinator their area); it changes only while the
ceremony's invitations are allowed and the student is Selected (rank 1 to 3). The limit is checked under a lock on the student.
| Method + path | Who | Procedure |
|---|---|---|
| GET /api/education/students/{studentId}/family | who sees the student | TNS_019 list -> `{maxFamily, canEdit, invitationsAllowed, selected, members[{id, name, relationId, phone, aadhaarLast4, photoFileId, createdByName, createdByRoleId, createdAt, updatedByName, updatedAt, rowVer}]}` (never kept in the cache) |
| POST /api/education/students/{studentId}/family | same, while it may change | multipart `name, relationId, phone, aadhaar, photo, photoSmall` (all required); the photo is stored first (education/family/photos/, Files kind 5, the daily upload limit), then TNS_019 save -> `{memberId}` "Family member added." + push `Changed {kind: "family"}` |
| PUT /api/education/students/{studentId}/family/{memberId} | same | multipart `name, relationId, phone, rowVer` + `aadhaar` / `photo, photoSmall` only when changed; the old photo is removed after the save -> "Saved." + push |
| DELETE /api/education/students/{studentId}/family/{memberId} | same | TNS_019 remove (its photo removed) -> "Family member removed." + push |
Answer codes: INVITATIONS_CLOSED (409), NOT_SELECTED (409), FAMILY_LIMIT (409), FAMILY_AADHAAR_TAKEN (409, the same number
twice in one list; another student's list may have it), FAMILY_AADHAAR_STUDENT (400), AADHAAR_REQUIRED, PHOTO_REQUIRED,
PHOTO_INVALID, INVALID_LOOKUP (relation), CHANGED_BY_SOMEONE, NOT_FOUND (not visible to the caller), PHOTO_LIMIT.
Ceremony rules: `maxFamily` (1 to 10, optional: left out keeps the saved limit) joins `rankingOption` and
`invitationsAllowed` in POST rules/code and PUT rules; the code's intent becomes eventId:option:inv:max (change 030: TNS_008
accepts both shapes). A limit below a list that already has more: FAMILY_LIMIT_BELOW (409). The ceremonies list adds
`maxFamily, familyChangedByName, familyChangedAt`. Family photos open only for those who may see the student (TNS_012).

## Aadhaar proof + storage sections (24-12-2026, change 031)
Every account gives its Aadhaar number with an Aadhaar proof: a photo (JPEG, PNG, WebP) or a plain PDF of the card, up to
2 MB (`ProofRules.cs`: the type comes from the file's first bytes; a PDF must pass `PdfRules`). The API encrypts it
(`DataCrypto`, AES-GCM) and stores it in `education/role-members/aadhaar/` (Files kind 4, IsEncrypted 1); a refused save
removes it again, a replaced one is removed after the save. TNS_009 decides when it is needed: a new account, none saved
yet, or a new number (AADHAAR_PROOF_REQUIRED).
| Method + path | Change |
|---|---|
| POST /api/education/users | + multipart `aadhaarProof` (required) |
| PUT /api/education/users/{userId} | + multipart `aadhaarProof` (when none is saved yet or the number changes; otherwise only to replace) |
| PUT /api/education/me | now **multipart** (was JSON): `name, phone, rowVer`, Aadhaar + address fields, + `aadhaarProof`; upload rate limit, 7 MB request limit |
| GET /api/education/files/{fileId} | kind 4: decrypted, the original type, `Cache-Control: no-store`, inline; `?small=1` refused. Only the person and those who manage them (TNS_012, else 404); every opening writes AuditLog `aadhaar_proof.opened` |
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
Role `GateOfficer` (RoleId 6, `Roles.GateOfficer`): added only by the Developer / Super Admin (`UserSaveRequest.RoleId` 2-6; TNS_009
decides), no area, a mail code at every sign-in (`AuthService.NeedsCode`: roles 1-3 and 6; TNS_008 asks the same).

| Route | Who | Notes |
|---|---|---|
| GET /api/education/students/attendance?standard=10 | Developer, SuperAdmin, Admin, GateOfficer | NEW. TNS_018 `attendance`: `{ event, standard, summary { students, constituencies, family }, rows [{ placeRank, rank, constituencyId, constituencyNumber, constituencyName, districtName, studentId, name, registerNo, genderId, photoFileId, total, percent, schoolCode, schoolName, family }] }`, the best constituency first. Never kept (exact after a family change). |
| GET /api/education/students/dashboard | every role | `[PermissionAccess]`; a Gate Officer gets every school. `recent` = the 6 newest of EACH standard. |
| POST /api/education/students/subject-toppers/{standard}/{groupId}/{code} | every role | NEW (27-12-2026, change 048): the dashboard's View all - one subject's whole first 3 ranks (the 3 highest marks) in my area, a page at a time. Body: PagedRequest (page, pageSize, search: name or school). `groupId` 0 = 10th. Answer `{ rows [{ rank, studentId, name, schoolCode, schoolName, mark, total, photoFileId }], total, places [{ rank, mark, n }], page, pageSize }`; a Gate Officer gets no photos. Not kept. |
| GET /api/education/students/results?standard= | + GateOfficer | the dashboard's Results band; the answer has `top { studentId, name, photoFileId, total, percent, constituencyNumber, constituencyName, tied }`. |
| GET /api/education/students/{id}/family | every role | `[PermissionAccess]`; a Gate Officer: Selected students of the current ceremony only, `canEdit` 0, no `phone`, no `rowVer`. |
| every other students route | Developer, SuperAdmin, Admin, Coordinator, Staff | the controller's default (a Gate Officer gets 403 FORBIDDEN). |

Files: a Gate Officer opens only a Selected student's photo (kind 2) and their family's photos (kind 5) (TNS_FN_GateCanSee).
## Gender of family members and accounts (25-12-2026, change 033)
`genderId` (dbo.Gender: 1 Male, 2 Female, 4 Others) is needed at every save. The model says `[Range(1, 255)]` with
"Choose the gender." (400, missing); TNS_009 / TNS_019 refuse a value not on the list (INVALID_INPUT, 400). Rows saved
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
the API makes the PDF and mails it to whoever registered the student (TNS_019 decides who; `NO_RECIPIENT` when nobody).

| Route | Who | What |
|---|---|---|
| POST /api/education/students/{studentId}/invitation/confirm | Developer, SuperAdmin, Admin (rate limit `upload`) | NEW. TNS_019 `confirm-data` -> pass code (8 of `23456789ABCDEFGHJKMNPQRSTUVWXYZ`, crypto-random; an earlier try's is reused) -> every photo from storage (`PhotoStore.OpenAsync`; one unreadable -> 503 `STORAGE_UNAVAILABLE`, nothing sent) -> PDF (`Documents/InvitationPdf.cs`, QuestPDF) -> `MailOutbox.Pack(mail, pdf, "Invitation-{registerNo}.pdf")` -> TNS_019 `confirm` (`PASS_CODE_TAKEN` -> a new code, at most 3 tries) -> `{status: 1}` "Sending the invitation to {name}..." + push `Changed {kind: "invitation"}`. Errors: 403 `FORBIDDEN`, 409 `INVITATIONS_CLOSED`, `CONFIRMATIONS_CLOSED`, `NOT_SELECTED`, `INVITATION_CONFIRMED`, `NO_RECIPIENT`, `CHANGED_BY_SOMEONE`. |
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
The mail sender claims without the bytes, fetches them (`TNS_013 attachment`) when sending, and sends them as a Brevo
`attachment`. When the mail is sent (confirmation 2) or given up (3) it pushes `Changed {kind: "invitation"}` itself.

## Family e-mail + the invitation PDF (25-12-2026, change 035)
One family member's e-mail per family (`FamilyMembers.Email`), checked with a 6-digit code mailed to it. Confirm invitation
needs it and sends two mails with the same PDF (the registrar's and the family's); the status is 2 only once both have gone, 3
when either was given up (a try again re-sends only that one). Once confirmed, the PDF can be downloaded again.

| Route | Who | What |
|---|---|---|
| POST /api/education/students/{studentId}/family/email-code | every role (the procedure decides; rate limit `login`) | NEW. Body `{email, memberId?, name?}`. `MailMonitor.CanSendAsync` (else 503 `MAIL_UNAVAILABLE`) -> a code (`AuthService.NewCode`), fingerprint `crypto.CodeHash(challengeId, code + ":" + email)` -> mail `EmailTemplates.FamilyEmailCode` -> TNS_019 `email-code` -> `{challengeId, minutes, maxTries}` "We've e-mailed a 6-digit code to ma**@...". Errors: 409 `FAMILY_EMAIL_ONE`, `INVITATIONS_CLOSED`, `NOT_SELECTED`, `INVITATION_CONFIRMED`; 429 `AUTH_CODE_LIMIT` (per family an hour); 400 `INVALID_INPUT`. |
| POST /api/education/students/{studentId}/family/email-code/verify | every role (rate limit `login`) | NEW (25-12-2026, the Verify button). Body `{email, challengeId, code}`. TNS_008 `code-check` with the address-bound fingerprint (wrong tries count), the code must be this person's `family-email` code -> "E-mail verified. Press Save changes to keep it." Nothing is saved; the save checks the code again (a proven code stays right, no try counted) and TNS_019 uses it up within 30 minutes. Errors: 400 `AUTH_CODE_WRONG` (tries left), `AUTH_CODE_EXPIRED`, `AUTH_CODE_LOCKED`, `FAMILY_EMAIL_CODE_INVALID`. |
| POST / PUT /api/education/students/{studentId}/family[/{memberId}] | as before | + form fields `email` (ALWAYS sent; empty = none: a save without it removes the e-mail), `emailChallengeId`, `emailCode` (a new or changed address). The code is proven first (TNS_008 `code-check`: 400 `AUTH_CODE_WRONG` with the tries left; `FAMILY_EMAIL_CODE_INVALID` when it is gone or not this person's / address's), before any photo is stored; TNS_019 uses it up. |
| GET /api/education/students/{studentId}/family | as before | members + `email` (not for the Gate Officer); `confirmation` + `toMailStatus`, `familyName`, `familyEmail` (not for the Gate Officer), `familyMailStatus` (1 sending, 2 sent, 3 not sent) |
| POST /api/education/students/{studentId}/invitation/confirm | as before | 409 `FAMILY_EMAIL_REQUIRED` without the family's e-mail. Two mails: `EmailTemplates.InvitationConfirmed` (the family list, the PDF card, "the family got its own copy") + `InvitationForFamily`, both with `Invitation-{registerNo}.pdf`. Message "Sending the invitation to {staff} and {family member}...". |
| GET /api/education/students/{studentId}/invitation/pdf | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `upload`) | NEW. TNS_019 `pdf-data` (whoever may see the student; Gate Officer 403) -> the photos -> `InvitationPdf.Build` with the stored pass code and confirmation time -> `application/pdf`, `Invitation-{registerNo}.pdf`, `Cache-Control: no-store`; audit `invitation.downloaded`. Errors: 409 `INVITATION_NOT_CONFIRMED` (before both mails went), `INVITATIONS_CLOSED`, `NOT_SELECTED`; 404; 503 `STORAGE_UNAVAILABLE`. |
| GET /api/education/students/results/{constituencyId}?standard= | as before | rows + `familyEmail` (bool: Confirm invitation is possible) |
| GET /api/education/students/results?standard= | as before | [25-12-2026] change 037: + `resendsPerDay` (Settings `InvitationResendsPerDay`, 3 when missing): the Send again question says it. |
| POST /api/education/students/{studentId}/invitation/resend | Developer, SuperAdmin, Admin (rate limit `upload`) | NEW (25-12-2026, change 036). The same path as confirm (`SendInvitationAsync`) with `resend: true`: TNS_019 `confirm-data` -> a NEW PDF from what is saved now with the STORED pass code -> `confirm` queues both mails again ("Updated invitation: ...", an "updated copy" note first) -> status 1, then 2 once both went; audit `invitation.resent`. Errors: 409 `INVITATION_NOT_SENT` (before both mails of the last send went), 429 `RESEND_LIMIT` (Settings `InvitationResendsPerDay` times in 24 hours per student, default 3; change 037), `CHANGED_BY_SOMEONE`, and confirm's rules (`INVITATIONS_CLOSED`, `CONFIRMATIONS_CLOSED`, `NOT_SELECTED`, `FAMILY_EMAIL_REQUIRED`, `NO_RECIPIENT`). |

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
| POST /api/education/schools/list | Developer, SuperAdmin, Admin, Coordinator, **Staff** | TNS_015 list: + filter `{field:"selected", value:"true"}`, sort `selected`; rows + `selected` (Selected students, 0 = not), `staffComing`, `staffInvitationStatus`; + `counts {all, selected}` (the constituency filter + the person's area, the search left out). Staff: their own school only. |
| GET /api/education/schools/{id} | + **Staff** (own school) | + `selected`, `staffComing`, `staffInvitationStatus`. Changes stay Developer / SuperAdmin / Admin / Coordinator. |
| GET /api/education/schools/{schoolId}/staff | every role (TNS_020 decides; Gate Officer only for a Selected school, no phones / e-mails) | TNS_020 list: school, selected, selectedStudents, maxStaff, canEdit, invitationsAllowed, confirmationsAllowed, canConfirm, resendsPerDay, login {userId, name, genderId, phone, email, photoFileId, aadhaarLast4, coming, markedBy/At}, members, confirmation. |
| PUT /api/education/schools/{schoolId}/staff/login | Developer, SuperAdmin, Admin, Coordinator, Staff | Body `{coming}`. 409 `NO_STAFF_LOGIN`, `STAFF_LOGIN_INCOMPLETE` (no photo / Aadhaar), `STAFF_LIMIT`, `SCHOOL_NOT_SELECTED`, `STAFF_CONFIRMED`, `INVITATIONS_CLOSED`. |
| POST / PUT /api/education/schools/{schoolId}/staff[/{memberId}] | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `upload`) | multipart: name, designationId, genderId, phone, aadhaar (encrypted, AES-GCM), rowVer, email (always; "" = none), emailChallengeId, emailCode, photo + photoSmall (folder `education/school-staff/photos/`). 409 `STAFF_LIMIT`, `STAFF_AADHAAR_TAKEN`, `STAFF_AADHAAR_LOGIN`, `STAFF_EMAIL_ONE`; 400 `STAFF_EMAIL_CODE_INVALID`; `CHANGED_BY_SOMEONE`. |
| DELETE /api/education/schools/{schoolId}/staff/{memberId} | Developer, SuperAdmin, Admin, Coordinator, Staff | Removes the member and its photos. |
| POST /api/education/schools/{schoolId}/staff/email-code (+ /verify) | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `login`) | As the family e-mail code: MailCodes purpose `staff-email` (Intent = schoolId), the code bound to the address. |
| POST /api/education/schools/{schoolId}/staff/invitation/confirm | Developer, SuperAdmin, Admin (rate limit `upload`) | TNS_020 confirm-data -> the staff PDF (`InvitationPdf.BuildStaff`) -> confirm (pass code; `PASS_CODE_TAKEN` -> 3 tries) -> two mails: "School staff invitation: <school>" to the Staff login (else the Coordinator) + "Your ceremony staff invitation: <school>" to the new member. 409 `STAFF_NONE`, `STAFF_EMAIL_REQUIRED` (26-12-2026, change 039: only while the Staff login does not come, and only at the first confirm; with the login coming and no member e-mail, one mail to the Staff login, `memberTo` null), `CONFIRMATIONS_CLOSED`. Audit `staff_invitation.confirmed`. |
| POST /api/education/schools/{schoolId}/staff/invitation/resend | Developer, SuperAdmin, Admin (rate limit `upload`) | A new PDF, the same pass code, "Updated staff invitation: <school>"; 409 `INVITATION_NOT_SENT`, 429 `RESEND_LIMIT` (Settings `InvitationResendsPerDay`). Audit `staff_invitation.resent`. |
| GET /api/education/schools/{schoolId}/staff/invitation/pdf | Developer, SuperAdmin, Admin, Coordinator, Staff (rate limit `upload`, no-store) | `Staff-invitation-{schoolCode}.pdf` once both mails went (`INVITATION_NOT_CONFIRMED`). Audit `staff_invitation.downloaded`. |
| GET /api/education/staff-attendance | Developer, SuperAdmin, Admin, GateOfficer | One row per Selected school: school, constituency, district, selectedStudents, people, invitationStatus, passCode; summary {schools, people, confirmed}. |
| GET /api/education/staff-results | Developer, SuperAdmin, Admin, Coordinator | [26-12-2026] NEW (change 040), the Results page's School staff tab. TNS_020 `results` (never kept): `{event, role, canConfirm, resendsPerDay, summary {constituencies, schools, people, confirmed}, rows [{id, number, name, districtName, stateCode, schools, people, confirmed, items [{schoolId, schoolCode, schoolName, selectedStudents, people, loginComing, loginName, members, memberEmail, invitationStatus}]}]}`; a Coordinator gets their constituency only. Confirm / Send again / PDF: the `staff/invitation/*` routes above. 403 for Staff and the Gate Officer. |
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
| POST /api/education/students/{studentId}/review | Developer, SuperAdmin, Admin, Coordinator | NEW. Body `{approve, reason?, rowVer}` (reason 5-300 letters for a reject; rowVer = the one opened). TNS_016 `review` -> `{studentId, status}` + "Approved: it now counts in the ranks." / "Rejected: it is back with the school's staff for correction."; audit `student.approved` / `student.rejected`. Errors: 403 (Staff, Gate Officer), 404 (outside the area), 409 `CHANGED_BY_SOMEONE`, 409 `STUDENT_NOT_PENDING`, 400 `REASON_REQUIRED`, 409 `RANKS_FINAL`. |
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
TNS_021 `TNS_021_SP_Attendance`; never kept (every gate sees the newest marks). Only the people of confirmed invitations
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
Owner: a menu for each closed ceremony's registered students and final ranks; "this menu only for developer role only right now, in the future we may give access to the super admin"; "only students data is enough for the FE view". A close keeps the ceremony's final ranks (dbo.CeremonyResults, written by TNS_010 event-status; a reopen removes them), so every answer about a closed ceremony is that kept list.

| Route | Who | What |
|---|---|---|
| GET /api/education/students/past-results | Developer | TNS_018 ceremonies: the closed ceremonies, newest first `[{ id, year, title, rankingOption, closedAt, closedByName, closedByRoleId }]`. |
| GET /api/education/students/past-results/{eventId}?standard=10\|12 | Developer | TNS_018 overview of that closed ceremony (the Results overview's answer, `canConfirm` false). Unknown or not closed: 404 NOT_FOUND; another standard: INVALID_INPUT. |
| GET /api/education/students/past-results/{eventId}/{constituencyId}?standard= | Developer | TNS_018 constituency of that closed ceremony: its ranked students, as Results (the app shows no invitation or profile). |

Not kept by the API: each answer is read when asked (the page keeps it 5 minutes and reloads on the `ceremony` push of a close or reopen). `[PermissionAccess(Roles.Developer)]` on each action; TNS_018 refuses any other role (FORBIDDEN) whatever the API does. Super Admin later: the three attributes, TNS_018's role check and the app's menu + route. Every other route about a closed ceremony (Results, the dashboard, the gate, the PDFs, a student's rank) now reads the kept list too; none of them changed.

## Sign-in history delete (27-12-2026, change 051)
Owner: "Need to implement special feature for developer role only in the setting page at the bottom as follows: -need to delete all the "Your sign-ins" history data of all the users to clear the storage place whenever needed so make it accessible through FE and before it does work need to verify users through passcode as usual." Settings' last card, the Developer only: deletes the ended sign-ins of every account (dbo.UserSessions; the "Your sign-ins" lists), never the ones in use or today's.

| Route | Who | What |
|---|---|---|
| GET /api/education/settings/sign-ins | Developer | TNS_010 signins-summary `{ signIns, rows, kept, oldest, newest, lastClear: { at, byName, signIns } }`: what a delete would take (sign-ins, their rows), the sign-ins always kept, the last delete. |
| POST /api/education/settings/sign-ins/code | Developer | The summary first: nothing to delete -> 409 `SIGNINS_NONE`, no mail. Then TNS_008 code-create (purpose `settings`, intent `signins-clear`, never resent) and the mail "Your code to delete the sign-in history" -> `{challengeId, minutes, maxTries}` "We've e-mailed you a 6-digit code." |
| POST /api/education/settings/sign-ins/clear | Developer | `{challengeId, code}` (SettingsCodeRequest): TNS_008 code-check (wrong tries count; the caller's own `settings` code), then TNS_010 signins-clear: uses the code up (checked in the last 15 minutes) and writes the audit line in one step, then deletes in batches of 1000 -> `{signIns, rows, kept}` "N sign-ins deleted. Sign-ins still in use and today's are kept." + push `Changed {kind: "signins"}` (every open sign-ins list reloads). |

Kept: every sign-in with a row in use and every sign-in an open connection, or one ended today (India time, as TNS_014), points to; sign-ins started after the count are never touched. `[PermissionAccess(Roles.Developer)]` on each action; TNS_008 and TNS_010 refuse any other role whatever the API does. Not kept by the API: each answer is read when asked. The audit log gets `signins.cleared` (Entity `sign-ins`, the counts); its `signed_in` lines stay. SIGNINS_NONE: "There is no sign-in history to delete right now. Only sign-ins still in use and today's are left, and those are always kept."

## Accounts per role (27-12-2026, change 052)
Owner: "Aim is to control the each roles count to max through settings page. Like Super Admin should be 1 account(right now) but in future it may be increased so like wise for each roles: Super Admin, admin,coordinator,staff,gate officer This configuration will be controlled by Developer account only." + "staff will have only one login per school, no change just fixed but give control to increase in the future for all the roles through developer settings page." Settings > Accounts per role, the Developer only: the most SWITCHED-ON accounts of each role. The Developer (one) and the Staff login (one per school) stay fixed.

| Route | Who | What |
|---|---|---|
| GET /api/education/settings/role-limits | Developer | TNS_010 role-limits `{ superAdmins: {max, now}, admins: {max, now}, coordinators: {max, now}, gateOfficers: {max, now}, staffLogins, lastChange?: {at, byName} }`: max 0 = no limit (Admins, Gate Officers); coordinators.now = the most in one constituency. |
| POST /api/education/settings/role-limits/code | Developer | `{superAdmins 1-10, admins 0-999, coordinators 1-10, gateOfficers 0-999}` (RoleLimitsRequest): TNS_010 role-limits-check first (nothing to change -> `INVALID_INPUT`; below the accounts switched on -> 409 `ROLE_LIMIT_BELOW`; no mail), then TNS_008 code-create (purpose `settings`, intent `role-limits:sa:ad:co:go`) and the mail "Your code to change the accounts per role" (each change in words) -> `{challengeId, minutes, maxTries}`. |
| PUT /api/education/settings/role-limits | Developer | The 4 numbers + `{challengeId, code}` (RoleLimitsSaveRequest): TNS_008 code-check (the caller's own `settings` code), then TNS_010 role-limits-save (the same checks under the applock TNS_RoleLimits; the code is used up only for exactly these numbers; audit `roles.limits_changed`) -> "The accounts per role are saved." + push `changed` kind `roles` (every open Settings card and user form reloads). |

Every save that adds an account, gives a switched-on account a new role (or a Coordinator a new constituency) or switches one on is checked inside its transaction (TNS_INT_SP_RoleLimit): a full role -> 409 `ROLE_ALREADY_FILLED`, a full constituency -> 409 `AREA_ALREADY_FILLED` (both reworded: "as many switched-on accounts as allowed"). Lowering a number never switches anyone off. `[PermissionAccess(Roles.Developer)]` on each action; TNS_010 refuses any other role too.

## The Add / change form's room per role (28-12-2026, change 053)
Owner: "Make sure this configuration settings counts must be integrated while creating new users in the user management page. Add the max indication and restrict the role selection if it has reached the max limit of the respective role."

| Route | Who | What |
|---|---|---|
| GET /api/education/users/role-room | Developer, Super Admin, Admin, Coordinator (the controller's roles) | TNS_009 role-room `{ roles: [{roleId, max, now?}], fullConstituencies?: [id] }`: only the roles the caller may give (create's rule); max 0 = no limit; no `now` for the Coordinator and the Staff login (they count per place); fullConstituencies (those who may add a Coordinator) = the constituencies at their Coordinator number. Read when the form opens, not kept; the save checks again. |

The form offers only roles with room (a full one is shown as text) and leaves full constituencies out. Several Coordinators per constituency need nothing more than a bigger `coordinators` number (6.19 of the DB notes: nothing assumes one).
