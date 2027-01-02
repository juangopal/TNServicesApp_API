using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using TNServicesApp_API.Common.Auth;   // [02-01-2027] ISessionThemeSource
using TNServicesApp_API.Common.Data;
using TNServicesApp_API.Common.Http;
using TNServicesApp_API.Common.Mail;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Common.Storage;   // [20-12-2026] PhotoFile
using TNServicesApp_API.Domains.Education.Models;

namespace TNServicesApp_API.Domains.Education.Repositories;

public interface IEducationUsersRepository
{
    Task<SqlResult<JsonElement>> ListAsync(int actor, PagedRequest request, CancellationToken ct);
    Task<SqlResult<JsonElement>> GetAsync(int actor, int userId, CancellationToken ct);
    Task<SqlResult<JsonElement>> TodayAsync(int actor, int userId, CancellationToken ct);
    Task<SqlResult<JsonElement>> SignInsAsync(int actor, int userId, int page, int pageSize, string? search, CancellationToken ct); // [23-12-2026] + search
    /// <summary>[23-12-2026] Change 024: the last 10 changes of a person (who, when, old -> new), newest first.</summary>
    Task<SqlResult<JsonElement>> ChangesAsync(int actor, int userId, CancellationToken ct);
    Task<SqlResult<JsonElement>> ListsAsync(CancellationToken ct);
    Task<SqlResult<JsonElement>> SchoolsAsync(int actor, string? search, CancellationToken ct);
    /// <summary>[28-12-2026] Change 053: each role the actor may give: the Developer's number and how many are switched on
    /// now; the constituencies already at their Coordinator number (the Add / change form).</summary>
    Task<SqlResult<JsonElement>> RoleRoomAsync(int actor, CancellationToken ct);
    Task<SqlResult<JsonElement>> CreateAsync(int actor, UserSaveRequest request, PhotoFile photo, SecretFile? proof, string? ip, CancellationToken ct);            // [20-12-2026] + photo; [24-12-2026] + proof
    Task<SqlResult<JsonElement>> UpdateAsync(int actor, int userId, UserSaveRequest request, PhotoFile? photo, SecretFile? proof, string? ip, CancellationToken ct); // [20-12-2026] + photo; [24-12-2026] + proof
    Task<SqlResult<JsonElement>> SetActiveAsync(int actor, int userId, UserActiveRequest request, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> NewPasswordAsync(int actor, int userId, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> SignOutAsync(int actor, int userId, string? ip, CancellationToken ct);
    // [20-12-2026] Profile (every role) and photos
    Task<SqlResult<JsonElement>> MeAsync(int actor, CancellationToken ct);
    Task<SqlResult<JsonElement>> MeUpdateAsync(int actor, MeUpdateRequest request, SecretFile? proof, string? ip, CancellationToken ct);   // [24-12-2026] + proof
    Task<SqlResult<JsonElement>> MePhotoAsync(int actor, PhotoFile photo, string? ip, CancellationToken ct);
    Task<SqlResult<JsonElement>> MeThemeAsync(int actor, string theme, CancellationToken ct);   // [02-01-2027] change 058
    Task<SqlResult<JsonElement>> PhotoAsync(int actor, long fileId, bool small, string? ip, CancellationToken ct);   // [24-12-2026] + ip (an Aadhaar proof's opening is logged)
}

/// <summary>
/// [18-12-2026] New. User management. Every call goes to a procedure that checks again who may see or change whom
/// (dbo.TNS_FN_ManageableUsers); actor = the signed-in person, taken from the sign-in, never from the browser.
/// Answers pass through as the procedures write them (no reshaping). Stateless: singleton.
/// </summary>
/// [22-12-2026] change 023: the Aadhaar number goes to the procedure only as DataCrypto.Aadhaar makes it (never plain).
public sealed class EducationUsersRepository(IDataAccess db, IPasswordHasher<object> hasher, MailOutbox outbox, MailHeadings headings, DataCrypto crypto)   // [27-12-2026] + headings
    : IEducationUsersRepository, ISessionThemeSource   // [02-01-2027] + ISessionThemeSource
{
    // [02-01-2027] change 060: procedure names without numbers (was TNS_009_SP_Users, TNS_010_SP_Lists, TNS_012_SP_Files)
    private const string Users = "dbo.TNS_SP_Users";
    private const string Lists = "dbo.TNS_SP_Lists";
    private const string Files = "dbo.TNS_SP_Files";   // [20-12-2026] who may open a photo
    // a mailed password: no look-alike characters (0 O, 1 l I), so it is easy to type from the mail
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";

    public Task<SqlResult<JsonElement>> ListAsync(int actor, PagedRequest r, CancellationToken ct) =>
        Run(Users, "list", new { actorUserId = actor, r.Page, r.PageSize, r.Search, r.Sort, r.Filters }, ct);

    public Task<SqlResult<JsonElement>> GetAsync(int actor, int userId, CancellationToken ct) =>
        Run(Users, "get", new { actorUserId = actor, userId }, ct);

    public Task<SqlResult<JsonElement>> TodayAsync(int actor, int userId, CancellationToken ct) =>
        Run(PresenceTracker.Procedure, "today", new { actorUserId = actor, userId }, ct);

    // [23-12-2026] change 024: TNS_SP_Users 'changes' (own, or a person the actor may see; the SQL checks)
    public Task<SqlResult<JsonElement>> ChangesAsync(int actor, int userId, CancellationToken ct) =>
        Run(Users, "changes", new { actorUserId = actor, userId }, ct);

    // [23-12-2026] + search (owner: Profile table search): the SP matches device, internet address, status words and date
    public Task<SqlResult<JsonElement>> SignInsAsync(int actor, int userId, int page, int pageSize, string? search, CancellationToken ct) =>
        Run(Users, "history", new { actorUserId = actor, userId, page, pageSize, search }, ct);

    public Task<SqlResult<JsonElement>> ListsAsync(CancellationToken ct) => Run(Lists, "all", new { }, ct);

    public Task<SqlResult<JsonElement>> SchoolsAsync(int actor, string? search, CancellationToken ct) =>
        Run(Lists, "schools", new { actorUserId = actor, search }, ct);

    // [28-12-2026] change 053: TNS_SP_Users 'role-room' (read only; the roles the actor may give, by create's own rule)
    public Task<SqlResult<JsonElement>> RoleRoomAsync(int actor, CancellationToken ct) =>
        Run(Users, "role-room", new { actorUserId = actor }, ct);

    /// <summary>New account: a random first password, kept only as a hash; the welcome mail carries it (encrypted).</summary>
    /// <summary>[20-12-2026] + photo: already checked and stored by PhotoStore; the procedure records it with the account.</summary>
    public async Task<SqlResult<JsonElement>> CreateAsync(int actor, UserSaveRequest r, PhotoFile photo, SecretFile? proof, string? ip, CancellationToken ct)
    {
        var password = RandomNumberGenerator.GetString(Alphabet, 10);
        var mail = outbox.Pack(EmailTemplates.AccountCreated(await headings.ForAsync(DomainCodes.Education, ct), r.Name.Trim(), RoleName(r.RoleId),
                                                             r.Email.Trim().ToLowerInvariant(), password));   // [27-12-2026] + heading
        var a = crypto.Aadhaar(r.Aadhaar);   // [22-12-2026] change 023
        var result = await Run(Users, "create", new
        {
            actorUserId = actor, r.RoleId, r.Name, r.Email, r.Phone, r.ConstituencyId, r.SchoolId,
            passwordHash = hasher.HashPassword(new object(), password), mail, ipAddress = ip, file = photo, proof,   // [24-12-2026] + proof (change 031)
            aadhaarEnc = a?.Enc, aadhaarHash = a?.Hash, aadhaarLast4 = a?.Last4, r.Address, r.Area, r.City, r.DistrictId, r.Pincode, r.GenderId   // [25-12-2026] + GenderId (change 033)
        }, ct);
        if (result.IsSuccess) outbox.Wake();   // the procedure queued the mail: send it now
        return result;
    }

    public Task<SqlResult<JsonElement>> UpdateAsync(int actor, int userId, UserSaveRequest r, PhotoFile? photo, SecretFile? proof, string? ip, CancellationToken ct)
    {
        var a = crypto.Aadhaar(r.Aadhaar);   // [22-12-2026] change 023 (null = keep the saved number)
        return Run(Users, "update", new
        {
            actorUserId = actor, userId, r.RoleId, r.Name, r.Email, r.Phone, r.ConstituencyId, r.SchoolId, r.RowVer, ipAddress = ip, file = photo, proof,   // [20-12-2026] + file; [24-12-2026] + proof (change 031)
            aadhaarEnc = a?.Enc, aadhaarHash = a?.Hash, aadhaarLast4 = a?.Last4, r.Address, r.Area, r.City, r.DistrictId, r.Pincode, r.GenderId   // [25-12-2026] + GenderId (change 033)
        }, ct);
    }

    public Task<SqlResult<JsonElement>> SetActiveAsync(int actor, int userId, UserActiveRequest r, string? ip, CancellationToken ct) =>
        Run(Users, "set-active", new { actorUserId = actor, userId, r.IsActive, r.Reason, ipAddress = ip }, ct);

    /// <summary>"Send a new password": the mail needs the person's name and e-mail, so they are read first (same rights check).</summary>
    public async Task<SqlResult<JsonElement>> NewPasswordAsync(int actor, int userId, string? ip, CancellationToken ct)
    {
        var person = await GetAsync(actor, userId, ct);
        if (!person.IsSuccess) return person;
        var password = RandomNumberGenerator.GetString(Alphabet, 10);
        var mail = outbox.Pack(EmailTemplates.NewPassword(await headings.ForAsync(DomainCodes.Education, ct), person.Data.GetProperty("name").GetString()!,   // [27-12-2026] + heading
                                                          person.Data.GetProperty("email").GetString()!, password));
        var result = await Run(Users, "reset-password", new
        {
            actorUserId = actor, userId, passwordHash = hasher.HashPassword(new object(), password), mail, ipAddress = ip
        }, ct);
        if (result.IsSuccess) outbox.Wake();
        return result;
    }

    public Task<SqlResult<JsonElement>> SignOutAsync(int actor, int userId, string? ip, CancellationToken ct) =>
        Run(Users, "sign-out", new { actorUserId = actor, userId, ipAddress = ip }, ct);

    // ── [20-12-2026] Profile: always the signed-in person's OWN record (actor), whatever the browser sends ──

    public Task<SqlResult<JsonElement>> MeAsync(int actor, CancellationToken ct) => Run(Users, "me", new { actorUserId = actor }, ct);

    /// <summary>
    /// [02-01-2027] The theme that goes with the sign-in and page-load answers (ISessionThemeSource): the same "me" read as the
    /// profile (one indexed row, ~0.3 ms, nothing written), only its theme kept. Any problem = none (the profile brings it later).
    /// </summary>
    public async Task<string?> ThemeAsync(int accountId, CancellationToken ct)
    {
        try
        {
            var me = await MeAsync(accountId, ct);
            return me.IsSuccess && me.Data.ValueKind == JsonValueKind.Object && me.Data.TryGetProperty("theme", out var t)
                   && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        }
        catch (DataAccessException)
        {
            return null;
        }
    }

    public Task<SqlResult<JsonElement>> MeUpdateAsync(int actor, MeUpdateRequest r, SecretFile? proof, string? ip, CancellationToken ct)
    {
        var a = crypto.Aadhaar(r.Aadhaar);   // [22-12-2026] change 023 (null = keep the saved number)
        return Run(Users, "me-update", new
        {
            actorUserId = actor, r.Name, r.Phone, r.RowVer, ipAddress = ip, proof,   // [24-12-2026] + proof (change 031)
            aadhaarEnc = a?.Enc, aadhaarHash = a?.Hash, aadhaarLast4 = a?.Last4, r.Address, r.Area, r.City, r.DistrictId, r.Pincode, r.GenderId   // [25-12-2026] + GenderId (change 033)
        }, ct);
    }

    public Task<SqlResult<JsonElement>> MePhotoAsync(int actor, PhotoFile photo, string? ip, CancellationToken ct) =>
        Run(Users, "me-photo", new { actorUserId = actor, file = photo, ipAddress = ip }, ct);

    /// <summary>[02-01-2027] Change 058: my theme (light | dark | system) in dbo.UserPreferences; not audited (a look, not a change of data).</summary>
    public Task<SqlResult<JsonElement>> MeThemeAsync(int actor, string theme, CancellationToken ct) =>
        Run(Users, "me-theme", new { actorUserId = actor, theme }, ct);

    /// <summary>[20-12-2026] A photo, only for its person and the people who manage them (else FILE_NOT_FOUND). small = the 128 px copy.</summary>
    public Task<SqlResult<JsonElement>> PhotoAsync(int actor, long fileId, bool small, string? ip, CancellationToken ct) =>
        Run(Files, "get", new { actorUserId = actor, fileId, small, ipAddress = ip }, ct);   // [24-12-2026] + ip (change 031)

    private Task<SqlResult<JsonElement>> Run(string procedure, string queryType, object input, CancellationToken ct) =>
        db.ExecuteAsync<JsonElement>(DomainCodes.Education, procedure, queryType, input, ct);

    private static string RoleName(byte roleId) => roleId switch
    {
        2 => "Super Admin",
        3 => "Admin",
        4 => "Coordinator",
        6 => "Gate Officer",   // [25-12-2026] change 032
        _ => "Staff",
    };
}
