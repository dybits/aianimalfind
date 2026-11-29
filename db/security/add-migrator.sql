-- Azure SQL: lets the CD migration identity (FEAT-024, ADR-0036) apply EF Core migrations. Run by the human, as the Entra administrator of the
-- SQL server, once per database (auth, main, ai), after run P created the identity and before the first CD run:
--
--   Identity = id-aianimalfind-pipeline-migrate-<env>-<suffix>   (the managed identity of the service connection sc-aianimalfind-dev-migrate)
--   sqlcmd -S <server>.database.windows.net -d <auth|main|ai> -G -I -b -i db/security/add-migrator.sql -v Identity="<identity name>"
--
-- The script has no GO and runs as a single batch (it also works with the file-based runner of the subscription-migration runbook, phase 5.2).
-- No secret: the pipeline proves who it is with its managed identity (Entra token), the database knows it only as a user with these rights:
--   - db_ddladmin   create, alter and drop objects (what a migration does)
--   - db_datareader and db_datawriter   migrations that move data, and EF's own history table
--   - DENY ALTER ANY DATABASE DDL TRIGGER (SEC-024-01): no database-level trigger can be planted
--   - auth and main only: UNMASK and ALTER ANY MASK, because the masking migrations add/drop masks on e-mail columns and a
--     migration that rebuilds a masked column has to read the real values (Gate 2 Q1 a). Never in ai (nothing there is masked).
-- It is not a member of any owner, security or access administration role and gets no database-wide control right. The app, rollout, plan and
-- infra identities get none of this (db/security/verify-migrator.sql proves it).
--
-- If CREATE USER ... FROM EXTERNAL PROVIDER cannot resolve the identity by name (R2), create the user from its object id instead:
--   CREATE USER [<Identity>] WITH OBJECT_ID = '<principalId of the identity>';
SET NOCOUNT ON;

IF CAST(SERVERPROPERTY('EngineEdition') AS int) <> 5
    THROW 50003, 'This script is for Azure SQL.', 1;

IF DB_NAME() NOT IN (N'auth', N'main', N'ai')
    THROW 50006, 'Run this script in the database auth, main or ai.', 1;

-- The value must be a plain identity name: sqlcmd substitutes the text before the batch is parsed, so a quote would already break the batch, and ] is refused here.
IF N'$(Identity)' LIKE N'%]%'
    THROW 50008, 'Identity must be a plain name without brackets or quotes.', 1;

IF N'$(Identity)' NOT LIKE N'id-aianimalfind-pipeline-migrate-%'
    THROW 50007, 'Identity must be the migrator identity (id-aianimalfind-pipeline-migrate-<env>-<suffix>).', 1;

IF DATABASE_PRINCIPAL_ID(N'$(Identity)') IS NULL
    CREATE USER [$(Identity)] FROM EXTERNAL PROVIDER;

ALTER ROLE db_ddladmin ADD MEMBER [$(Identity)];
ALTER ROLE db_datareader ADD MEMBER [$(Identity)];
ALTER ROLE db_datawriter ADD MEMBER [$(Identity)];

-- SEC-024-01: db_ddladmin includes the right to create database-level DDL triggers, which would run as the next person who changes the schema (for example the
-- administrator running this script). The explicit denial wins over the role membership.
DENY ALTER ANY DATABASE DDL TRIGGER TO [$(Identity)];

IF DB_NAME() IN (N'auth', N'main')
BEGIN
    GRANT UNMASK TO [$(Identity)];
    GRANT ALTER ANY MASK TO [$(Identity)];
END;

SELECT m.name AS [User], m.type_desc AS [Type], r.name AS [Role]
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id
WHERE m.name = N'$(Identity)';
