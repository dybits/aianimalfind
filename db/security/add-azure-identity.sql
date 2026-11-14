-- Azure SQL: lets a managed identity (or an Entra user or group) into the database with one access role.
-- Run as the Entra administrator of the SQL server, in the target database, after the roles script:
--
--   sqlcmd -S <server>.database.windows.net -d main -G -I -b -i db/security/add-azure-identity.sql ^
--          -v Identity="<name of the managed identity of the Main service>" Role="main_app"
--
-- There is no password: the service proves who it is with its managed identity (Entra authentication),
-- and the database knows it only as a user with the rights of the role.
--
-- Expected assignments:
--   managed identity of the Auth service   -> auth_app        (database auth)
--   managed identity of the Main service   -> main_app        (database main)
--   identity of the deployment pipeline    -> auth_migrator / main_migrator
--   developer or analyst who reads data    -> auth_reporting / main_reporting
-- The Entra administrator of the server stays the only administrator and is not used by any service.
SET NOCOUNT ON;

IF CAST(SERVERPROPERTY('EngineEdition') AS int) <> 5
    THROW 50003, 'This script is for Azure SQL. For a local database use add-local-user.sql.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$(Role)' AND type = 'R')
    THROW 50004, 'Role $(Role) does not exist in this database. Run the roles script first.', 1;

IF N'$(Role)' NOT LIKE N'%[_]app' AND N'$(Role)' NOT LIKE N'%[_]migrator' AND N'$(Role)' NOT LIKE N'%[_]reporting'
    THROW 50005, 'Only the access roles (*_app, *_migrator, *_reporting) can be assigned with this script.', 1;

IF DATABASE_PRINCIPAL_ID(N'$(Identity)') IS NULL
    CREATE USER [$(Identity)] FROM EXTERNAL PROVIDER;

ALTER ROLE [$(Role)] ADD MEMBER [$(Identity)];

SELECT m.name AS [User], m.type_desc AS [Type], r.name AS [Role]
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id
WHERE m.name = N'$(Identity)';
