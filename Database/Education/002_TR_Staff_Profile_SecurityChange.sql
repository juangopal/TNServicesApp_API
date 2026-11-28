SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
/* =====================================================================
   002_TR_Staff_Profile_SecurityChange.sql   (GradeManagementSystem)
   ---------------------------------------------------------------------
   WHY a trigger: this rule must hold for EVERY way Staff_Profile is
   changed (API, SSMS edits, future tools), not only through a procedure.

   When a staff member is DEACTIVATED, their PASSWORD changes, their ROLE
   changes or their EMAIL (login id) changes → every active session in
   dbo.UserSessions ends immediately (same way TNS_007 'logout' ends one:
   IsActive = 0, Token = '[revoked]'). Otherwise a deactivated person or a
   leaked password would keep working until the token expires.

   Set-based (multi-row safe), no cursors. Writes one audit row per staff
   member to LogDetails (no passwords or tokens).
   Idempotent: CREATE OR ALTER.
   ===================================================================== */
USE GradeManagementSystem;
GO

CREATE OR ALTER TRIGGER dbo.TR_Staff_Profile_SecurityChange
ON dbo.Staff_Profile
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT (UPDATE(IsActive) OR UPDATE(Password) OR UPDATE(RoleId) OR UPDATE(Role) OR UPDATE(Email)) RETURN;

    DECLARE @Changed TABLE (Email VARCHAR(80) PRIMARY KEY, Reason VARCHAR(30) NOT NULL);

    INSERT INTO @Changed (Email, Reason)
    SELECT d.Email,
           CASE WHEN i.Email IS NULL                          THEN 'email_changed'
                WHEN i.IsActive = 0 AND d.IsActive <> 0       THEN 'deactivated'
                WHEN i.RoleId <> d.RoleId OR i.Role <> d.Role THEN 'role_changed'
                ELSE 'password_changed' END
    FROM deleted d
    LEFT JOIN inserted i ON i.Email = d.Email
    WHERE i.Email IS NULL
       OR (i.IsActive = 0 AND d.IsActive <> 0)
       OR i.RoleId <> d.RoleId OR i.Role <> d.Role
       OR CAST(i.Password AS VARBINARY(255)) <> CAST(d.Password AS VARBINARY(255));   -- case-sensitive

    IF @@ROWCOUNT = 0 RETURN;

    UPDATE s
    SET IsActive = 0,
        RevokedAt = SYSUTCDATETIME(),
        RevokedReason = c.Reason,
        Token = N'[revoked]'
    FROM dbo.UserSessions s
    JOIN @Changed c ON s.UserId = c.Email
    WHERE s.IsActive = 1;

    INSERT INTO dbo.LogDetails (FileName, JsonData)
    SELECT 'TR_Staff_Profile_SecurityChange',
           (SELECT 'sessions_revoked' AS event, c.Email AS staff, c.Reason AS reason FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)
    FROM @Changed c;
END
GO

PRINT 'TR_Staff_Profile_SecurityChange ready.';
GO
