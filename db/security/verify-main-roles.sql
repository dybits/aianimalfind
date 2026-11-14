-- Checks the access roles of the Main database. Run as a database administrator after main-roles.sql:
--   sqlcmd -I -b -d <main database> -i db/security/verify-main-roles.sql
-- Every statement below is run as a temporary user that is a member of one role, and the result is compared
-- with what the role is supposed to allow. Every statement runs in its own transaction that is rolled back,
-- and the temporary users are dropped at the end, so the database is left unchanged. The script ends with an
-- error if any check fails. The masking checks need data, so load db/seed/main-seed.sql first.
SET NOCOUNT ON;
SET XACT_ABORT OFF;

DECLARE @tests TABLE (
    Id int IDENTITY PRIMARY KEY, RoleName sysname, Allowed bit, Title nvarchar(200), Statement nvarchar(max),
    Actual bit NULL, ErrorNumber int NULL);

INSERT INTO @tests (RoleName, Allowed, Title, Statement) VALUES
-- The running service: rows yes, structure no.
('main_app', 1, 'read listings with private columns', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, Title, Location.Lat, ChipNumber) FROM main.Listings;'),
('main_app', 1, 'search by distance', N'DECLARE @v uniqueidentifier; SELECT TOP (1) @v = Id FROM main.Listings WHERE PublicLocation.STDistance(geography::Point(54.68, 25.28, 4326)) < 5000;'),
('main_app', 1, 'write a row', N'INSERT INTO main.Authors (UserId, Email, FirstSeenAt, UpdatedAt) VALUES (NEWID(), N''verify@example.test'', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());'),
('main_app', 1, 'read real e-mail addresses (UNMASK)', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = Email FROM main.Authors WHERE Email IS NOT NULL; IF @e LIKE N''_XXX@XXXX.com'' THROW 50010, ''the service reads masked addresses'', 1;'),
('main_app', 1, 'update a row', N'UPDATE main.Listings SET UpdatedAt = UpdatedAt WHERE 1 = 0;'),
('main_app', 1, 'delete a row', N'DELETE FROM main.ContactRequests WHERE 1 = 0;'),
('main_app', 1, 'take the application lock', N'DECLARE @r int; EXEC @r = sp_getapplock @Resource = N''main.verify'', @LockMode = N''Exclusive'', @LockOwner = N''Transaction'', @LockTimeout = 0; IF @r < 0 THROW 50000, ''lock refused'', 1;'),
('main_app', 1, 'add a moderation action', N'INSERT INTO main.ModerationActions (Id, ListingId, ActorUserId, ActorEmail, Action, Reason, OccurredAt, ActiveLimitApplied) VALUES (NEWID(), NEWID(), NEWID(), N''verify@example.test'', 1, N''verify'', SYSDATETIMEOFFSET(), 0);'),
('main_app', 1, 'clear the e-mail in a moderation action', N'UPDATE main.ModerationActions SET ActorEmail = NULL WHERE 1 = 0;'),
('main_app', 0, 'rewrite a moderation action', N'UPDATE main.ModerationActions SET Reason = N''changed'' WHERE 1 = 0;'),
('main_app', 0, 'delete a moderation action', N'DELETE FROM main.ModerationActions WHERE 1 = 0;'),
('main_app', 0, 'create a table', N'CREATE TABLE main.VerifyTable (Id int);'),
('main_app', 0, 'add a column', N'ALTER TABLE main.Listings ADD VerifyColumn int NULL;'),
('main_app', 0, 'drop a table', N'DROP TABLE main.PhotoFolderErasures;'),
('main_app', 0, 'drop an index', N'DROP INDEX IX_Listings_AuthorId_CreatedAt ON main.Listings;'),
('main_app', 0, 'drop a constraint', N'ALTER TABLE main.Listings DROP CONSTRAINT CK_Listings_Status;'),
('main_app', 0, 'empty a table with TRUNCATE', N'TRUNCATE TABLE main.PhotoFolderErasures;'),
('main_app', 0, 'change the migration history', N'DELETE FROM main.__EFMigrationsHistory WHERE 1 = 0;'),
('main_app', 0, 'create a database user', N'CREATE USER verify_intruder WITHOUT LOGIN;'),
('main_app', 0, 'give itself the migrator role', N'ALTER ROLE main_migrator ADD MEMBER verify_main_app;'),
('main_app', 0, 'grant a permission', N'GRANT SELECT ON SCHEMA::main TO public;'),
-- The migrator: structure of schema main yes, users and other schemas no.
('main_migrator', 1, 'create a table in schema main', N'CREATE TABLE main.VerifyTable (Id int NOT NULL PRIMARY KEY);'),
('main_migrator', 1, 'add a column', N'ALTER TABLE main.Listings ADD VerifyColumn int NULL;'),
('main_migrator', 1, 'create an index', N'CREATE INDEX IX_Verify ON main.Listings (UpdatedAt);'),
('main_migrator', 1, 'record a migration', N'INSERT INTO main.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (N''99999999999999_Verify'', N''verify'');'),
('main_migrator', 1, 'create a view in schema main', N'CREATE VIEW main.vw_Verify AS SELECT Id FROM main.Listings;'),
('main_migrator', 0, 'delete a moderation action (stopped by the trigger)', N'DECLARE @id uniqueidentifier = NEWID(); INSERT INTO main.ModerationActions (Id, ListingId, ActorUserId, ActorEmail, Action, Reason, OccurredAt, ActiveLimitApplied) VALUES (@id, NEWID(), NEWID(), N''verify@example.test'', 1, N''verify'', SYSDATETIMEOFFSET(), 0); DELETE FROM main.ModerationActions WHERE Id = @id;'),
('main_migrator', 0, 'rewrite a moderation action (stopped by the trigger)', N'DECLARE @id uniqueidentifier = NEWID(); INSERT INTO main.ModerationActions (Id, ListingId, ActorUserId, ActorEmail, Action, Reason, OccurredAt, ActiveLimitApplied) VALUES (@id, NEWID(), NEWID(), N''verify@example.test'', 1, N''verify'', SYSDATETIMEOFFSET(), 0); UPDATE main.ModerationActions SET Reason = N''changed'' WHERE Id = @id;'),
('main_migrator', 1, 'clear the e-mail in a moderation action (allowed by the trigger)', N'DECLARE @id uniqueidentifier = NEWID(); INSERT INTO main.ModerationActions (Id, ListingId, ActorUserId, ActorEmail, Action, Reason, OccurredAt, ActiveLimitApplied) VALUES (@id, NEWID(), NEWID(), N''verify@example.test'', 1, N''verify'', SYSDATETIMEOFFSET(), 0); UPDATE main.ModerationActions SET ActorEmail = NULL WHERE Id = @id;'),
('main_migrator', 0, 'create a table in schema dbo', N'CREATE TABLE dbo.VerifyTable (Id int);'),
('main_migrator', 0, 'create a schema', N'CREATE SCHEMA verify_schema;'),
('main_migrator', 0, 'create a database user', N'CREATE USER verify_intruder WITHOUT LOGIN;'),
('main_migrator', 0, 'add a member to a role', N'ALTER ROLE main_app ADD MEMBER verify_main_reporting;'),
-- Reporting: reads without personal data, no writes.
('main_reporting', 1, 'read public listing data', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, Type, Species, Status, Title, AreaText, PublicLocation.Lat, OccurredOn) FROM main.Listings;'),
('main_reporting', 1, 'count reports by reason', N'DECLARE @n int; SELECT @n = COUNT(*) FROM (SELECT Reason, COUNT(*) AS Reports FROM main.ListingReports GROUP BY Reason) AS q;'),
('main_reporting', 1, 'read moderation actions without the e-mail', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, ListingId, Action, Reason, OccurredAt) FROM main.ModerationActions;'),
('main_reporting', 1, 'read the public listings view', N'DECLARE @v nvarchar(max); SELECT TOP (1) @v = CONCAT(Id, Type, Species, Title, PublicLatitude, PhotoCount) FROM main.vw_PublicListings;'),
('main_reporting', 1, 'read the open reports view', N'DECLARE @n int; SELECT @n = COUNT(*) FROM main.vw_OpenReports WHERE Overdue = 1;'),
('main_reporting', 1, 'read the report handling view', N'DECLARE @n int; SELECT @n = COUNT(*) FROM main.vw_ReportHandlingByMonth;'),
('main_reporting', 1, 'read the contact request outcomes view', N'DECLARE @n int; SELECT @n = COUNT(*) FROM main.vw_ContactRequestOutcomes;'),
('main_reporting', 1, 'see e-mail addresses masked', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = Email FROM main.Authors WHERE Email IS NOT NULL; IF @e NOT LIKE N''_XXX@XXXX.com'' THROW 50011, ''the address is not masked'', 1;'),
('main_reporting', 1, 'see moderator e-mails masked', N'DECLARE @e nvarchar(256); SELECT TOP (1) @e = ActorEmail FROM main.ModerationActions WHERE ActorEmail IS NOT NULL; IF @e NOT LIKE N''_XXX@XXXX.com'' THROW 50011, ''the address is not masked'', 1;'),
('main_reporting', 1, 'see microchip numbers masked', N'DECLARE @c nvarchar(40); SELECT TOP (1) @c = ChipNumber FROM main.Listings WHERE LEN(ChipNumber) > 4; IF @c NOT LIKE N''***********____'' THROW 50011, ''the chip number is not masked'', 1;'),
('main_reporting', 0, 'read exact locations', N'DECLARE @v float; SELECT TOP (1) @v = Location.Lat FROM main.Listings;'),
('main_reporting', 0, 'read all columns of listings', N'DECLARE @n int; SELECT @n = COUNT(*) FROM (SELECT TOP (1) * FROM main.Listings) AS q;'),
('main_reporting', 0, 'update a row', N'UPDATE main.Listings SET Title = Title WHERE 1 = 0;'),
('main_reporting', 0, 'insert a row', N'INSERT INTO main.PhotoFolderErasures (ListingId, RequestedAt, Attempts, NextAttemptAt) VALUES (NEWID(), SYSDATETIMEOFFSET(), 0, SYSDATETIMEOFFSET());'),
('main_reporting', 0, 'delete a row', N'DELETE FROM main.ListingReports WHERE 1 = 0;');

DECLARE @drop nvarchar(max) = N'';
SELECT @drop += N'DROP USER ' + QUOTENAME(name) + N';' FROM sys.database_principals WHERE name LIKE N'verify[_]main[_]%';
EXEC sys.sp_executesql @drop; -- left over from an interrupted run

CREATE USER verify_main_app WITHOUT LOGIN;
CREATE USER verify_main_migrator WITHOUT LOGIN;
CREATE USER verify_main_reporting WITHOUT LOGIN;
ALTER ROLE main_app ADD MEMBER verify_main_app;
ALTER ROLE main_migrator ADD MEMBER verify_main_migrator;
ALTER ROLE main_reporting ADD MEMBER verify_main_reporting;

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

DROP USER verify_main_app;
DROP USER verify_main_migrator;
DROP USER verify_main_reporting;

SELECT RoleName AS [Role], Title AS [Check],
       CASE Allowed WHEN 1 THEN 'allowed' ELSE 'refused' END AS [Expected],
       CASE Actual WHEN 1 THEN 'allowed' WHEN 0 THEN 'refused (error ' + CAST(ErrorNumber AS varchar(10)) + ')' ELSE 'not run' END AS [Actual],
       CASE WHEN Actual = Allowed THEN 'PASS' ELSE 'FAIL' END AS [Result]
FROM @tests ORDER BY Id;

DECLARE @failed int = (SELECT COUNT(*) FROM @tests WHERE Actual IS NULL OR Actual <> Allowed);
DECLARE @total int = (SELECT COUNT(*) FROM @tests);
PRINT CONCAT(@total - @failed, ' of ', @total, ' checks passed.');
IF @failed > 0 THROW 50002, 'Some role checks failed.', 1;
