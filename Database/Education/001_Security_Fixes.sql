SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;  -- required for filtered indexes; procs/triggers capture this setting
GO
/* =====================================================================
   Education/001_Security_Fixes.sql   (database: GradeManagementSystem)
   ---------------------------------------------------------------------
   1. Stop writing passwords / full personal data into LogDetails.
   2. Stop returning raw SQL error text to clients (generic message +
      error detail saved to LogErrorDetails instead).
   3. Redact password values already stored in LogDetails.
   4. Summary procs return explicit columns (no SELECT *).
   5. Supporting indexes for analysis queries.

   Login/session objects (Staff_Profile sign-in, TNS_007, UserSessions)
   are now LEGACY — login lives in TNServicesCore. They are left in place
   (not dropped) so no data is lost.
   ===================================================================== */
USE GradeManagementSystem;
GO

/* ---------- 3. Redact passwords already captured in logs ---------- */
UPDATE dbo.LogDetails
SET JsonData = JSON_MODIFY(JsonData, '$.password', '[redacted]')
WHERE ISJSON(JsonData) = 1 AND JSON_VALUE(JsonData, '$.password') IS NOT NULL;
GO

/* ---------- 4. Summary procs: explicit columns ---------- */
CREATE OR ALTER PROCEDURE dbo.TNS_001_SP_SSLCSummary
(
    @QueryType VARCHAR(50),
    @QueryJSON NVARCHAR(MAX),
    @OutStatus VARCHAR(10) OUTPUT,
    @OutJSON   NVARCHAR(MAX) OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    BEGIN TRY
        IF @QueryType = 'SSLC_Summary'
        BEGIN
            SET @OutStatus = 'pass';
            SET @OutJSON = ISNULL((SELECT RegisterId, MediumId, MediumName, Name, Total, GenderId, Gender, Area, District
                                   FROM dbo.VE_SSLC_Student_Details FOR JSON PATH), '[]');
        END
        ELSE
        BEGIN
            SET @OutStatus = 'fail';
            SET @OutJSON = (SELECT 'INVALID_INPUT' AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        END
    END TRY
    BEGIN CATCH
        INSERT INTO dbo.LogErrorDetails (FileName, JsonData, ErrorDetails)
        VALUES ('TNS_001_SP_SSLCSummary', NULL, CONCAT(ERROR_NUMBER(), ': ', ERROR_MESSAGE()));
        SET @OutStatus = 'fail';
        SET @OutJSON = (SELECT 'DB_ERROR' AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.TNS_002_SP_HSCSummary
(
    @QueryType VARCHAR(50),
    @QueryJSON NVARCHAR(MAX),
    @OutStatus VARCHAR(10) OUTPUT,
    @OutJSON   NVARCHAR(MAX) OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    BEGIN TRY
        IF @QueryType = 'HSC_Summary'
        BEGIN
            SET @OutStatus = 'pass';
            SET @OutJSON = ISNULL((SELECT RegisterId, GroupId, MediumId, MediumName, GroupName, Name, Total, GenderId, Gender, Area, District
                                   FROM dbo.VE_HSLC_Students_Details FOR JSON PATH), '[]');
        END
        ELSE
        BEGIN
            SET @OutStatus = 'fail';
            SET @OutJSON = (SELECT 'INVALID_INPUT' AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        END
    END TRY
    BEGIN CATCH
        INSERT INTO dbo.LogErrorDetails (FileName, JsonData, ErrorDetails)
        VALUES ('TNS_002_SP_HSCSummary', NULL, CONCAT(ERROR_NUMBER(), ': ', ERROR_MESSAGE()));
        SET @OutStatus = 'fail';
        SET @OutJSON = (SELECT 'DB_ERROR' AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    END CATCH
END
GO

/* ---------- 1 + 2. Register procs: log only the RegisterId, generic errors ---------- */
CREATE OR ALTER PROCEDURE dbo.TNS_003_SP_SSLC_Register
(
    @QueryType VARCHAR(50),
    @QueryJSON NVARCHAR(MAX),
    @OutJSON   NVARCHAR(MAX) OUTPUT,
    @OutStatus NVARCHAR(20) OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @RegisterId INT = TRY_CAST(JSON_VALUE(@QueryJSON, '$.registerId') AS INT);

    BEGIN TRY
        IF ISJSON(@QueryJSON) <> 1 OR @RegisterId IS NULL THROW 52000, 'INVALID_INPUT', 1;
        IF @QueryType <> 'insert' THROW 52000, 'UNSUPPORTED_QUERY_TYPE', 1;

        -- Audit WITHOUT personal data (only the register number + operation)
        INSERT INTO dbo.LogDetails (FileName, JsonData)
        VALUES ('TNS_003_SP_SSLC_Register', (SELECT @RegisterId AS registerId, @QueryType AS op FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

        IF EXISTS (SELECT 1 FROM dbo.SSLC_PROFILES WHERE RegisterId = @RegisterId) THROW 52001, 'DUPLICATE', 1;

        BEGIN TRANSACTION;

        INSERT INTO dbo.SSLC_PROFILES (RegisterId, Total, Name, Medium, DateOfBirth, Gender, Phoneno, School, Area, District, Pincode, SchoolType)
        SELECT J.RegisterId, J.Total, J.Name, M.Code, J.DateOfBirth, G.Code, J.Phoneno, J.School, J.Area, J.District, J.Pincode, J.SchoolType
        FROM OPENJSON(@QueryJSON) WITH (
            RegisterId INT '$.registerId', Total INT '$.total', Name NVARCHAR(200) '$.name',
            Medium VARCHAR(25) '$.medium', DateOfBirth DATE '$.dateOfBirth', Gender VARCHAR(10) '$.gender',
            Phoneno VARCHAR(10) '$.phone', School NVARCHAR(MAX) '$.school', Area NVARCHAR(MAX) '$.area',
            District NVARCHAR(100) '$.district', Pincode CHAR(6) '$.pincode', SchoolType TINYINT '$.schoolType') J
        INNER JOIN dbo.Mediums M ON M.Name = J.Medium
        INNER JOIN dbo.Gender  G ON G.Name = J.Gender;

        IF @@ROWCOUNT = 0 THROW 52002, 'INVALID_LOOKUP', 1;   -- unknown medium / gender

        INSERT INTO dbo.SSLC_Marks (RegisterId, SubCode, Mark)
        SELECT @RegisterId, SubCode, Mark
        FROM OPENJSON(@QueryJSON, '$.marks') WITH (SubCode TINYINT '$.code', Mark TINYINT '$.mark');

        COMMIT TRANSACTION;

        SET @OutStatus = 'pass';
        SET @OutJSON = (SELECT 'OK' AS code, 'Inserted successfully' AS message,
                               JSON_QUERY((SELECT @RegisterId AS registerId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)) AS data
                        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        SET @OutStatus = 'fail';
        IF ERROR_NUMBER() BETWEEN 52000 AND 52999
            SET @OutJSON = (SELECT ERROR_MESSAGE() AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        ELSE
        BEGIN
            INSERT INTO dbo.LogErrorDetails (FileName, JsonData, ErrorDetails)
            VALUES ('TNS_003_SP_SSLC_Register', (SELECT @RegisterId AS registerId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                    CONCAT(ERROR_NUMBER(), ': ', ERROR_MESSAGE()));
            SET @OutJSON = (SELECT CASE WHEN ERROR_NUMBER() IN (2601, 2627) THEN 'DUPLICATE'
                                        WHEN ERROR_NUMBER() = 547 THEN 'INVALID_LOOKUP'
                                        ELSE 'DB_ERROR' END AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        END
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.TNS_004_SP_HSLC_Register
(
    @QueryType VARCHAR(50),
    @QueryJSON NVARCHAR(MAX),
    @OutJSON   NVARCHAR(MAX) OUTPUT,
    @OutStatus NVARCHAR(20) OUTPUT
)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @RegisterId INT = TRY_CAST(JSON_VALUE(@QueryJSON, '$.registerId') AS INT);

    BEGIN TRY
        IF ISJSON(@QueryJSON) <> 1 OR @RegisterId IS NULL THROW 52000, 'INVALID_INPUT', 1;
        IF @QueryType <> 'insert' THROW 52000, 'UNSUPPORTED_QUERY_TYPE', 1;

        -- Audit WITHOUT personal data (only the register number + operation)
        INSERT INTO dbo.LogDetails (FileName, JsonData)
        VALUES ('TNS_004_SP_HSLC_Register', (SELECT @RegisterId AS registerId, @QueryType AS op FOR JSON PATH, WITHOUT_ARRAY_WRAPPER));

        IF EXISTS (SELECT 1 FROM dbo.HSLC_PROFILES WHERE RegisterId = @RegisterId) THROW 52001, 'DUPLICATE', 1;

        BEGIN TRANSACTION;

        INSERT INTO dbo.HSLC_PROFILES (RegisterId, GroupId, Total, Name, Medium, DateOfBirth, Gender, Phoneno, School, Area, District, Pincode, SchoolType)
        SELECT J.RegisterId, J.GroupId, J.Total, J.Name, M.Code, J.DateOfBirth, G.Code, J.Phoneno, J.School, J.Area, J.District, J.Pincode, J.SchoolType
        FROM OPENJSON(@QueryJSON) WITH (
            RegisterId INT '$.registerId', GroupId TINYINT '$.groupId', Total INT '$.total', Name NVARCHAR(200) '$.name',
            Medium VARCHAR(25) '$.medium', DateOfBirth DATE '$.dateOfBirth', Gender VARCHAR(10) '$.gender',
            Phoneno VARCHAR(10) '$.phone', School NVARCHAR(MAX) '$.school', Area NVARCHAR(MAX) '$.area',
            District NVARCHAR(100) '$.district', Pincode CHAR(6) '$.pincode', SchoolType TINYINT '$.schoolType') J
        INNER JOIN dbo.Mediums M ON M.Name = J.Medium
        INNER JOIN dbo.Gender  G ON G.Name = J.Gender;

        IF @@ROWCOUNT = 0 THROW 52002, 'INVALID_LOOKUP', 1;

        INSERT INTO dbo.HSLC_Marks (RegisterId, SubCode, Mark)
        SELECT @RegisterId, SubCode, Mark
        FROM OPENJSON(@QueryJSON, '$.marks') WITH (SubCode TINYINT '$.code', Mark TINYINT '$.mark');

        COMMIT TRANSACTION;

        SET @OutStatus = 'pass';
        SET @OutJSON = (SELECT 'OK' AS code, 'Inserted successfully' AS message,
                               JSON_QUERY((SELECT @RegisterId AS registerId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)) AS data
                        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
    END TRY
    BEGIN CATCH
        IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
        SET @OutStatus = 'fail';
        IF ERROR_NUMBER() BETWEEN 52000 AND 52999
            SET @OutJSON = (SELECT ERROR_MESSAGE() AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        ELSE
        BEGIN
            INSERT INTO dbo.LogErrorDetails (FileName, JsonData, ErrorDetails)
            VALUES ('TNS_004_SP_HSLC_Register', (SELECT @RegisterId AS registerId FOR JSON PATH, WITHOUT_ARRAY_WRAPPER),
                    CONCAT(ERROR_NUMBER(), ': ', ERROR_MESSAGE()));
            SET @OutJSON = (SELECT CASE WHEN ERROR_NUMBER() IN (2601, 2627) THEN 'DUPLICATE'
                                        WHEN ERROR_NUMBER() = 547 THEN 'INVALID_LOOKUP'
                                        ELSE 'DB_ERROR' END AS code FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        END
    END CATCH
END
GO

/* ---------- 1. Legacy staff proc: never log the payload (it contains the password hash) ---------- */
DECLARE @def NVARCHAR(MAX) = OBJECT_DEFINITION(OBJECT_ID(N'dbo.TNS_006_SP_Staff_Register'));
IF @def LIKE N'%EXEC TNS_005_SP_Log_Monitoring ''TNS_006_SP_Staff_Register'', @QueryJSON;%'
BEGIN
    SET @def = REPLACE(@def, N'EXEC TNS_005_SP_Log_Monitoring ''TNS_006_SP_Staff_Register'', @QueryJSON;',
                             N'EXEC TNS_005_SP_Log_Monitoring ''TNS_006_SP_Staff_Register'', NULL; -- payload not logged (contains credentials)');
    SET @def = REPLACE(@def, N'CREATE PROCEDURE', N'CREATE OR ALTER PROCEDURE');
    EXEC sys.sp_executesql @def;
END
GO

/* ---------- 5. Indexes for analysis filters (district / medium / gender) ---------- */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SSLC_PROFILES_District' AND object_id = OBJECT_ID(N'dbo.SSLC_PROFILES'))
    CREATE NONCLUSTERED INDEX IX_SSLC_PROFILES_District ON dbo.SSLC_PROFILES(District) INCLUDE (Total, Medium, Gender);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_HSLC_PROFILES_District' AND object_id = OBJECT_ID(N'dbo.HSLC_PROFILES'))
    CREATE NONCLUSTERED INDEX IX_HSLC_PROFILES_District ON dbo.HSLC_PROFILES(District) INCLUDE (Total, Medium, Gender, GroupId);
GO

PRINT 'Education security fixes applied.';
GO
