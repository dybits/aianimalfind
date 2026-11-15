-- AiAnalysis service database: full schema, generated from the EF Core migrations.
-- Do not edit by hand. Regenerate with: pwsh db/generate-ddl.ps1
-- Apply to an empty database: sqlcmd -I -b -d <database> -i db/ddl/ai.sql

IF OBJECT_ID(N'[ai].[__EFMigrationsHistory]') IS NULL
BEGIN
    IF SCHEMA_ID(N'ai') IS NULL EXEC(N'CREATE SCHEMA [ai];');
    CREATE TABLE [ai].[__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF SCHEMA_ID(N'ai') IS NULL EXEC(N'CREATE SCHEMA [ai];');
GO

CREATE TABLE [ai].[DailyUsage] (
    [Day] date NOT NULL,
    [ClaudeCalls] int NOT NULL,
    [EmbeddingCalls] int NOT NULL,
    [InputTokens] bigint NOT NULL,
    [OutputTokens] bigint NOT NULL,
    [CacheReadTokens] bigint NOT NULL,
    [CostMicroUsd] bigint NOT NULL,
    CONSTRAINT [PK_DailyUsage] PRIMARY KEY ([Day])
);
GO

CREATE TABLE [ai].[Listings] (
    [ListingId] uniqueidentifier NOT NULL,
    [SourceVersion] bigint NOT NULL,
    [Status] tinyint NOT NULL,
    [ListingType] tinyint NOT NULL,
    [Species] tinyint NOT NULL,
    [OccurredOn] date NOT NULL,
    [Location] geography NOT NULL,
    [AuthorRef] binary(32) NOT NULL,
    [StatusSince] datetimeoffset NOT NULL,
    [PurgeAfter] datetimeoffset NULL,
    [AnalysisState] tinyint NOT NULL,
    [Notice] tinyint NOT NULL,
    CONSTRAINT [PK_Listings] PRIMARY KEY ([ListingId]),
    CONSTRAINT [CK_Listings_AnalysisState] CHECK ([AnalysisState] BETWEEN 0 AND 5),
    CONSTRAINT [CK_Listings_ListingType] CHECK ([ListingType] IN (1, 2)),
    CONSTRAINT [CK_Listings_Notice] CHECK ([Notice] IN (0, 1)),
    CONSTRAINT [CK_Listings_Species] CHECK ([Species] IN (1, 2, 3, 4)),
    CONSTRAINT [CK_Listings_Status] CHECK ([Status] IN (1, 2, 3))
);
GO

CREATE TABLE [ai].[ListingEmbeddings] (
    [ListingId] uniqueidentifier NOT NULL,
    [ModelId] varchar(64) NOT NULL,
    [Vector] vector(1536) NOT NULL,
    [TraitsHash] binary(32) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ListingEmbeddings] PRIMARY KEY ([ListingId]),
    CONSTRAINT [FK_ListingEmbeddings_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [ai].[Listings] ([ListingId]) ON DELETE CASCADE
);
GO

CREATE TABLE [ai].[ListingTraits] (
    [ListingId] uniqueidentifier NOT NULL,
    [DetectedSpecies] tinyint NULL,
    [SpeciesConfidence] float NULL,
    [BreedGuess] nvarchar(60) NULL,
    [BreedConfidence] float NULL,
    [Size] tinyint NULL,
    [SizeConfidence] float NULL,
    [Collar] tinyint NULL,
    [CollarDescription] nvarchar(40) NULL,
    [CollarConfidence] float NULL,
    [Markings] nvarchar(200) NULL,
    [MarkingsConfidence] float NULL,
    [Description] nvarchar(400) NOT NULL,
    [TraitsHash] binary(32) NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ListingTraits] PRIMARY KEY ([ListingId]),
    CONSTRAINT [CK_ListingTraits_Collar] CHECK ([Collar] IS NULL OR [Collar] IN (1, 2)),
    CONSTRAINT [CK_ListingTraits_DetectedSpecies] CHECK ([DetectedSpecies] IS NULL OR [DetectedSpecies] IN (1, 2, 3, 4)),
    CONSTRAINT [CK_ListingTraits_Size] CHECK ([Size] IS NULL OR [Size] IN (1, 2, 3)),
    CONSTRAINT [FK_ListingTraits_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [ai].[Listings] ([ListingId]) ON DELETE CASCADE
);
GO

CREATE TABLE [ai].[ListingWork] (
    [ListingId] uniqueidentifier NOT NULL,
    [RequestedVersion] bigint NOT NULL,
    [ProcessedVersion] bigint NOT NULL,
    [LeaseOwner] uniqueidentifier NULL,
    [LeaseUntil] datetimeoffset NULL,
    [CyclesDay] date NULL,
    [CyclesToday] tinyint NOT NULL,
    CONSTRAINT [PK_ListingWork] PRIMARY KEY ([ListingId]),
    CONSTRAINT [FK_ListingWork_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [ai].[Listings] ([ListingId]) ON DELETE CASCADE
);
GO

CREATE TABLE [ai].[Photos] (
    [PhotoId] uniqueidentifier NOT NULL,
    [ListingId] uniqueidentifier NOT NULL,
    [Position] tinyint NOT NULL,
    [State] tinyint NOT NULL,
    [DeferredUntil] datetimeoffset NULL,
    [FailCount] tinyint NOT NULL,
    [LastAttemptAt] datetimeoffset NULL,
    CONSTRAINT [PK_Photos] PRIMARY KEY ([PhotoId]),
    CONSTRAINT [CK_Photos_Position] CHECK ([Position] BETWEEN 0 AND 4),
    CONSTRAINT [CK_Photos_State] CHECK ([State] BETWEEN 0 AND 4),
    CONSTRAINT [FK_Photos_Listings_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [ai].[Listings] ([ListingId]) ON DELETE CASCADE
);
GO

CREATE TABLE [ai].[ListingTraitColours] (
    [ListingId] uniqueidentifier NOT NULL,
    [Ordinal] tinyint NOT NULL,
    [Colour] nvarchar(30) NOT NULL,
    [Confidence] float NOT NULL,
    [IsAlternative] bit NOT NULL,
    CONSTRAINT [PK_ListingTraitColours] PRIMARY KEY ([ListingId], [Ordinal]),
    CONSTRAINT [FK_ListingTraitColours_ListingTraits_ListingId] FOREIGN KEY ([ListingId]) REFERENCES [ai].[ListingTraits] ([ListingId]) ON DELETE CASCADE
);
GO

CREATE TABLE [ai].[PhotoSteps] (
    [Id] uniqueidentifier NOT NULL,
    [PhotoId] uniqueidentifier NOT NULL,
    [ChainKey] binary(32) NOT NULL,
    [PromptVersion] varchar(32) NOT NULL,
    [ModelId] varchar(64) NOT NULL,
    [Mode] tinyint NOT NULL,
    [Outcome] tinyint NOT NULL,
    [SameAnimal] tinyint NOT NULL,
    [SameAnimalConfidence] float NOT NULL,
    [ResultJson] nvarchar(4000) NOT NULL,
    [InputTokens] int NOT NULL,
    [OutputTokens] int NOT NULL,
    [CacheReadTokens] int NOT NULL,
    [CacheWriteTokens] int NOT NULL,
    [CostMicroUsd] bigint NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_PhotoSteps] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_PhotoSteps_Mode] CHECK ([Mode] IN (1, 2)),
    CONSTRAINT [CK_PhotoSteps_Outcome] CHECK ([Outcome] BETWEEN 1 AND 4),
    CONSTRAINT [CK_PhotoSteps_SameAnimal] CHECK ([SameAnimal] BETWEEN 0 AND 4),
    CONSTRAINT [FK_PhotoSteps_Photos_PhotoId] FOREIGN KEY ([PhotoId]) REFERENCES [ai].[Photos] ([PhotoId]) ON DELETE CASCADE
);
GO

CREATE INDEX [IX_Listings_AuthorRef] ON [ai].[Listings] ([AuthorRef]);
GO

CREATE INDEX [IX_Listings_Match] ON [ai].[Listings] ([Species], [ListingType], [OccurredOn]) INCLUDE ([Location]) WHERE [Status] = 1;
GO

CREATE INDEX [IX_Listings_PurgeAfter] ON [ai].[Listings] ([PurgeAfter]) WHERE [PurgeAfter] IS NOT NULL;
GO

CREATE INDEX [IX_Photos_Deferred] ON [ai].[Photos] ([DeferredUntil]) WHERE [State] IN (2, 3);
GO

CREATE INDEX [IX_Photos_ListingId_Position] ON [ai].[Photos] ([ListingId], [Position]);
GO

CREATE INDEX [IX_PhotoSteps_CreatedAt] ON [ai].[PhotoSteps] ([CreatedAt]) INCLUDE ([PhotoId]);
GO

CREATE UNIQUE INDEX [UX_PhotoSteps_PhotoId_ChainKey_PromptVersion_ModelId] ON [ai].[PhotoSteps] ([PhotoId], [ChainKey], [PromptVersion], [ModelId]);
GO

CREATE SPATIAL INDEX SIX_Listings_Location ON ai.Listings(Location) USING GEOGRAPHY_AUTO_GRID;
GO

INSERT INTO [ai].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261018195321_InitialAiSchema', N'10.0.12');
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

DROP INDEX [IX_PhotoSteps_CreatedAt] ON [ai].[PhotoSteps];
GO

CREATE TABLE [ai].[AuthorCalls] (
    [Id] bigint NOT NULL IDENTITY,
    [AuthorRef] binary(32) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_AuthorCalls] PRIMARY KEY ([Id])
);
GO

CREATE INDEX [IX_AuthorCalls_AuthorRef_CreatedAt] ON [ai].[AuthorCalls] ([AuthorRef], [CreatedAt]);
GO

INSERT INTO [ai].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261018224826_AddAuthorCalls', N'10.0.12');
GO

COMMIT;
GO

