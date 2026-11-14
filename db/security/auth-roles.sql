-- Access roles of the Auth database. Run as a database administrator after db/ddl/auth.sql:
--   sqlcmd -I -b -d <auth database> -i db/security/auth-roles.sql
-- The script can be run again. It creates roles only; accounts are added to them by
-- db/security/add-local-user.sql (local) or db/security/add-azure-identity.sql (Azure SQL).
--
--   auth_app        the Auth service at run time: reads and writes rows of schema auth, nothing else
--   auth_migrator   the deployment that applies migrations: may change the schema, not used by the running service
--   auth_reporting  a person or tool that reads data for support or reports: read-only, no secrets
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF DATABASE_PRINCIPAL_ID('auth_app') IS NULL CREATE ROLE auth_app;
IF DATABASE_PRINCIPAL_ID('auth_migrator') IS NULL CREATE ROLE auth_migrator;
IF DATABASE_PRINCIPAL_ID('auth_reporting') IS NULL CREATE ROLE auth_reporting;

-- auth_app -----------------------------------------------------------------------------------------------------
-- Data only. No ALTER, CREATE, DROP or CONTROL is granted, so the service cannot change tables, indexes,
-- constraints, users or permissions, whatever SQL reaches the database.
GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::auth TO auth_app;

-- The roles are reference data that belongs to the schema: the service links users to roles but never edits the list.
DENY INSERT, UPDATE, DELETE ON OBJECT::auth.Roles TO auth_app;
DENY INSERT, UPDATE, DELETE ON OBJECT::auth.RoleClaims TO auth_app;

-- The migration history belongs to the migrator.
DENY INSERT, UPDATE, DELETE ON OBJECT::auth.__EFMigrationsHistory TO auth_app;

-- The e-mail columns are masked (dynamic data masking). The service works with real addresses, so it may unmask.
GRANT UNMASK TO auth_app;

-- auth_migrator ------------------------------------------------------------------------------------------------
-- Full control of schema auth (tables, indexes, constraints and the data moves a migration needs) and the right
-- to create tables. It has no rights on other schemas and cannot manage users or roles.
GRANT CONTROL ON SCHEMA::auth TO auth_migrator;
GRANT CREATE TABLE TO auth_migrator;
GRANT CREATE VIEW TO auth_migrator;
GRANT UNMASK TO auth_migrator; -- a migration that moves data must read real values

-- auth_reporting -----------------------------------------------------------------------------------------------
-- Read-only, and without the columns that could be used to take over an account. It has no UNMASK permission,
-- so every e-mail address is shown masked (aXXX@XXXX.com), in the tables and through the views alike.
GRANT SELECT ON SCHEMA::auth TO auth_reporting;
DENY SELECT ON OBJECT::auth.Users (PasswordHash, SecurityStamp) TO auth_reporting;
DENY SELECT ON OBJECT::auth.RefreshSessions (StampHash) TO auth_reporting;
DENY SELECT ON OBJECT::auth.RefreshTokens (TokenHash) TO auth_reporting;
DENY SELECT ON OBJECT::auth.EmailVerificationTokens (TokenHash) TO auth_reporting;
DENY SELECT ON OBJECT::auth.GoogleSignInRedemptions (Nonce) TO auth_reporting;
DENY SELECT ON OBJECT::auth.UserLogins (ProviderKey) TO auth_reporting;
DENY SELECT ON OBJECT::auth.UserTokens (Value) TO auth_reporting;

COMMIT;

SELECT pr.name AS [Role], pe.state_desc AS [State], pe.permission_name AS [Permission],
       COALESCE(SCHEMA_NAME(o.schema_id) + '.' + o.name + ISNULL(' (' + c.name + ')', ''), 'schema ' + s.name, 'database') AS [On]
FROM sys.database_permissions pe
JOIN sys.database_principals pr ON pr.principal_id = pe.grantee_principal_id
LEFT JOIN sys.objects o ON pe.class = 1 AND o.object_id = pe.major_id
LEFT JOIN sys.columns c ON pe.class = 1 AND c.object_id = pe.major_id AND c.column_id = pe.minor_id AND pe.minor_id > 0
LEFT JOIN sys.schemas s ON pe.class = 3 AND s.schema_id = pe.major_id
WHERE pr.name IN ('auth_app', 'auth_migrator', 'auth_reporting')
ORDER BY pr.name, pe.state_desc DESC, [On], pe.permission_name;
