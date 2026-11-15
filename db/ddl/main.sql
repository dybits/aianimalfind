-- Main service database: full schema, generated from the EF Core migrations.
-- Do not edit by hand. Regenerate with: pwsh db/generate-ddl.ps1
-- Apply to an empty database: sqlcmd -I -b -d <database> -i db/ddl/main.sql

IF OBJECT_ID(N'[main].[__EFMigrationsHistory]') IS NULL
BEGIN
    IF SCHEMA_ID(N'main') IS NULL EXEC(N'CREATE SCHEMA [main];');
    CREATE TABLE [main].[__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF SCHEMA_ID(N'main') IS NULL EXEC(N'CREATE SCHEMA [main];');
GO

CREATE TABLE [main].[Authors] (
    [UserId] uniqueidentifier NOT NULL,
    [Email] nvarchar(254) NOT NULL,
    [FirstSeenAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Authors] PRIMARY KEY ([UserId])
);
GO

CREATE TABLE [main].[OutboxMessages] (
    [Id] uniqueidentifier NOT NULL,
    [MessageId] uniqueidentifier NOT NULL,
    [Type] varchar(100) NOT NULL,
    [Payload] nvarchar(max) NOT NULL,
    [OccurredAt] datetimeoffset NOT NULL,
    [DispatchedAt] datetimeoffset NULL,
    [Attempts] int NOT NULL,
    CONSTRAINT [PK_OutboxMessages] PRIMARY KEY ([Id])
);
GO

CREATE TABLE [main].[Listings] (
    [Id] uniqueidentifier NOT NULL,
    [AuthorId] uniqueidentifier NOT NULL,
    [Type] tinyint NOT NULL,
    [Species] tinyint NOT NULL,
    [Status] tinyint NOT NULL,
    [IsDeleted] bit NOT NULL,
    [DeletedAt] datetimeoffset NULL,
    [Title] nvarchar(140) NOT NULL,
    [AreaText] nvarchar(100) NOT NULL,
    [Location] geography NOT NULL,
    [PublicLocation] geography NOT NULL,
    [RadiusMetres] int NOT NULL,
    [OccurredOn] date NOT NULL,
    [Description] nvarchar(2000) NOT NULL,
    [Breed] nvarchar(60) NULL,
    [Colour] nvarchar(100) NULL,
    [Size] tinyint NULL,
    [Collar] tinyint NOT NULL,
    [ChipNumber] nvarchar(23) NULL,
    [SightingOnly] bit NOT NULL,
    [ShowEmail] bit NOT NULL,
    [ContactPhone] varchar(16) NULL,
    [CloseReason] tinyint NULL,
    [ClosedAt] datetimeoffset NULL,
    [RemovalReason] nvarchar(500) NULL,
    [RemovedAt] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_Listings] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Listings_CloseReason] CHECK ([CloseReason] IS NULL OR [CloseReason] IN (1, 2, 3, 4)),
    CONSTRAINT [CK_Listings_Collar] CHECK ([Collar] IN (1, 2, 3)),
    CONSTRAINT [CK_Listings_ContactPhone] CHECK ([ContactPhone] IS NULL OR LEN([ContactPhone]) BETWEEN 7 AND 16),
    CONSTRAINT [CK_Listings_RadiusMetres] CHECK ([RadiusMetres] BETWEEN 50 AND 10000),
    CONSTRAINT [CK_Listings_SightingOnly] CHECK ([SightingOnly] = 0 OR [Type] = 2),
    CONSTRAINT [CK_Listings_Size] CHECK ([Size] IS NULL OR [Size] IN (1, 2, 3)),
    CONSTRAINT [CK_Listings_Species] CHECK ([Species] IN (1, 2, 3, 4)),
    CONSTRAINT [CK_Listings_Status] CHECK ([Status] IN (1, 2, 3)),
    CONSTRAINT [CK_Listings_Type] CHECK ([Type] IN (1, 2)),
    CONSTRAINT [FK_Listings_Authors_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [main].[Authors] ([UserId])
);
GO

CREATE TABLE [main].[ListingPhotos] (
    [Id] uniqueidentifier NOT NULL,
    [ListingId] uniqueidentifier NOT NULL,
    [Position] tinyint NOT NULL,
    [Width] int NOT NULL,
    [Height] int NOT NULL,
    [FullBytes] int NOT NULL,
    [ThumbBytes] int NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ListingPhotos] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_ListingPhotos_Position] CHECK ([Position] BETWEEN 0 AND 4),
    CONSTRAINT [FK_ListingPhotos_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [main].[Listings] ([Id]) ON DELETE CASCADE
);
GO

CREATE UNIQUE INDEX [IX_ListingPhotos_ListingId_Position] ON [main].[ListingPhotos] ([ListingId], [Position]);
GO

CREATE INDEX [IX_Listings_AuthorId_CreatedAt] ON [main].[Listings] ([AuthorId], [CreatedAt]) INCLUDE ([Status], [IsDeleted]);
GO

CREATE INDEX [IX_Listings_Public_CreatedAt] ON [main].[Listings] ([CreatedAt] DESC, [Id]) INCLUDE ([Type], [Species], [OccurredOn], [AreaText], [Title], [SightingOnly]) WHERE [Status] = 1 AND [IsDeleted] = 0;
GO

CREATE INDEX [IX_Listings_Public_Type_Species_OccurredOn] ON [main].[Listings] ([Type], [Species], [OccurredOn]) WHERE [Status] = 1 AND [IsDeleted] = 0;
GO

CREATE INDEX [IX_OutboxMessages_Pending] ON [main].[OutboxMessages] ([OccurredAt]) WHERE [DispatchedAt] IS NULL;
GO

CREATE UNIQUE INDEX [UX_OutboxMessages_MessageId] ON [main].[OutboxMessages] ([MessageId]);
GO

CREATE SPATIAL INDEX SIX_Listings_PublicLocation ON main.Listings(PublicLocation) USING GEOGRAPHY_AUTO_GRID;
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261013231238_InitialMainSchema', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [main].[ListingReports] (
    [Id] uniqueidentifier NOT NULL,
    [ListingId] uniqueidentifier NOT NULL,
    [ReporterId] uniqueidentifier NOT NULL,
    [Reason] tinyint NOT NULL,
    [Comment] nvarchar(500) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [ResolvedAt] datetimeoffset NULL,
    [Resolution] tinyint NULL,
    CONSTRAINT [PK_ListingReports] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_ListingReports_Reason] CHECK ([Reason] IN (1, 2, 3, 4)),
    CONSTRAINT [CK_ListingReports_Resolution] CHECK ([Resolution] IS NULL OR [Resolution] IN (1, 2, 3)),
    CONSTRAINT [CK_ListingReports_Resolved] CHECK (([ResolvedAt] IS NULL AND [Resolution] IS NULL) OR ([ResolvedAt] IS NOT NULL AND [Resolution] IS NOT NULL)),
    CONSTRAINT [FK_ListingReports_Authors_ReporterId] FOREIGN KEY ([ReporterId]) REFERENCES [main].[Authors] ([UserId]),
    CONSTRAINT [FK_ListingReports_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [main].[Listings] ([Id])
);
GO

CREATE TABLE [main].[ModerationActions] (
    [Id] uniqueidentifier NOT NULL,
    [ListingId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [ActorEmail] nvarchar(254) NOT NULL,
    [Action] tinyint NOT NULL,
    [Reason] nvarchar(500) NOT NULL,
    [OccurredAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ModerationActions] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_ModerationActions_Action] CHECK ([Action] IN (1, 2, 3)),
    CONSTRAINT [FK_ModerationActions_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [main].[Listings] ([Id])
);
GO

CREATE INDEX [IX_ListingReports_Open] ON [main].[ListingReports] ([ListingId]) WHERE [ResolvedAt] IS NULL;
GO

CREATE INDEX [IX_ListingReports_ReporterId_CreatedAt] ON [main].[ListingReports] ([ReporterId], [CreatedAt]);
GO

CREATE UNIQUE INDEX [UX_ListingReports_ListingId_ReporterId] ON [main].[ListingReports] ([ListingId], [ReporterId]);
GO

CREATE INDEX [IX_ModerationActions_ListingId_OccurredAt] ON [main].[ModerationActions] ([ListingId], [OccurredAt]);
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261017225552_ListingReportsAndModeration', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [main].[ModerationActions] ADD [ActiveLimitApplied] bit NOT NULL DEFAULT CAST(0 AS bit);
GO

ALTER TABLE [main].[ModerationActions] ADD [ResultingStatus] tinyint NULL;
GO

ALTER TABLE [main].[Listings] ADD [StatusBeforeRemoval] tinyint NULL;
GO

ALTER TABLE [main].[ModerationActions] ADD CONSTRAINT [CK_ModerationActions_ResultingStatus] CHECK ([ResultingStatus] IS NULL OR [ResultingStatus] IN (1, 2, 3));
GO

ALTER TABLE [main].[Listings] ADD CONSTRAINT [CK_Listings_StatusBeforeRemoval] CHECK ([StatusBeforeRemoval] IS NULL OR [StatusBeforeRemoval] IN (1, 2));
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261018133832_AddRestoreStatusAndAuditOutcome', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [main].[Listings] ADD [WhereNow] tinyint NULL;
GO

ALTER TABLE [main].[Listings] ADD [WhereNowName] nvarchar(100) NULL;
GO

UPDATE [main].[Listings] SET [WhereNow] = 1 WHERE [Type] = 2 AND [SightingOnly] = 0 AND [WhereNow] IS NULL;
GO

ALTER TABLE [main].[Listings] ADD CONSTRAINT [CK_Listings_WhereNow] CHECK ([WhereNow] IS NULL OR [WhereNow] IN (1, 2, 3));
GO

ALTER TABLE [main].[Listings] ADD CONSTRAINT [CK_Listings_WhereNowConsistency] CHECK (([WhereNow] IS NULL AND [WhereNowName] IS NULL AND ([Type] = 1 OR [SightingOnly] = 1)) OR ([Type] = 2 AND [SightingOnly] = 0 AND (([WhereNow] = 1 AND [WhereNowName] IS NULL) OR ([WhereNow] IN (2, 3) AND [WhereNowName] IS NOT NULL AND LEN([WhereNowName]) BETWEEN 2 AND 100))));
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261026095906_AddFoundWhereNow', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

UPDATE [main].[Listings] SET [ContactPhone] = NULL, [ShowEmail] = 0 WHERE [ContactPhone] IS NOT NULL OR [ShowEmail] = 1;
GO

ALTER TABLE [main].[Listings] DROP CONSTRAINT [CK_Listings_ContactPhone];
GO

DECLARE @var nvarchar(max);
SELECT @var = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[main].[Listings]') AND [c].[name] = N'ContactPhone');
IF @var IS NOT NULL EXEC(N'ALTER TABLE [main].[Listings] DROP CONSTRAINT ' + @var + ';');
ALTER TABLE [main].[Listings] DROP COLUMN [ContactPhone];
GO

DECLARE @var1 nvarchar(max);
SELECT @var1 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[main].[Listings]') AND [c].[name] = N'ShowEmail');
IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [main].[Listings] DROP CONSTRAINT ' + @var1 + ';');
ALTER TABLE [main].[Listings] DROP COLUMN [ShowEmail];
GO

ALTER TABLE [main].[Listings] REBUILD;
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261026122129_RemoveListingContact', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

ALTER TABLE [main].[ModerationActions] DROP CONSTRAINT [FK_ModerationActions_Listings_ListingId];
GO

DECLARE @var2 nvarchar(max);
SELECT @var2 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[main].[ModerationActions]') AND [c].[name] = N'ActorEmail');
IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [main].[ModerationActions] DROP CONSTRAINT ' + @var2 + ';');
ALTER TABLE [main].[ModerationActions] ALTER COLUMN [ActorEmail] nvarchar(254) NULL;
GO

DECLARE @var3 nvarchar(max);
SELECT @var3 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[main].[Authors]') AND [c].[name] = N'Email');
IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [main].[Authors] DROP CONSTRAINT ' + @var3 + ';');
ALTER TABLE [main].[Authors] ALTER COLUMN [Email] nvarchar(254) NULL;
GO

ALTER TABLE [main].[Authors] ADD [ErasedAt] datetimeoffset NULL;
GO

CREATE TABLE [main].[PhotoFolderErasures] (
    [ListingId] uniqueidentifier NOT NULL,
    [RequestedAt] datetimeoffset NOT NULL,
    [Attempts] int NOT NULL,
    [NextAttemptAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_PhotoFolderErasures] PRIMARY KEY ([ListingId])
);
GO

ALTER TABLE [main].[Authors] ADD CONSTRAINT [CK_Authors_Erased] CHECK (([ErasedAt] IS NULL AND [Email] IS NOT NULL) OR ([ErasedAt] IS NOT NULL AND [Email] IS NULL));
GO

CREATE INDEX [IX_PhotoFolderErasures_NextAttemptAt] ON [main].[PhotoFolderErasures] ([NextAttemptAt]);
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261027165820_AccountErasure', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [main].[EmailOutbox] (
    [Id] bigint NOT NULL IDENTITY,
    [MessageId] uniqueidentifier NOT NULL,
    [Kind] tinyint NOT NULL,
    [RecipientUserId] uniqueidentifier NOT NULL,
    [CounterpartUserId] uniqueidentifier NULL,
    [ContactRequestId] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [Attempts] int NOT NULL,
    [NextAttemptAt] datetimeoffset NOT NULL,
    [LockedUntil] datetimeoffset NULL,
    [FailedAt] datetimeoffset NULL,
    [LastFailure] varchar(64) NULL,
    CONSTRAINT [PK_EmailOutbox] PRIMARY KEY ([Id])
);
GO

CREATE INDEX [IX_EmailOutbox_CounterpartUserId] ON [main].[EmailOutbox] ([CounterpartUserId]);
GO

CREATE INDEX [IX_EmailOutbox_NextAttemptAt] ON [main].[EmailOutbox] ([NextAttemptAt]) WHERE [FailedAt] IS NULL;
GO

CREATE INDEX [IX_EmailOutbox_RecipientUserId] ON [main].[EmailOutbox] ([RecipientUserId]);
GO

CREATE UNIQUE INDEX [UX_EmailOutbox_MessageId] ON [main].[EmailOutbox] ([MessageId]);
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261028014638_AddEmailOutbox', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE TABLE [main].[ContactRequests] (
    [Id] uniqueidentifier NOT NULL,
    [Origin] tinyint NOT NULL,
    [TargetListingId] uniqueidentifier NOT NULL,
    [AuthorId] uniqueidentifier NOT NULL,
    [RequesterId] uniqueidentifier NOT NULL,
    [Status] tinyint NOT NULL,
    [CancelReason] tinyint NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [RequesterConsentVersion] tinyint NOT NULL,
    [ExpiresAt] datetimeoffset NOT NULL,
    [ClosedAt] datetimeoffset NULL,
    [AcceptedAt] datetimeoffset NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_ContactRequests] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_ContactRequests_Accepted] CHECK (([Status] = 2 AND [AcceptedAt] IS NOT NULL) OR ([Status] <> 2 AND [AcceptedAt] IS NULL)),
    CONSTRAINT [CK_ContactRequests_CancelReason] CHECK (([Status] = 5 AND [CancelReason] IN (1, 2, 3)) OR ([Status] <> 5 AND [CancelReason] IS NULL)),
    CONSTRAINT [CK_ContactRequests_Expiry] CHECK ([ExpiresAt] > [CreatedAt]),
    CONSTRAINT [CK_ContactRequests_Open] CHECK (([Status] = 1 AND [ClosedAt] IS NULL) OR ([Status] <> 1 AND [ClosedAt] IS NOT NULL)),
    CONSTRAINT [CK_ContactRequests_Origin] CHECK ([Origin] IN (1, 2)),
    CONSTRAINT [CK_ContactRequests_Parties] CHECK ([RequesterId] <> [AuthorId]),
    CONSTRAINT [CK_ContactRequests_Status] CHECK ([Status] IN (1, 2, 3, 4, 5)),
    CONSTRAINT [FK_ContactRequests_Authors_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [main].[Authors] ([UserId]),
    CONSTRAINT [FK_ContactRequests_Authors_RequesterId] FOREIGN KEY ([RequesterId]) REFERENCES [main].[Authors] ([UserId]),
    CONSTRAINT [FK_ContactRequests_Listings_TargetListingId] FOREIGN KEY ([TargetListingId]) REFERENCES [main].[Listings] ([Id])
);
GO

CREATE TABLE [main].[ContactRequestListings] (
    [ContactRequestId] uniqueidentifier NOT NULL,
    [ListingId] uniqueidentifier NOT NULL,
    [Position] tinyint NOT NULL,
    CONSTRAINT [PK_ContactRequestListings] PRIMARY KEY ([ContactRequestId], [ListingId]),
    CONSTRAINT [CK_ContactRequestListings_Position] CHECK ([Position] BETWEEN 0 AND 2),
    CONSTRAINT [FK_ContactRequestListings_ContactRequests_ContactRequestId] FOREIGN KEY ([ContactRequestId]) REFERENCES [main].[ContactRequests] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_ContactRequestListings_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [main].[Listings] ([Id])
);
GO

CREATE INDEX [IX_EmailOutbox_ContactRequestId] ON [main].[EmailOutbox] ([ContactRequestId]);
GO

CREATE UNIQUE INDEX [UX_EmailOutbox_Dedup] ON [main].[EmailOutbox] ([Kind], [ContactRequestId], [RecipientUserId]) WHERE [ContactRequestId] IS NOT NULL;
GO

CREATE INDEX [IX_ContactRequestListings_ListingId] ON [main].[ContactRequestListings] ([ListingId]);
GO

CREATE INDEX [IX_ContactRequests_AuthorId_CreatedAt] ON [main].[ContactRequests] ([AuthorId], [CreatedAt]) INCLUDE ([Status]);
GO

CREATE INDEX [IX_ContactRequests_Open_ExpiresAt] ON [main].[ContactRequests] ([ExpiresAt]) WHERE [Status] = 1;
GO

CREATE INDEX [IX_ContactRequests_RequesterId_CreatedAt] ON [main].[ContactRequests] ([RequesterId], [CreatedAt]);
GO

CREATE INDEX [IX_ContactRequests_TargetListingId_Status] ON [main].[ContactRequests] ([TargetListingId], [Status]);
GO

CREATE UNIQUE INDEX [UX_ContactRequests_OpenPerRequesterListing] ON [main].[ContactRequests] ([RequesterId], [TargetListingId]) WHERE [Status] = 1;
GO

ALTER TABLE [main].[EmailOutbox] ADD CONSTRAINT [FK_EmailOutbox_ContactRequests_ContactRequestId] FOREIGN KEY ([ContactRequestId]) REFERENCES [main].[ContactRequests] ([Id]) ON DELETE CASCADE;
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261028150333_AddContactRequests', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

CREATE VIEW [main].[vw_PublicListings] AS
SELECT l.[Id],
       CASE l.[Type] WHEN 1 THEN N'Lost' WHEN 2 THEN N'Found' END AS [Type],
       CASE l.[Species] WHEN 1 THEN N'Dog' WHEN 2 THEN N'Cat' WHEN 3 THEN N'Bird' WHEN 4 THEN N'Other' END AS [Species],
       l.[Title], l.[AreaText],
       l.[PublicLocation].Lat AS [PublicLatitude], l.[PublicLocation].Long AS [PublicLongitude],
       l.[OccurredOn], l.[Breed], l.[Colour],
       CASE l.[Size] WHEN 1 THEN N'Small' WHEN 2 THEN N'Medium' WHEN 3 THEN N'Large' END AS [Size],
       l.[SightingOnly],
       CASE l.[WhereNow] WHEN 1 THEN N'With the finder' WHEN 2 THEN N'Shelter' WHEN 3 THEN N'Vet clinic' END AS [WhereNow],
       l.[WhereNowName],
       (SELECT COUNT(*) FROM [main].[ListingPhotos] p WHERE p.[ListingId] = l.[Id]) AS [PhotoCount],
       l.[CreatedAt]
FROM [main].[Listings] l
WHERE l.[Status] = 1 AND l.[IsDeleted] = 0;
GO

CREATE VIEW [main].[vw_OpenReports] AS
SELECT l.[Id] AS [ListingId], l.[Title],
       CASE l.[Status] WHEN 1 THEN N'Active' WHEN 2 THEN N'Closed' WHEN 3 THEN N'Removed' END AS [ListingStatus],
       COUNT(*) AS [OpenReports],
       MIN(r.[CreatedAt]) AS [OldestReportAt],
       DATEDIFF(hour, MIN(r.[CreatedAt]), SYSDATETIMEOFFSET()) AS [HoursWaiting],
       CAST(CASE WHEN DATEDIFF(hour, MIN(r.[CreatedAt]), SYSDATETIMEOFFSET()) >= 24 THEN 1 ELSE 0 END AS bit) AS [Overdue]
FROM [main].[ListingReports] r
JOIN [main].[Listings] l ON l.[Id] = r.[ListingId]
WHERE r.[ResolvedAt] IS NULL
GROUP BY l.[Id], l.[Title], l.[Status];
GO

CREATE VIEW [main].[vw_ReportHandlingByMonth] AS
SELECT DATEFROMPARTS(YEAR(r.[CreatedAt]), MONTH(r.[CreatedAt]), 1) AS [Month],
       COUNT(*) AS [Reports],
       COUNT(r.[ResolvedAt]) AS [Resolved],
       SUM(CASE WHEN r.[ResolvedAt] IS NOT NULL AND DATEDIFF(minute, r.[CreatedAt], r.[ResolvedAt]) <= 1440 THEN 1 ELSE 0 END) AS [ResolvedWithin24Hours],
       CAST(100.0 * SUM(CASE WHEN r.[ResolvedAt] IS NOT NULL AND DATEDIFF(minute, r.[CreatedAt], r.[ResolvedAt]) <= 1440 THEN 1 ELSE 0 END) / COUNT(*) AS decimal(5, 1)) AS [PercentWithin24Hours]
FROM [main].[ListingReports] r
GROUP BY DATEFROMPARTS(YEAR(r.[CreatedAt]), MONTH(r.[CreatedAt]), 1);
GO

CREATE VIEW [main].[vw_ContactRequestOutcomes] AS
SELECT CASE c.[Status] WHEN 1 THEN N'Open' WHEN 2 THEN N'Accepted' WHEN 3 THEN N'Declined' WHEN 4 THEN N'Expired' WHEN 5 THEN N'Cancelled' END AS [Status],
       COUNT(*) AS [Requests],
       AVG(CAST(DATEDIFF(minute, c.[CreatedAt], c.[ClosedAt]) AS decimal(18, 2))) / 60 AS [AverageHoursToClose]
FROM [main].[ContactRequests] c
GROUP BY c.[Status];
GO

CREATE TRIGGER [main].[TR_ModerationActions_AppendOnly] ON [main].[ModerationActions]
AFTER UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM inserted)
    BEGIN
        IF EXISTS (SELECT 1 FROM deleted)
            THROW 51001, 'main.ModerationActions is an append-only audit trail: rows cannot be deleted.', 1;
        RETURN;
    END;
    IF (SELECT COUNT(*) FROM inserted i JOIN deleted d ON d.[Id] = i.[Id]) <> (SELECT COUNT(*) FROM deleted)
       OR EXISTS (
            SELECT 1
            FROM inserted i
            JOIN deleted d ON d.[Id] = i.[Id]
            WHERE i.[ListingId] <> d.[ListingId]
               OR i.[ActorUserId] <> d.[ActorUserId]
               OR i.[Action] <> d.[Action]
               OR i.[Reason] <> d.[Reason]
               OR i.[OccurredAt] <> d.[OccurredAt]
               OR i.[ActiveLimitApplied] <> d.[ActiveLimitApplied]
               OR ISNULL(i.[ResultingStatus], 0) <> ISNULL(d.[ResultingStatus], 0)
               OR i.[ActorEmail] IS NOT NULL AND (d.[ActorEmail] IS NULL OR i.[ActorEmail] <> d.[ActorEmail]))
        THROW 51002, 'main.ModerationActions is an append-only audit trail: only ActorEmail can be cleared.', 1;
END;
GO

ALTER TABLE [main].[Authors] ALTER COLUMN [Email] ADD MASKED WITH (FUNCTION = 'email()');
GO

ALTER TABLE [main].[ModerationActions] ALTER COLUMN [ActorEmail] ADD MASKED WITH (FUNCTION = 'email()');
GO

ALTER TABLE [main].[Listings] ALTER COLUMN [ChipNumber] ADD MASKED WITH (FUNCTION = 'partial(0, "***********", 4)');
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261114153421_AddReportingViewsAuditTriggerAndMasking', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

DELETE FROM [main].[OutboxMessages] WHERE [Type] = N'PhotoUploadedV1';
GO

INSERT INTO [main].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261115135415_RemovePhotoUploadedOutboxRows', N'10.0.12');
GO

COMMIT;
GO

