-- Test data for the Auth database (schema auth). LOCAL DATABASES ONLY.
-- Apply after db/ddl/auth.sql:  sqlcmd -I -b -d <auth database> -i db/seed/auth-seed.sql
-- The script can be run again: it removes its own rows (fixed ids) and inserts them anew.
--
-- Reference data: the three roles (User, Moderator, Admin) are NOT inserted here. They are part of the
-- schema script (migration InitialAuthSchema), so every database has them with the same ids.
--
-- All six accounts share the test password  SeedPass-2026  (ASP.NET Core Identity V3 hash below).
-- It is a published test value, which is why the script refuses to run on Azure SQL.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF CAST(SERVERPROPERTY('EngineEdition') AS int) = 5
    THROW 50001, 'Seed data contains accounts with a published test password. Do not load it into Azure SQL.', 1;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
DECLARE @hash nvarchar(max) = N'AQAAAAIAAYagAAAAEBAREhMUFRYXGBkaGxwdHh8k7rnwT+Gw369ork63VXburA8XkqOA357ajFvRgjDhOw==';

DECLARE @roleUser uniqueidentifier = 'dfb38e06-738b-435f-955d-7058a3111afa';
DECLARE @roleModerator uniqueidentifier = '3d29595a-b73d-40ed-9c01-2eff1d2045f5';
DECLARE @roleAdmin uniqueidentifier = '61147703-f951-4764-a1ae-e1513e58fb77';

DECLARE @olivia uniqueidentifier = '5eed0000-0000-4000-8000-000000000001'; -- owner
DECLARE @felix uniqueidentifier = '5eed0000-0000-4000-8000-000000000002'; -- finder
DECLARE @marta uniqueidentifier = '5eed0000-0000-4000-8000-000000000003'; -- owner
DECLARE @mia uniqueidentifier = '5eed0000-0000-4000-8000-000000000004'; -- moderator
DECLARE @adam uniqueidentifier = '5eed0000-0000-4000-8000-000000000005'; -- admin
DECLARE @nora uniqueidentifier = '5eed0000-0000-4000-8000-000000000006'; -- new, e-mail not verified

BEGIN TRANSACTION;

-- Sessions, tokens, logins and role links go with the user (foreign keys cascade).
DELETE FROM auth.Users WHERE Id IN (@olivia, @felix, @marta, @mia, @adam, @nora);

INSERT INTO auth.Users
    (Id, CreatedAt, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash,
     SecurityStamp, ConcurrencyStamp, TwoFactorEnabled, LockoutEnd, LockoutEnabled, AccessFailedCount, GoogleEmailAuthoritative)
VALUES
    (@olivia, DATEADD(day, -30, @now), N'olivia.owner@example.test', N'OLIVIA.OWNER@EXAMPLE.TEST', N'olivia.owner@example.test', N'OLIVIA.OWNER@EXAMPLE.TEST', 1, @hash, N'SEEDSTAMP000000000000000000000001', N'5eed0000-0000-4000-9000-000000000001', 0, NULL, 1, 0, 0),
    (@felix,  DATEADD(day, -21, @now), N'felix.finder@example.test', N'FELIX.FINDER@EXAMPLE.TEST', N'felix.finder@example.test', N'FELIX.FINDER@EXAMPLE.TEST', 1, @hash, N'SEEDSTAMP000000000000000000000002', N'5eed0000-0000-4000-9000-000000000002', 0, NULL, 1, 0, 0),
    (@marta,  DATEADD(day, -14, @now), N'marta.owner@example.test',  N'MARTA.OWNER@EXAMPLE.TEST',  N'marta.owner@example.test',  N'MARTA.OWNER@EXAMPLE.TEST',  1, @hash, N'SEEDSTAMP000000000000000000000003', N'5eed0000-0000-4000-9000-000000000003', 0, NULL, 1, 0, 0),
    (@mia,    DATEADD(day, -40, @now), N'mia.moderator@example.test', N'MIA.MODERATOR@EXAMPLE.TEST', N'mia.moderator@example.test', N'MIA.MODERATOR@EXAMPLE.TEST', 1, @hash, N'SEEDSTAMP000000000000000000000004', N'5eed0000-0000-4000-9000-000000000004', 0, NULL, 1, 0, 1),
    (@adam,   DATEADD(day, -45, @now), N'adam.admin@example.test',   N'ADAM.ADMIN@EXAMPLE.TEST',   N'adam.admin@example.test',   N'ADAM.ADMIN@EXAMPLE.TEST',   1, @hash, N'SEEDSTAMP000000000000000000000005', N'5eed0000-0000-4000-9000-000000000005', 0, NULL, 1, 0, 1),
    (@nora,   DATEADD(hour, -2, @now), N'nora.new@example.test',     N'NORA.NEW@EXAMPLE.TEST',     N'nora.new@example.test',     N'NORA.NEW@EXAMPLE.TEST',     0, @hash, N'SEEDSTAMP000000000000000000000006', N'5eed0000-0000-4000-9000-000000000006', 0, NULL, 1, 0, 0);

-- Every account has the role User; staff have their staff role in addition.
INSERT INTO auth.UserRoles (UserId, RoleId)
VALUES
    (@olivia, @roleUser), (@felix, @roleUser), (@marta, @roleUser), (@nora, @roleUser),
    (@mia, @roleUser), (@mia, @roleModerator),
    (@adam, @roleUser), (@adam, @roleAdmin);

-- Staff accounts also have a Google identity (a staff role requires a verified Google e-mail).
INSERT INTO auth.UserLogins (LoginProvider, ProviderKey, ProviderDisplayName, UserId)
-- Staff accounts also have a Google identity (a staff role needs a proven e-mail, ADR-0041: here Google-verified; a password account would need the verification link).
    (N'Google', N'seed-google-subject-000000000004', N'Google', @mia),
    (N'Google', N'seed-google-subject-000000000005', N'Google', @adam);

-- One open e-mail verification link for the new account. Only the SHA-256 hash of a token is stored.
INSERT INTO auth.EmailVerificationTokens (Id, UserId, TokenHash, IssuedAt, ExpiresAt, ConsumedAt, SupersededAt)
VALUES
    ('5eed0000-0000-4000-a000-000000000001', @nora, HASHBYTES('SHA2_256', N'seed-verification-token-nora'),
     DATEADD(hour, -2, @now), DATEADD(hour, 22, @now), NULL, NULL);

COMMIT;

SELECT u.Email, u.EmailConfirmed, STRING_AGG(r.Name, ', ') WITHIN GROUP (ORDER BY r.Name) AS Roles
FROM auth.Users u
JOIN auth.UserRoles ur ON ur.UserId = u.Id
JOIN auth.Roles r ON r.Id = ur.RoleId
WHERE u.Id IN (@olivia, @felix, @marta, @mia, @adam, @nora)
GROUP BY u.Email, u.EmailConfirmed
ORDER BY u.Email;
