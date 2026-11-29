-- Checks the CD migration identity (FEAT-024, ADR-0036) in one database. Run by the human as the Entra administrator, in auth, main and ai,
-- after add-migrator.sql (this is manual check M2):
--
--   sqlcmd -S <server>.database.windows.net -d <auth|main|ai> -G -I -b -i db/security/verify-migrator.sql ^
--          -v Identity="<migrator identity>" Others="<app>,<rollout>,<plan>,<infra identity names, comma separated>"
--
-- "Others" is optional: pass Others="" to skip that check (ODBC sqlcmd reports a variable that is not passed at all as an error). The script has no GO and changes nothing. It prints the members of
-- the two powerful roles, the roles and database-level permissions of the migrator, and ends with an error if
--   - the migrator is in an owner, security or access administration role or has CONTROL,
--   - the migrator has UNMASK / ALTER ANY MASK in ai, or lacks either one in auth or main,
--   - the migrator is missing one of the three roles it needs,
--   - the database holds a database-level DDL trigger, or a module runs EXECUTE AS a fixed principal (SEC-024-01: db_ddladmin could plant either),
--   - any identity listed in "Others" is a member of db_ddladmin.
SET NOCOUNT ON;

DECLARE @migrator sysname = N'$(Identity)';
DECLARE @others nvarchar(max) = N'$(Others)';
IF @others LIKE N'$(%' SET @others = N'';

IF DATABASE_PRINCIPAL_ID(@migrator) IS NULL
    THROW 50020, 'The migrator user does not exist in this database. Run add-migrator.sql first.', 1;

SELECT r.name AS [Role], m.name AS [Member], m.type_desc AS [Type]
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id
WHERE r.name IN (N'db_owner', N'db_ddladmin')
ORDER BY r.name, m.name;

SELECT r.name AS [MigratorRole]
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
WHERE rm.member_principal_id = DATABASE_PRINCIPAL_ID(@migrator)
ORDER BY r.name;

SELECT p.permission_name AS [MigratorPermission], p.state_desc AS [State], p.class_desc AS [Class]
FROM sys.database_permissions p
WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID(@migrator)
ORDER BY p.permission_name;

-- Guard 1: no administration role, no CONTROL.
IF EXISTS (
    SELECT 1 FROM sys.database_role_members rm
    JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
    WHERE rm.member_principal_id = DATABASE_PRINCIPAL_ID(@migrator)
      AND r.name IN (N'db_owner', N'db_securityadmin', N'db_accessadmin'))
    THROW 50021, 'The migrator is a member of db_owner, db_securityadmin or db_accessadmin.', 1;

IF EXISTS (
    SELECT 1 FROM sys.database_permissions p
    WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID(@migrator)
      AND p.permission_name = N'CONTROL' AND p.state IN ('G', 'W'))
    THROW 50022, 'The migrator holds CONTROL.', 1;

-- Guard 2: the three roles it needs.
IF (SELECT COUNT(*) FROM sys.database_role_members rm
    JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
    WHERE rm.member_principal_id = DATABASE_PRINCIPAL_ID(@migrator)
      AND r.name IN (N'db_ddladmin', N'db_datareader', N'db_datawriter')) <> 3
    THROW 50023, 'The migrator must be a member of db_ddladmin, db_datareader and db_datawriter.', 1;

-- Guard 3: masking permissions only in auth and main.
DECLARE @maskCount int = (
    SELECT COUNT(*) FROM sys.database_permissions p
    WHERE p.grantee_principal_id = DATABASE_PRINCIPAL_ID(@migrator)
      AND p.permission_name IN (N'UNMASK', N'ALTER ANY MASK') AND p.state IN ('G', 'W'));
IF DB_NAME() IN (N'auth', N'main') AND @maskCount <> 2
    THROW 50024, 'The migrator needs both masking permissions in auth and main (Gate 2 Q1 a).', 1;
IF DB_NAME() NOT IN (N'auth', N'main') AND @maskCount <> 0
    THROW 50025, 'The migrator must not have masking permissions outside auth and main.', 1;

-- Guard 4: no other pipeline or application identity may change the structure.
IF LEN(@others) > 0 AND EXISTS (
    SELECT 1
    FROM STRING_SPLIT(@others, N',') s
    JOIN sys.database_principals m ON m.name = LTRIM(RTRIM(s.value))
    JOIN sys.database_role_members rm ON rm.member_principal_id = m.principal_id
    JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id AND r.name = N'db_ddladmin')
    THROW 50026, 'An application, rollout, plan or infra identity is a member of db_ddladmin.', 1;

-- Guard 5 (SEC-024-01): nothing that would run as somebody else. No migration of this repository creates either.
IF EXISTS (SELECT 1 FROM sys.triggers WHERE parent_class = 0)
    THROW 50027, 'The database holds a database-level DDL trigger.', 1;

IF EXISTS (SELECT 1 FROM sys.sql_modules WHERE execute_as_principal_id IS NOT NULL)
    THROW 50028, 'A module runs EXECUTE AS a fixed principal.', 1;

SELECT N'migrator checks passed' AS Result, DB_NAME() AS [Database];
