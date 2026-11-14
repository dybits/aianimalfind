-- Checks the access roles of the Auth database. Run as a database administrator after auth-roles.sql:
--   sqlcmd -I -b -d <auth database> -i db/security/verify-auth-roles.sql
-- Every statement below is run as a temporary user that is a member of one role, and the result is compared
-- with what the role is supposed to allow. Every statement runs in its own transaction that is rolled back,
-- and the temporary users are dropped at the end, so the database is left unchanged. The script ends with an
-- error if any check fails. The masking checks need at least one account, so load db/seed/auth-seed.sql first.
SET NOCOUNT ON;
SET XACT_ABORT OFF;

DECLARE @tests TABLE (
    Id int IDENTITY PRIMARY KEY, RoleName sysname, Allowed bit, Title nvarchar(200), Statement nvarchar(max),
    Actual bit NULL, ErrorNumber int NULL);

INSERT INTO @tests (RoleName, Allowed, Title, Statement) VALUES
-- The running service: rows yes, structure no.
('auth_app', 1, 'read accounts', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, Email, PasswordHash) FROM auth.Users;'),
('auth_app', 1, 'write a row', N'INSERT INTO auth.GoogleSignInRedemptions (Nonce, RedeemedAt, ExpiresAt) VALUES (HASHBYTES(''SHA2_256'', N''verify''), SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());'),
('auth_app', 1, 'read real e-mail addresses (UNMASK)', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = Email FROM auth.Users WHERE Email IS NOT NULL; IF @e LIKE N''_XXX@XXXX.com'' THROW 50010, ''the service reads masked addresses'', 1;'),
('auth_app', 1, 'update a row', N'UPDATE auth.Users SET AccessFailedCount = AccessFailedCount WHERE 1 = 0;'),
('auth_app', 1, 'delete a row', N'DELETE FROM auth.GoogleSignInRedemptions WHERE 1 = 0;'),
('auth_app', 1, 'link a user to a role', N'DELETE FROM auth.UserRoles WHERE 1 = 0;'),
('auth_app', 1, 'take the application lock', N'DECLARE @r int; EXEC @r = sp_getapplock @Resource = N''auth.role-membership'', @LockMode = N''Exclusive'', @LockOwner = N''Transaction'', @LockTimeout = 0; IF @r < 0 THROW 50000, ''lock refused'', 1;'),
('auth_app', 0, 'create a table', N'CREATE TABLE auth.VerifyTable (Id int);'),
('auth_app', 0, 'add a column', N'ALTER TABLE auth.Users ADD VerifyColumn int NULL;'),
('auth_app', 0, 'drop a table', N'DROP TABLE auth.UserTokens;'),
('auth_app', 0, 'drop an index', N'DROP INDEX UX_Users_NormalizedEmail ON auth.Users;'),
('auth_app', 0, 'drop a constraint', N'ALTER TABLE auth.UserErasures DROP CONSTRAINT CK_UserErasures_Done;'),
('auth_app', 0, 'empty a table with TRUNCATE', N'TRUNCATE TABLE auth.UserTokens;'),
('auth_app', 0, 'add a role to the reference table', N'INSERT INTO auth.Roles (Id, Name, NormalizedName) VALUES (NEWID(), N''Root'', N''ROOT'');'),
('auth_app', 0, 'rename a role', N'UPDATE auth.Roles SET Name = N''Root'' WHERE 1 = 0;'),
('auth_app', 0, 'change the migration history', N'DELETE FROM auth.__EFMigrationsHistory WHERE 1 = 0;'),
('auth_app', 0, 'create a database user', N'CREATE USER verify_intruder WITHOUT LOGIN;'),
('auth_app', 0, 'give itself the migrator role', N'ALTER ROLE auth_migrator ADD MEMBER verify_auth_app;'),
('auth_app', 0, 'grant a permission', N'GRANT SELECT ON SCHEMA::auth TO public;'),
-- The migrator: structure of schema auth yes, users and other schemas no.
('auth_migrator', 1, 'create a table in schema auth', N'CREATE TABLE auth.VerifyTable (Id int NOT NULL PRIMARY KEY);'),
('auth_migrator', 1, 'add a column', N'ALTER TABLE auth.Users ADD VerifyColumn int NULL;'),
('auth_migrator', 1, 'create an index', N'CREATE INDEX IX_Verify ON auth.Users (CreatedAt);'),
('auth_migrator', 1, 'record a migration', N'INSERT INTO auth.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (N''99999999999999_Verify'', N''verify'');'),
('auth_migrator', 1, 'create a view in schema auth', N'CREATE VIEW auth.vw_Verify AS SELECT Id FROM auth.Users;'),
('auth_migrator', 0, 'create a table in schema dbo', N'CREATE TABLE dbo.VerifyTable (Id int);'),
('auth_migrator', 0, 'create a schema', N'CREATE SCHEMA verify_schema;'),
('auth_migrator', 0, 'create a database user', N'CREATE USER verify_intruder WITHOUT LOGIN;'),
('auth_migrator', 0, 'add a member to a role', N'ALTER ROLE auth_app ADD MEMBER verify_auth_reporting;'),
-- Reporting: reads without secrets, no writes.
('auth_reporting', 1, 'read accounts without secrets', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, Email, EmailConfirmed, CreatedAt) FROM auth.Users;'),
('auth_reporting', 1, 'read roles of users', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(ur.UserId, r.Name) FROM auth.UserRoles ur JOIN auth.Roles r ON r.Id = ur.RoleId;'),
('auth_reporting', 1, 'read sessions without the stamp', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, UserId, ExpiresAt, RevokedAt) FROM auth.RefreshSessions;'),
('auth_reporting', 1, 'read the user directory view', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(UserId, Roles, HasPassword, ActiveSessions) FROM auth.vw_UserDirectory;'),
('auth_reporting', 1, 'read the account deletions view', N'DECLARE @n int; SELECT @n = COUNT(*) FROM auth.vw_AccountDeletions WHERE Over30Days = 1;'),
('auth_reporting', 1, 'see e-mail addresses masked in the table', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = Email FROM auth.Users WHERE Email IS NOT NULL; IF @e NOT LIKE N''_XXX@XXXX.com'' THROW 50011, ''the address is not masked'', 1;'),
('auth_reporting', 1, 'see e-mail addresses masked in the normalised column', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = NormalizedEmail FROM auth.Users WHERE NormalizedEmail IS NOT NULL; IF @e NOT LIKE N''_XXX@XXXX.com'' THROW 50011, ''the address is not masked'', 1;'),
('auth_reporting', 1, 'see e-mail addresses masked through the view', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = Email FROM auth.vw_UserDirectory WHERE Email IS NOT NULL; IF @e NOT LIKE N''_XXX@XXXX.com'' THROW 50011, ''the address is not masked'', 1;'),
('auth_reporting', 0, 'read password hashes', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = PasswordHash FROM auth.Users;'),
('auth_reporting', 0, 'read all columns of accounts', N'DECLARE @n int; SELECT @n = COUNT(*) FROM (SELECT TOP (1) * FROM auth.Users) AS q;'),
('auth_reporting', 0, 'read refresh token hashes', N'DECLARE @v varbinary(32); SELECT TOP (1) @v = TokenHash FROM auth.RefreshTokens;'),
('auth_reporting', 0, 'read verification token hashes', N'DECLARE @v varbinary(32); SELECT TOP (1) @v = TokenHash FROM auth.EmailVerificationTokens;'),
('auth_reporting', 0, 'read Google account ids', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = ProviderKey FROM auth.UserLogins;'),
('auth_reporting', 0, 'update a row', N'UPDATE auth.Users SET EmailConfirmed = 1 WHERE 1 = 0;'),
('auth_reporting', 0, 'insert a row', N'INSERT INTO auth.UserRoles (UserId, RoleId) SELECT TOP (0) Id, Id FROM auth.Users;'),
('auth_reporting', 0, 'delete a row', N'DELETE FROM auth.RefreshSessions WHERE 1 = 0;');

DECLARE @drop nvarchar(max) = N'';
SELECT @drop += N'DROP USER ' + QUOTENAME(name) + N';' FROM sys.database_principals WHERE name LIKE N'verify[_]auth[_]%';
EXEC sys.sp_executesql @drop; -- left over from an interrupted run

CREATE USER verify_auth_app WITHOUT LOGIN;
CREATE USER verify_auth_migrator WITHOUT LOGIN;
CREATE USER verify_auth_reporting WITHOUT LOGIN;
ALTER ROLE auth_app ADD MEMBER verify_auth_app;
ALTER ROLE auth_migrator ADD MEMBER verify_auth_migrator;
ALTER ROLE auth_reporting ADD MEMBER verify_auth_reporting;

DECLARE @id int = 0, @user sysname, @sql nvarchar(max), @ok bit, @error int;
WHILE 1 = 1
BEGIN
    SELECT TOP (1) @id = Id, @user = N'verify_' + RoleName, @sql = Statement FROM @tests WHERE Id > @id ORDER BY Id;
    IF @@ROWCOUNT = 0 BREAK;

    SELECT @ok = 1, @error = NULL;
    EXECUTE AS USER = @user;
    BEGIN TRANSACTION; -- every check is undone, whether it was allowed or refused
    BEGIN TRY
        EXEC sys.sp_executesql @sql;
    END TRY
    BEGIN CATCH
        SELECT @ok = 0, @error = ERROR_NUMBER();
    END CATCH;
    IF @@TRANCOUNT > 0 ROLLBACK;
    REVERT;

    UPDATE @tests SET Actual = @ok, ErrorNumber = @error WHERE Id = @id;
END;

DROP USER verify_auth_app;
DROP USER verify_auth_migrator;
DROP USER verify_auth_reporting;

SELECT RoleName AS [Role], Title AS [Check],
       CASE Allowed WHEN 1 THEN 'allowed' ELSE 'refused' END AS [Expected],
       CASE Actual WHEN 1 THEN 'allowed' WHEN 0 THEN 'refused (error ' + CAST(ErrorNumber AS varchar(10)) + ')' ELSE 'not run' END AS [Actual],
       CASE WHEN Actual = Allowed THEN 'PASS' ELSE 'FAIL' END AS [Result]
FROM @tests ORDER BY Id;

DECLARE @failed int = (SELECT COUNT(*) FROM @tests WHERE Actual IS NULL OR Actual <> Allowed);
DECLARE @total int = (SELECT COUNT(*) FROM @tests);
PRINT CONCAT(@total - @failed, ' of ', @total, ' checks passed.');
IF @failed > 0 THROW 50002, 'Some role checks failed.', 1;
