-- Creates a SQL login for a local database (LocalDB or SQL Server) and puts it into one access role.
-- Run as a database administrator in the target database, after the roles script:
--
--   sqlcmd -S "(localdb)\MSSQLLocalDB" -I -b -d aaf_main -i db/security/add-local-user.sql ^
--          -v Login="aaf_main_app" Role="main_app" Password="<a password you choose>"
--
-- The password is given on the command line and is not stored in the repository. The service then connects
-- with "User ID=aaf_main_app;Password=..." instead of the developer's Windows account, which is an administrator.
-- Not for Azure SQL: there the services have no password at all, see add-azure-identity.sql.
SET NOCOUNT ON;

IF CAST(SERVERPROPERTY('EngineEdition') AS int) = 5
    THROW 50003, 'Azure SQL uses Entra identities without passwords. Use add-azure-identity.sql.', 1;

IF DATABASE_PRINCIPAL_ID(N'$(Role)') IS NULL OR NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$(Role)' AND type = 'R')
    THROW 50004, 'Role $(Role) does not exist in this database. Run the roles script first.', 1;

IF N'$(Role)' NOT LIKE N'%[_]app' AND N'$(Role)' NOT LIKE N'%[_]migrator' AND N'$(Role)' NOT LIKE N'%[_]reporting'
    THROW 50005, 'Only the access roles (*_app, *_migrator, *_reporting) can be assigned with this script.', 1;

IF SUSER_ID(N'$(Login)') IS NULL
    CREATE LOGIN [$(Login)] WITH PASSWORD = N'$(Password)', CHECK_POLICY = ON, DEFAULT_DATABASE = [master];
ELSE
    ALTER LOGIN [$(Login)] WITH PASSWORD = N'$(Password)';

IF DATABASE_PRINCIPAL_ID(N'$(Login)') IS NULL
    CREATE USER [$(Login)] FOR LOGIN [$(Login)];

ALTER ROLE [$(Role)] ADD MEMBER [$(Login)];

SELECT m.name AS [User], r.name AS [Role]
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id
WHERE m.name = N'$(Login)';
