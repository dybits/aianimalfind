-- Test data for the Main database (schema main). LOCAL DATABASES ONLY.
-- Apply after db/ddl/main.sql:  sqlcmd -I -b -d <main database> -i db/seed/main-seed.sql
-- (-I is required: the tables have filtered indexes, which need QUOTED_IDENTIFIER ON.)
-- The script can be run again: it removes its own rows (fixed ids) and inserts them anew.
--
-- The account ids are the same as in db/seed/auth-seed.sql. Main has no foreign key to the Auth database
-- (database per service); main.Authors is its local copy of the accounts that wrote something.
--
-- Code values (enforced by check constraints, see db/data-dictionary.md):
--   Type 1 Lost, 2 Found · Species 1 Dog, 2 Cat, 3 Bird, 4 Other · Status 1 Active, 2 Closed, 3 Removed
--   Size 1 Small, 2 Medium, 3 Large · Collar 1 Yes, 2 No, 3 Unknown · WhereNow 1 With finder, 2 Shelter, 3 Vet clinic
--
-- Photo rows are metadata only. The image files live in blob storage and are not part of this seed,
-- so the application shows no picture for these rows.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF CAST(SERVERPROPERTY('EngineEdition') AS int) = 5
    THROW 50001, 'Seed data is for local databases only. Do not load it into Azure SQL.', 1;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
DECLARE @today date = CAST(@now AS date);

DECLARE @olivia uniqueidentifier = '5eed0000-0000-4000-8000-000000000001'; -- owner
DECLARE @felix uniqueidentifier = '5eed0000-0000-4000-8000-000000000002'; -- finder
DECLARE @marta uniqueidentifier = '5eed0000-0000-4000-8000-000000000003'; -- owner
DECLARE @mia uniqueidentifier = '5eed0000-0000-4000-8000-000000000004'; -- moderator

DECLARE @lostDog uniqueidentifier = '5eed0000-0000-4000-b000-000000000001';
DECLARE @foundDog uniqueidentifier = '5eed0000-0000-4000-b000-000000000002';
DECLARE @lostCat uniqueidentifier = '5eed0000-0000-4000-b000-000000000003';
DECLARE @foundCatShelter uniqueidentifier = '5eed0000-0000-4000-b000-000000000004';
DECLARE @sightingDog uniqueidentifier = '5eed0000-0000-4000-b000-000000000005';
DECLARE @closedCat uniqueidentifier = '5eed0000-0000-4000-b000-000000000006';
DECLARE @removedAd uniqueidentifier = '5eed0000-0000-4000-b000-000000000007';
DECLARE @foundBird uniqueidentifier = '5eed0000-0000-4000-b000-000000000008';

DECLARE @requestAccepted uniqueidentifier = '5eed0000-0000-4000-c000-000000000001';
DECLARE @requestOpen uniqueidentifier = '5eed0000-0000-4000-c000-000000000002';
DECLARE @requestDeclined uniqueidentifier = '5eed0000-0000-4000-c000-000000000003';

BEGIN TRANSACTION;

-- Clean up a previous run, children first (most foreign keys do not cascade on purpose).
DELETE FROM main.ContactRequests WHERE Id IN (@requestAccepted, @requestOpen, @requestDeclined); -- attached listings and unsent mails cascade
DELETE FROM main.ListingReports WHERE Id LIKE '5eed0000-0000-4000-d000-%';
-- The audit trail is append-only (trigger TR_ModerationActions_AppendOnly). Removing test rows is the one case
-- where an administrator switches the trigger off; it is back on before anything else happens.
DISABLE TRIGGER main.TR_ModerationActions_AppendOnly ON main.ModerationActions;
DELETE FROM main.ModerationActions WHERE Id LIKE '5eed0000-0000-4000-e000-%';
ENABLE TRIGGER main.TR_ModerationActions_AppendOnly ON main.ModerationActions;
DELETE FROM main.Listings WHERE Id LIKE '5eed0000-0000-4000-b000-%'; -- photos cascade
DELETE FROM main.Authors WHERE UserId IN (@olivia, @felix, @marta, @mia);

-- Authors: the local copy of the accounts (id from the token, e-mail for notifications).
INSERT INTO main.Authors (UserId, Email, FirstSeenAt, UpdatedAt, ErasedAt)
VALUES
    (@olivia, N'olivia.owner@example.test', DATEADD(day, -30, @now), DATEADD(day, -30, @now), NULL),
    (@felix,  N'felix.finder@example.test', DATEADD(day, -21, @now), DATEADD(day, -21, @now), NULL),
    (@marta,  N'marta.owner@example.test',  DATEADD(day, -14, @now), DATEADD(day, -14, @now), NULL),
    (@mia,    N'mia.moderator@example.test', DATEADD(day, -40, @now), DATEADD(day, -40, @now), NULL);

-- Listings in Vilnius. Location is the exact point (private); PublicLocation is the approximate point
-- shown to other users (the application snaps it to a grid of about 300 m; here it is rounded by hand).
INSERT INTO main.Listings
    (Id, AuthorId, Type, Species, Status, IsDeleted, DeletedAt, Title, AreaText, Location, PublicLocation, RadiusMetres,
     OccurredOn, Description, Breed, Colour, Size, Collar, ChipNumber, SightingOnly, WhereNow, WhereNowName,
     CloseReason, ClosedAt, RemovalReason, RemovedAt, StatusBeforeRemoval, CreatedAt, UpdatedAt)
VALUES
    -- 1. Active Lost dog: the pair of listing 2 (same species, about 600 m and 1 day apart).
    (@lostDog, @olivia, 1, 1, 1, 0, NULL, N'Lost beagle near the Cathedral Square', N'Vilnius Old Town',
     geography::Point(54.68581, 25.28773, 4326), geography::Point(54.686, 25.288, 4326), 500,
     DATEADD(day, -3, @today), N'Friendly male beagle, answers to Rokas. White tip on the tail, black spot under the left eye. Ran away during a walk.',
     N'Beagle', N'Tricolour: white, brown, black', 2, 1, N'900123456789012', 0, NULL, NULL,
     NULL, NULL, NULL, NULL, NULL, DATEADD(day, -3, @now), DATEADD(day, -3, @now)),
    -- 2. Active Found dog, the animal is with the finder.
    (@foundDog, @felix, 2, 1, 1, 0, NULL, N'Found a beagle-like dog in Uzupis', N'Uzupis, Vilnius',
     geography::Point(54.68052, 25.29514, 4326), geography::Point(54.681, 25.295, 4326), 300,
     DATEADD(day, -2, @today), N'Calm medium dog with a red collar, no tag. Black spot under one eye. Staying with me for now.',
     NULL, N'White and brown with black', 2, 1, NULL, 0, 1, NULL,
     NULL, NULL, NULL, NULL, NULL, DATEADD(day, -2, @now), DATEADD(day, -2, @now)),
    -- 3. Active Lost cat.
    (@lostCat, @marta, 1, 2, 1, 0, NULL, N'Grey indoor cat escaped from a balcony', N'Zirmunai, Vilnius',
     geography::Point(54.71836, 25.30092, 4326), geography::Point(54.718, 25.301, 4326), 800,
     DATEADD(day, -5, @today), N'Shy grey female cat, 3 years old, never been outside. Green eyes, small notch in the right ear.',
     N'British Shorthair', N'Grey', 1, 2, NULL, 0, NULL, NULL,
     NULL, NULL, NULL, NULL, NULL, DATEADD(day, -5, @now), DATEADD(day, -4, @now)),
    -- 4. Active Found cat, handed over to a shelter (the shelter name is public, the finder's address never is).
    (@foundCatShelter, @felix, 2, 2, 1, 0, NULL, N'Grey cat found near the river, now at a shelter', N'Antakalnis, Vilnius',
     geography::Point(54.70104, 25.31187, 4326), geography::Point(54.701, 25.312, 4326), 300,
     DATEADD(day, -4, @today), N'Grey cat, very quiet, was hiding under a parked car. Taken to the shelter the same evening.',
     NULL, N'Grey', 1, 2, NULL, 0, 2, N'Vilnius animal shelter (test name)',
     NULL, NULL, NULL, NULL, NULL, DATEADD(day, -4, @now), DATEADD(day, -4, @now)),
    -- 5. Active sighting: the finder only saw the animal, so there is no "where now".
    (@sightingDog, @felix, 2, 1, 1, 0, NULL, N'Saw a small black dog running alone', N'Vingis Park, Vilnius',
     geography::Point(54.68312, 25.23795, 4326), geography::Point(54.683, 25.238, 4326), 1000,
     DATEADD(day, -1, @today), N'Small black dog without a leash, ran towards the stage. Could not catch it.',
     NULL, N'Black', 1, 3, NULL, 1, NULL, NULL,
     NULL, NULL, NULL, NULL, NULL, DATEADD(day, -1, @now), DATEADD(day, -1, @now)),
    -- 6. Closed Lost cat: the owner closed it as Reunited (CloseReason 1).
    (@closedCat, @olivia, 1, 2, 2, 0, NULL, N'Ginger cat missing from the yard', N'Naujamiestis, Vilnius',
     geography::Point(54.67608, 25.26541, 4326), geography::Point(54.676, 25.265, 4326), 500,
     DATEADD(day, -20, @today), N'Ginger male cat with a white chest. Came home by himself after four days.',
     NULL, N'Ginger and white', 2, 2, NULL, 0, NULL, NULL,
     1, DATEADD(day, -16, @now), NULL, NULL, NULL, DATEADD(day, -20, @now), DATEADD(day, -16, @now)),
    -- 7. Removed by a moderator after a report (Status 3; StatusBeforeRemoval keeps the status to restore).
    (@removedAd, @marta, 1, 4, 3, 0, NULL, N'Lost rabbit, reward', N'Snipiskes, Vilnius',
     geography::Point(54.69921, 25.27634, 4326), geography::Point(54.699, 25.276, 4326), 500,
     DATEADD(day, -8, @today), N'White rabbit lost near the shopping centre. Text me, I pay a reward.',
     NULL, N'White', 1, 3, NULL, 0, NULL, NULL,
     NULL, NULL, N'The description asks for contact outside the platform.', DATEADD(day, -7, @now), 1, DATEADD(day, -8, @now), DATEADD(day, -7, @now)),
    -- 8. Active Found bird at a vet clinic.
    (@foundBird, @marta, 2, 3, 1, 0, NULL, N'Found a green budgie on a windowsill', N'Pilaite, Vilnius',
     geography::Point(54.70847, 25.17512, 4326), geography::Point(54.708, 25.175, 4326), 300,
     DATEADD(day, -6, @today), N'Tame green budgie with a yellow head, sat on my windowsill. Left at the clinic.',
     NULL, N'Green and yellow', 1, 2, NULL, 0, 3, N'Pilaite vet clinic (test name)',
     NULL, NULL, NULL, NULL, NULL, DATEADD(day, -6, @now), DATEADD(day, -6, @now));

-- Photo metadata (position 0 is the cover; up to five photos per listing).
INSERT INTO main.ListingPhotos (Id, ListingId, Position, Width, Height, FullBytes, ThumbBytes, CreatedAt)
VALUES
    ('5eed0000-0000-4000-f000-000000000001', @lostDog, 0, 1600, 1200, 284113, 18240, DATEADD(day, -3, @now)),
    ('5eed0000-0000-4000-f000-000000000002', @lostDog, 1, 1200, 1600, 251870, 17012, DATEADD(day, -3, @now)),
    ('5eed0000-0000-4000-f000-000000000003', @foundDog, 0, 1600, 1200, 301554, 19433, DATEADD(day, -2, @now)),
    ('5eed0000-0000-4000-f000-000000000004', @lostCat, 0, 1280, 960, 198342, 15120, DATEADD(day, -5, @now)),
    ('5eed0000-0000-4000-f000-000000000005', @foundCatShelter, 0, 1600, 1200, 276908, 18877, DATEADD(day, -4, @now)),
    ('5eed0000-0000-4000-f000-000000000006', @foundBird, 0, 1200, 1200, 164220, 14051, DATEADD(day, -6, @now));

-- Reports (Reason 1 Offensive, 2 Spam or scam, 3 Wrong or fake, 4 Other; Resolution 1 Removed, 2 Restored, 3 Dismissed).
INSERT INTO main.ListingReports (Id, ListingId, ReporterId, Reason, Comment, CreatedAt, ResolvedAt, Resolution)
VALUES
    ('5eed0000-0000-4000-d000-000000000001', @removedAd, @felix, 2, N'Asks to text a phone number and offers money.', DATEADD(day, -8, @now), DATEADD(day, -7, @now), 1),
    ('5eed0000-0000-4000-d000-000000000002', @lostCat, @felix, 4, N'I think this cat was already found.', DATEADD(day, -4, @now), DATEADD(day, -3, @now), 3),
    ('5eed0000-0000-4000-d000-000000000003', @sightingDog, @olivia, 3, N'The place does not match the photo.', DATEADD(hour, -5, @now), NULL, NULL);

-- Moderation audit trail (Action 1 Removed, 2 Restored, 3 Reports dismissed). Append-only.
INSERT INTO main.ModerationActions (Id, ListingId, ActorUserId, ActorEmail, Action, Reason, OccurredAt, ActiveLimitApplied, ResultingStatus)
VALUES
    ('5eed0000-0000-4000-e000-000000000001', @removedAd, @mia, N'mia.moderator@example.test', 1, N'The description asks for contact outside the platform.', DATEADD(day, -7, @now), 0, 3),
    ('5eed0000-0000-4000-e000-000000000002', @lostCat, @mia, N'mia.moderator@example.test', 3, N'The listing is genuine; the author confirmed the cat is still missing.', DATEADD(day, -3, @now), 0, NULL);

-- Contact requests (Origin 1 from a listing, 2 from a confirmed match; Status 1 Open, 2 Accepted, 3 Declined,
-- 4 Expired, 5 Cancelled). A request is also the consent record: e-mails are shared only when Status = 2.
INSERT INTO main.ContactRequests
    (Id, Origin, TargetListingId, AuthorId, RequesterId, Status, CancelReason, CreatedAt, RequesterConsentVersion, ExpiresAt, ClosedAt, AcceptedAt)
VALUES
    -- The owner of the lost beagle asked the finder; the finder agreed the next morning.
    (@requestAccepted, 1, @foundDog, @felix, @olivia, 2, NULL, DATEADD(hour, -40, @now), 1, DATEADD(day, 7, DATEADD(hour, -40, @now)), DATEADD(hour, -30, @now), DATEADD(hour, -30, @now)),
    -- The owner of the grey cat asked about the cat at the shelter; still waiting for an answer.
    (@requestOpen, 1, @foundCatShelter, @felix, @marta, 1, NULL, DATEADD(hour, -6, @now), 1, DATEADD(day, 7, DATEADD(hour, -6, @now)), NULL, NULL),
    -- The finder asked the owner of the lost cat; the owner declined (not her cat).
    (@requestDeclined, 1, @lostCat, @marta, @felix, 3, NULL, DATEADD(day, -4, @now), 1, DATEADD(day, 3, @now), DATEADD(day, -3, @now), NULL);

-- The requester's own listings attached to a request (1 to 3 per request).
INSERT INTO main.ContactRequestListings (ContactRequestId, ListingId, Position)
VALUES
    (@requestAccepted, @lostDog, 0),
    (@requestOpen, @lostCat, 0),
    (@requestDeclined, @foundCatShelter, 0);

-- One e-mail still to send: "you have a contact request" for the open request (Kind 1). Ids only, no address.
INSERT INTO main.EmailOutbox (MessageId, Kind, RecipientUserId, CounterpartUserId, ContactRequestId, CreatedAt, Attempts, NextAttemptAt, LockedUntil, FailedAt, LastFailure)
VALUES
    ('5eed0000-0000-4000-a100-000000000001', 1, @felix, @marta, @requestOpen, DATEADD(hour, -6, @now), 0, DATEADD(hour, -6, @now), NULL, NULL, NULL);

COMMIT;

SELECT 'Authors' AS [Table], COUNT(*) AS [Rows] FROM main.Authors
UNION ALL SELECT 'Listings', COUNT(*) FROM main.Listings
UNION ALL SELECT 'ListingPhotos', COUNT(*) FROM main.ListingPhotos
UNION ALL SELECT 'ListingReports', COUNT(*) FROM main.ListingReports
UNION ALL SELECT 'ModerationActions', COUNT(*) FROM main.ModerationActions
UNION ALL SELECT 'ContactRequests', COUNT(*) FROM main.ContactRequests
UNION ALL SELECT 'ContactRequestListings', COUNT(*) FROM main.ContactRequestListings
UNION ALL SELECT 'EmailOutbox', COUNT(*) FROM main.EmailOutbox;
