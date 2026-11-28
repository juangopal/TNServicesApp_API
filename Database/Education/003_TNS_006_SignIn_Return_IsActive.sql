SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
/* =====================================================================
   003_TNS_006_SignIn_Return_IsActive.sql   (GradeManagementSystem)
   ONLY change: query type 'sign-in' now also returns IsActive, so the API
   can refuse inactive accounts. Everything else is the procedure as it was.
   ===================================================================== */
USE GradeManagementSystem;
GO



CREATE OR ALTER PROCEDURE [dbo].[TNS_006_SP_Staff_Register](
	@QueryType VARCHAR(50),
	@QueryJSON VARCHAR(MAX),
	@OutJSON NVARCHAR(MAX) OUTPUT,
	@OutStatus NVARCHAR(20) OUTPUT
)
AS
BEGIN
	SET NOCOUNT ON;

	BEGIN TRY
		--inserting log data
		EXEC TNS_005_SP_Log_Monitoring 'TNS_006_SP_Staff_Register', NULL; -- payload not logged (contains credentials)

		--inserting data process
		IF @QueryType = 'new-user'
		BEGIN
			BEGIN TRANSACTION;
			INSERT INTO Staff_Profile
			(
				Phone, Password, RoleId, Name, Area, District, Pincode, Email, Role, IsActive, Gender
			)
			SELECT
				J.Phone,
				J.Password,
				J.RoleId,
				J.Name,
				J.Area,
				J.District,
				J.Pincode,
				J.Email,
				J.Role,
				J.IsActive,
				G.Code
			FROM OPENJSON(@QueryJSON)
			WITH
			(
				Phone VARCHAR(10) '$.phone',
				Password VARCHAR(255) '$.password',
				RoleId TINYINT '$.roleId',
				Name VARCHAR(100) '$.name',
				Area VARCHAR(50) '$.area',
				District VARCHAR(50) '$.district',
				Pincode CHAR(6) '$.pincode',
				Email VARCHAR(80) '$.email',
				Role VARCHAR(50) '$.role',
				IsActive TINYINT '$.isActive',
				Gender VARCHAR(10) '$.gender'
			) J
			INNER JOIN Gender G ON G.Name = J.Gender

			--success response
			SET @OutStatus = 'pass';
			SET @OutJSON = (
				SELECT JSON_VALUE(@QueryJSON, '$.name') as Name, 'New Profile Created Successfully' AS message
				FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
			);

			COMMIT TRANSACTION;
		END
		ELSE IF @QueryType = 'user-exist'
		BEGIN
			IF EXISTS(SELECT Email FROM Staff_Profile WHERE Email = JSON_VALUE(@QueryJSON, '$.email'))
			BEGIN	
				SET @OutStatus = 'pass';
				SET @OutJSON =
				(
					SELECT CAST(1 AS BIT) AS userExists
					FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
				);
			END
			ELSE
			BEGIN
				SET @OutStatus = 'fail';
				SET @OutJSON =
				(
					SELECT CAST(0 AS BIT) AS userExists
					FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
				);
			END
		END
		ELSE IF @QueryType = 'sign-in'
		BEGIN
			-- 1. Fix the JSON key to match the FE payload
			DECLARE @Email VARCHAR(100) = JSON_VALUE(@QueryJSON, '$.username'); 
    
			IF EXISTS(SELECT Email FROM Staff_Profile WHERE Email = @Email)
			BEGIN
				-- 2. Wrap the data in the standard format
				DECLARE @UserData NVARCHAR(MAX);
        
				SET @UserData = (
					SELECT Phone, Password, Name, Email, Area, District, Pincode, Role, IsActive  -- [27-11-2026] IsActive added: API refuses inactive accounts at sign-in
					FROM Staff_Profile WHERE Email = @Email
					FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
				);

				SET @OutJSON = JSON_OBJECT('data': JSON_QUERY(@UserData), 'message': 'User found');
				SET @OutStatus = 'pass';
			END
			ELSE
			BEGIN
				SET @OutStatus = 'fail';
				SET @OutJSON = JSON_OBJECT('data': NULL, 'message': 'Invalid credentials');
			END
		END

	END TRY
	BEGIN CATCH
		IF XACT_STATE() <> 0
			ROLLBACK TRANSACTION;
		SET @OutStatus = 'fail';
		SET @OutJSON = (
			SELECT ERROR_MESSAGE() as message
			FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
		);
	END CATCH

	--sending final payload response
	SELECT 
		@OutStatus AS outStatus,
		JSON_QUERY(@OutJSON) AS outJSON
	FOR JSON PATH, WITHOUT_ARRAY_WRAPPER;
END


GO
