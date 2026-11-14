-- Access roles of the Main database. Run as a database administrator after db/ddl/main.sql:
--   sqlcmd -I -b -d <main database> -i db/security/main-roles.sql
-- The script can be run again. It creates roles only; accounts are added to them by
-- db/security/add-local-user.sql (local) or db/security/add-azure-identity.sql (Azure SQL).
--
--   main_app        the Main service at run time: reads and writes rows of schema main, nothing else
--   main_migrator   the deployment that applies migrations: may change the schema, not used by the running service
--   main_reporting  a person or tool that reads data for support or reports: read-only, no personal data
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF DATABASE_PRINCIPAL_ID('main_app') IS NULL CREATE ROLE main_app;
IF DATABASE_PRINCIPAL_ID('main_migrator') IS NULL CREATE ROLE main_migrator;
IF DATABASE_PRINCIPAL_ID('main_reporting') IS NULL CREATE ROLE main_reporting;

-- main_app -----------------------------------------------------------------------------------------------------
-- Data only. No ALTER, CREATE, DROP or CONTROL is granted, so the service cannot change tables, indexes,
-- constraints, users or permissions, whatever SQL reaches the database.
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::main TO main_app;

-- The moderation audit trail is append-only. The service may add rows and may clear the moderator's e-mail
-- (account deletion); it can neither delete a row nor rewrite what happened. The trigger
-- TR_ModerationActions_AppendOnly enforces the same rule for every other account, administrators included.
DENY DELETE ON OBJECT::main.ModerationActions TO main_app;
DENY UPDATE ON OBJECT::main.ModerationActions
    (Id, ListingId, ActorUserId, Action, Reason, OccurredAt, ActiveLimitApplied, ResultingStatus) TO main_app;

-- The migration history belongs to the migrator.
DENY INSERT, UPDATE, DELETE ON OBJECT::main.__EFMigrationsHistory TO main_app;

-- E-mail addresses and chip numbers are masked (dynamic data masking). The service works with real values.
GRANT UNMASK TO main_app;

-- main_migrator ------------------------------------------------------------------------------------------------
-- Full control of schema main (tables, indexes, constraints and the data moves a migration needs) and the right
-- to create tables. It has no rights on other schemas and cannot manage users or roles.
GRANT CONTROL ON SCHEMA::main TO main_migrator;
GRANT CREATE TABLE TO main_migrator;
GRANT CREATE VIEW TO main_migrator;
GRANT UNMASK TO main_migrator; -- a migration that moves data must read real values

-- main_reporting -----------------------------------------------------------------------------------------------
-- Read-only, and without personal data. It has no UNMASK permission, so e-mail addresses are shown masked
-- (aXXX@XXXX.com) and a chip number shows its last four digits only. The exact location cannot be masked
-- (geography), so that column is denied; the approximate location (PublicLocation) stays readable, as on the site.
GRANT SELECT ON SCHEMA::main TO main_reporting;
DENY SELECT ON OBJECT::main.Listings (Location) TO main_reporting;

COMMIT;

SELECT pr.name AS [Role], pe.state_desc AS [State], pe.permission_name AS [Permission],
       COALESCE(SCHEMA_NAME(o.schema_id) + '.' + o.name + ISNULL(' (' + c.name + ')', ''), 'schema ' + s.name, 'database') AS [On]
FROM sys.database_permissions pe
JOIN sys.database_principals pr ON pr.principal_id = pe.grantee_principal_id
LEFT JOIN sys.objects o ON pe.class = 1 AND o.object_id = pe.major_id
LEFT JOIN sys.columns c ON pe.class = 1 AND c.object_id = pe.major_id AND c.column_id = pe.minor_id AND pe.minor_id > 0
LEFT JOIN sys.schemas s ON pe.class = 3 AND s.schema_id = pe.major_id
WHERE pr.name IN ('main_app', 'main_migrator', 'main_reporting')
ORDER BY pr.name, pe.state_desc DESC, [On], pe.permission_name;
