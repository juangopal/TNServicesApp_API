# Database scripts (reference only)

These are plain `.sql` files kept with the project so every database change the app team made is written down and can be reviewed. They do nothing by themselves.

**Structure:** one database per domain, and no common database.

| Domain | Database |
|---|---|
| Education | `GradeManagementSystem` (its own `Staff_Profile`, `UserSessions`, logs and education data) |

| File | Status | What it does |
|---|---|---|
| `Education/001_Security_Fixes.sql` | Applied 26-11-2026 | Stopped passwords and personal data being written to `LogDetails`, and raw SQL errors reaching users. |
| `Education/002_TR_Staff_Profile_SecurityChange.sql` | Applied 27-11-2026 | **The only trigger.** Deactivating a staff member, or changing their password, role or e-mail, ends their active sessions in `UserSessions` (`IsActive = 0`, `Token = '[revoked]'`) and writes an audit row to `LogDetails`. This works for any change, including direct SSMS edits. |

| `Education/003_TNS_006_SignIn_Return_IsActive.sql` | Applied 27-11-2026 | **Only change:** `TNS_006_SP_Staff_Register` query type `sign-in` now also returns `IsActive`, so the API can refuse inactive accounts. The rest of the procedure is unchanged. |

Backups were taken on 27-11-2026 in the SQL Server backup folder:
- `GradeManagementSystem_PreAuthRework_20261127.bak`
- `TNServicesCore_BeforeDrop_20261127.bak`: the shared database that was created by mistake and then removed. It's kept only in case it's ever needed.
