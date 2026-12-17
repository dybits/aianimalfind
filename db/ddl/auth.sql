-- Auth service database: full schema, generated from the EF Core migrations.
-- Do not edit by hand. Regenerate with: pwsh db/generate-ddl.ps1
-- Apply to an empty database: sqlcmd -I -b -d <database> -i db/ddl/auth.sql

IF OBJECT_ID(N'[auth].[__EFMigrationsHistory]') IS NULL
BEGIN
    IF SCHEMA_ID(N'auth') IS NULL EXEC(N'CREATE SCHEMA [auth];');
    CREATE TABLE [auth].[__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF SCHEMA_ID(N'auth') IS NULL EXEC(N'CREATE SCHEMA [auth];');
GO

CREATE TABLE [auth].[Roles] (
    [Id] uniqueidentifier NOT NULL,
    [Name] nvarchar(256) NULL,
    [NormalizedName] nvarchar(256) NULL,
    [ConcurrencyStamp] nvarchar(max) NULL,
    CONSTRAINT [PK_Roles] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [auth].[Users] (
    [Id] uniqueidentifier NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UserName] nvarchar(256) NULL,
    [NormalizedUserName] nvarchar(256) NULL,
    [Email] nvarchar(256) NULL,
    [NormalizedEmail] nvarchar(256) NULL,
    [EmailConfirmed] bit NOT NULL,
    [PasswordHash] nvarchar(max) NULL,
    [SecurityStamp] nvarchar(max) NULL,
    [ConcurrencyStamp] nvarchar(max) NULL,
    [TwoFactorEnabled] bit NOT NULL,
    [LockoutEnd] datetimeoffset NULL,
    [LockoutEnabled] bit NOT NULL,
    [AccessFailedCount] int NOT NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [auth].[RoleClaims] (
    [Id] int NOT NULL IDENTITY,
    [RoleId] uniqueidentifier NOT NULL,
    [ClaimType] nvarchar(max) NULL,
    [ClaimValue] nvarchar(max) NULL,
    CONSTRAINT [PK_RoleClaims] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RoleClaims_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [auth].[Roles] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [auth].[RefreshSessions] (
    [Id] uniqueidentifier NOT NULL,
    [UserId] uniqueidentifier NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [ExpiresAt] datetimeoffset NOT NULL,
    [RevokedAt] datetimeoffset NULL,
    [RevocationReason] tinyint NULL,
    CONSTRAINT [PK_RefreshSessions] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RefreshSessions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [auth].[UserClaims] (
    [Id] int NOT NULL IDENTITY,
    [UserId] uniqueidentifier NOT NULL,
    [ClaimType] nvarchar(max) NULL,
    [ClaimValue] nvarchar(max) NULL,
    CONSTRAINT [PK_UserClaims] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_UserClaims_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [auth].[UserLogins] (
    [LoginProvider] nvarchar(450) NOT NULL,
    [ProviderKey] nvarchar(450) NOT NULL,
    [ProviderDisplayName] nvarchar(max) NULL,
    [UserId] uniqueidentifier NOT NULL,
    CONSTRAINT [PK_UserLogins] PRIMARY KEY ([LoginProvider], [ProviderKey]),
    CONSTRAINT [FK_UserLogins_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [auth].[UserRoles] (
    [UserId] uniqueidentifier NOT NULL,
    [RoleId] uniqueidentifier NOT NULL,
    CONSTRAINT [PK_UserRoles] PRIMARY KEY ([UserId], [RoleId]),
    CONSTRAINT [FK_UserRoles_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [auth].[Roles] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_UserRoles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [auth].[UserTokens] (
    [UserId] uniqueidentifier NOT NULL,
    [LoginProvider] nvarchar(450) NOT NULL,
    [Name] nvarchar(450) NOT NULL,
    [Value] nvarchar(max) NULL,
    CONSTRAINT [PK_UserTokens] PRIMARY KEY ([UserId], [LoginProvider], [Name]),
    CONSTRAINT [FK_UserTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE TABLE [auth].[RefreshTokens] (
    [Id] uniqueidentifier NOT NULL,
    [SessionId] uniqueidentifier NOT NULL,
    [TokenHash] binary(32) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [ConsumedAt] datetimeoffset NULL,
    CONSTRAINT [PK_RefreshTokens] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RefreshTokens_RefreshSessions_SessionId] FOREIGN KEY ([SessionId]) REFERENCES [auth].[RefreshSessions] ([Id]) ON DELETE CASCADE
);
GO

IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'ConcurrencyStamp', N'Name', N'NormalizedName') AND [object_id] = OBJECT_ID(N'[auth].[Roles]'))
    SET IDENTITY_INSERT [auth].[Roles] ON;
INSERT INTO [auth].[Roles] ([Id], [ConcurrencyStamp], [Name], [NormalizedName])
VALUES ('3d29595a-b73d-40ed-9c01-2eff1d2045f5', N'7f1d0f0c-6a3e-4a8b-9a53-0d9d6c3f2a02', N'Moderator', N'MODERATOR'),
('61147703-f951-4764-a1ae-e1513e58fb77', N'7f1d0f0c-6a3e-4a8b-9a53-0d9d6c3f2a03', N'Admin', N'ADMIN'),
('dfb38e06-738b-435f-955d-7058a3111afa', N'7f1d0f0c-6a3e-4a8b-9a53-0d9d6c3f2a01', N'User', N'USER');
IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'ConcurrencyStamp', N'Name', N'NormalizedName') AND [object_id] = OBJECT_ID(N'[auth].[Roles]'))
    SET IDENTITY_INSERT [auth].[Roles] OFF;
GO

CREATE INDEX [IX_RefreshSessions_UserId_ExpiresAt] ON [auth].[RefreshSessions] ([UserId], [ExpiresAt]);
GO

CREATE INDEX [IX_RefreshTokens_SessionId] ON [auth].[RefreshTokens] ([SessionId]);
GO

CREATE UNIQUE INDEX [IX_RefreshTokens_TokenHash] ON [auth].[RefreshTokens] ([TokenHash]);
GO

CREATE INDEX [IX_RoleClaims_RoleId] ON [auth].[RoleClaims] ([RoleId]);
GO

CREATE UNIQUE INDEX [RoleNameIndex] ON [auth].[Roles] ([NormalizedName]) WHERE [NormalizedName] IS NOT NULL;
GO

CREATE INDEX [IX_UserClaims_UserId] ON [auth].[UserClaims] ([UserId]);
GO

CREATE INDEX [IX_UserLogins_UserId] ON [auth].[UserLogins] ([UserId]);
GO

CREATE INDEX [IX_UserRoles_RoleId] ON [auth].[UserRoles] ([RoleId]);
GO

CREATE UNIQUE INDEX [UserNameIndex] ON [auth].[Users] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL;
GO

CREATE UNIQUE INDEX [UX_Users_NormalizedEmail] ON [auth].[Users] ([NormalizedEmail]) WHERE [NormalizedEmail] IS NOT NULL;
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261004203705_InitialAuthSchema', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

DROP INDEX [IX_UserLogins_UserId] ON [auth].[UserLogins];
GO

ALTER TABLE [auth].[RefreshSessions] ADD [StampHash] binary(32) NOT NULL DEFAULT 0x0000000000000000000000000000000000000000000000000000000000000000;
GO

CREATE TABLE [auth].[GoogleSignInRedemptions] (
    [Nonce] binary(32) NOT NULL,
    [RedeemedAt] datetimeoffset NOT NULL,
    [ExpiresAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_GoogleSignInRedemptions] PRIMARY KEY ([Nonce])
);
GO

CREATE UNIQUE INDEX [UX_UserLogins_UserId_LoginProvider] ON [auth].[UserLogins] ([UserId], [LoginProvider]);
GO

CREATE INDEX [IX_GoogleSignInRedemptions_ExpiresAt] ON [auth].[GoogleSignInRedemptions] ([ExpiresAt]);
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261009102314_GoogleSignInAndSessionStamp', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [auth].[Users] ADD [GoogleEmailAuthoritative] bit NOT NULL DEFAULT CAST(0 AS bit);
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261009184651_RecordGoogleEmailAuthority', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [auth].[UserErasures] (
    [UserId] uniqueidentifier NOT NULL,
    [RequestedAt] datetimeoffset NOT NULL,
    [MainErasedAt] datetimeoffset NULL,
    [Attempts] int NOT NULL,
    [NextAttemptAt] datetimeoffset NULL,
    [LastFailure] tinyint NULL,
    CONSTRAINT [PK_UserErasures] PRIMARY KEY ([UserId]),
    CONSTRAINT [CK_UserErasures_Done] CHECK (([MainErasedAt] IS NULL AND [NextAttemptAt] IS NOT NULL) OR ([MainErasedAt] IS NOT NULL AND [NextAttemptAt] IS NULL))
);
GO

CREATE INDEX [IX_UserErasures_Pending] ON [auth].[UserErasures] ([NextAttemptAt]) WHERE [MainErasedAt] IS NULL;
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261027183438_AddUserErasures', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [auth].[DeletionConfirmations] (
    [UserId] uniqueidentifier NOT NULL,
    [Email] nvarchar(256) NOT NULL,
    [MessageId] uniqueidentifier NOT NULL,
    [ErasureCompletedAt] datetimeoffset NULL,
    [NextAttemptAt] datetimeoffset NULL,
    [DeleteBy] datetimeoffset NOT NULL,
    [Attempts] int NOT NULL DEFAULT 0,
    [LockedUntil] datetimeoffset NULL,
    [LastFailure] varchar(64) NULL,
    CONSTRAINT [PK_DeletionConfirmations] PRIMARY KEY ([UserId]),
    CONSTRAINT [CK_DeletionConfirmations_Attempts] CHECK ([Attempts] >= 0),
    CONSTRAINT [CK_DeletionConfirmations_DeleteBy] CHECK ([ErasureCompletedAt] IS NULL OR [DeleteBy] <= DATEADD(hour, 24, [ErasureCompletedAt])),
    CONSTRAINT [CK_DeletionConfirmations_Due] CHECK (([ErasureCompletedAt] IS NULL AND [NextAttemptAt] IS NULL) OR ([ErasureCompletedAt] IS NOT NULL AND [NextAttemptAt] IS NOT NULL)),
    CONSTRAINT [FK_DeletionConfirmations_UserErasures_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[UserErasures] ([UserId])
);
GO

CREATE INDEX [IX_DeletionConfirmations_DeleteBy] ON [auth].[DeletionConfirmations] ([DeleteBy]);
GO

CREATE INDEX [IX_DeletionConfirmations_NextAttemptAt] ON [auth].[DeletionConfirmations] ([NextAttemptAt]) WHERE [NextAttemptAt] IS NOT NULL;
GO

CREATE UNIQUE INDEX [UX_DeletionConfirmations_MessageId] ON [auth].[DeletionConfirmations] ([MessageId]);
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261031162146_AddDeletionConfirmations', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [auth].[EmailVerificationTokens] (
    [Id] uniqueidentifier NOT NULL,
    [UserId] uniqueidentifier NOT NULL,
    [TokenHash] binary(32) NOT NULL,
    [IssuedAt] datetimeoffset NOT NULL,
    [ExpiresAt] datetimeoffset NOT NULL,
    [ConsumedAt] datetimeoffset NULL,
    [SupersededAt] datetimeoffset NULL,
    CONSTRAINT [PK_EmailVerificationTokens] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_EmailVerificationTokens_Expiry] CHECK ([ExpiresAt] > [IssuedAt]),
    CONSTRAINT [CK_EmailVerificationTokens_State] CHECK (NOT ([ConsumedAt] IS NOT NULL AND [SupersededAt] IS NOT NULL)),
    CONSTRAINT [FK_EmailVerificationTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [auth].[Users] ([Id]) ON DELETE CASCADE
);
GO

CREATE UNIQUE INDEX [IX_EmailVerificationTokens_TokenHash] ON [auth].[EmailVerificationTokens] ([TokenHash]);
GO

CREATE INDEX [IX_EmailVerificationTokens_UserId_IssuedAt] ON [auth].[EmailVerificationTokens] ([UserId], [IssuedAt]);
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261101041800_AddEmailVerificationTokens', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

DROP INDEX [UX_Users_NormalizedEmail] ON [auth].[Users];
GO

DROP INDEX [UserNameIndex] ON [auth].[Users];
GO

ALTER TABLE [auth].[Users] ALTER COLUMN [Email] ADD MASKED WITH (FUNCTION = 'email()');
GO

ALTER TABLE [auth].[Users] ALTER COLUMN [NormalizedEmail] ADD MASKED WITH (FUNCTION = 'email()');
GO

ALTER TABLE [auth].[Users] ALTER COLUMN [UserName] ADD MASKED WITH (FUNCTION = 'email()');
GO

ALTER TABLE [auth].[Users] ALTER COLUMN [NormalizedUserName] ADD MASKED WITH (FUNCTION = 'email()');
GO

CREATE UNIQUE INDEX [UX_Users_NormalizedEmail] ON [auth].[Users] ([NormalizedEmail]) WHERE [NormalizedEmail] IS NOT NULL;
GO

CREATE UNIQUE INDEX [UserNameIndex] ON [auth].[Users] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL;
GO

ALTER TABLE [auth].[DeletionConfirmations] ALTER COLUMN [Email] ADD MASKED WITH (FUNCTION = 'email()');
GO

CREATE VIEW [auth].[vw_UserDirectory] AS
SELECT u.[Id] AS [UserId],
       u.[Email],
       u.[EmailConfirmed], u.[CreatedAt],
       CAST(CASE WHEN u.[PasswordHash] IS NULL THEN 0 ELSE 1 END AS bit) AS [HasPassword],
       CAST(CASE WHEN EXISTS (SELECT 1 FROM [auth].[UserLogins] l WHERE l.[UserId] = u.[Id] AND l.[LoginProvider] = N'Google') THEN 1 ELSE 0 END AS bit) AS [HasGoogleLogin],
       CAST(CASE WHEN u.[LockoutEnd] > SYSDATETIMEOFFSET() THEN 1 ELSE 0 END AS bit) AS [IsLockedOut],
       (SELECT STRING_AGG(r.[Name], N', ') WITHIN GROUP (ORDER BY r.[Name])
        FROM [auth].[UserRoles] ur JOIN [auth].[Roles] r ON r.[Id] = ur.[RoleId] WHERE ur.[UserId] = u.[Id]) AS [Roles],
       (SELECT COUNT(*) FROM [auth].[RefreshSessions] s
        WHERE s.[UserId] = u.[Id] AND s.[RevokedAt] IS NULL AND s.[ExpiresAt] > SYSDATETIMEOFFSET()) AS [ActiveSessions]
FROM [auth].[Users] u;
GO

CREATE VIEW [auth].[vw_AccountDeletions] AS
SELECT e.[UserId], e.[RequestedAt], e.[MainErasedAt],
       CASE WHEN e.[MainErasedAt] IS NULL THEN N'Pending' ELSE N'Completed' END AS [State],
       DATEDIFF(day, e.[RequestedAt], ISNULL(e.[MainErasedAt], SYSDATETIMEOFFSET())) AS [DaysTaken],
       CAST(CASE WHEN DATEDIFF(day, e.[RequestedAt], ISNULL(e.[MainErasedAt], SYSDATETIMEOFFSET())) > 30 THEN 1 ELSE 0 END AS bit) AS [Over30Days],
       e.[Attempts],
       CAST(CASE WHEN EXISTS (SELECT 1 FROM [auth].[DeletionConfirmations] c WHERE c.[UserId] = e.[UserId]) THEN 1 ELSE 0 END AS bit) AS [ConfirmationMailPending]
FROM [auth].[UserErasures] e;
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261114153427_AddReportingViewsAndEmailMasking', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [auth].[EmailSendLog] (
    [Id] uniqueidentifier NOT NULL,
    [SentAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_EmailSendLog] PRIMARY KEY ([Id])
);
GO

CREATE INDEX [IX_EmailSendLog_SentAt] ON [auth].[EmailSendLog] ([SentAt]);
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261124220407_AddEmailSendLog', N'10.0.16');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [auth].[Users] ADD [RemovalDueAt] datetimeoffset NULL;
GO

ALTER TABLE [auth].[Users] ADD [RemovalKept] bit NOT NULL DEFAULT CAST(0 AS bit);
GO

ALTER TABLE [auth].[UserErasures] ADD [Origin] tinyint NOT NULL DEFAULT CAST(0 AS tinyint);
GO

CREATE TABLE [auth].[UnverifiedRemovalState] (
    [Id] tinyint NOT NULL,
    [LastRunAt] datetimeoffset NULL,
    [NextRunAt] datetimeoffset NULL,
    CONSTRAINT [PK_UnverifiedRemovalState] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_UnverifiedRemovalState_Singleton] CHECK ([Id] = 1)
);
GO

IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'LastRunAt', N'NextRunAt') AND [object_id] = OBJECT_ID(N'[auth].[UnverifiedRemovalState]'))
    SET IDENTITY_INSERT [auth].[UnverifiedRemovalState] ON;
INSERT INTO [auth].[UnverifiedRemovalState] ([Id], [LastRunAt], [NextRunAt])
VALUES (CAST(1 AS tinyint), NULL, NULL);
IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'LastRunAt', N'NextRunAt') AND [object_id] = OBJECT_ID(N'[auth].[UnverifiedRemovalState]'))
    SET IDENTITY_INSERT [auth].[UnverifiedRemovalState] OFF;
GO

INSERT INTO [auth].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261217185451_AddUnverifiedRemoval', N'10.0.16');
GO

COMMIT;
GO

