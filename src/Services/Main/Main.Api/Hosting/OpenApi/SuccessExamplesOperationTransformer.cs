using System.Text.Json.Nodes;
using Main.Api.Features.ContactRequests;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
using Main.Api.Features.Moderation;
using Main.Api.Features.MyAccount;
using Main.Api.Features.MyListings;
using Main.Api.Features.Reports;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// Adds named success-response examples to the operations, so Scalar shows a realistic response. The examples contain no real data:
/// ids are made up, the location is a point in the sea of a made-up square, the texts are generic. The public example shows what a
/// visitor gets (no author-only member at all); the author example shows the extra members.
/// </summary>
internal sealed class SuccessExamplesOperationTransformer : IOpenApiOperationTransformer
{
    internal const string JsonMediaType = "application/json";
    internal const string PublicExampleName = "PublicView";
    internal const string AuthorExampleName = "AuthorView";
    internal const string ListExampleName = "Page";
    internal const string ClosedExampleName = "ClosedView";
    internal const string StaffExampleName = "StaffView";
    internal const string ReportedExampleName = "Reported";
    internal const string RestoredAsClosedExampleName = "RestoredAsClosed";
    internal const string ChipMatchExampleName = "ChipMatch";

    private const string ListingId = "5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10";
    private const string PhotoId = "a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        switch (operation.OperationId)
        {
            case CreateListingEndpoint.Name:
                AddExamples(
                    operation,
                    "201",
                    (AuthorExampleName, "The listing as its author sees it; chipMatchFound is false (no chip, a short chip or no match)", WithChipMatch(AuthorListing(), found: false)),
                    (ChipMatchExampleName, "The chip number matches a live listing of the opposite type: the client shows the possible-match page", WithChipMatch(AuthorListing(), found: true)));
                break;

            case EditListingEndpoint.Name:
                AddExamples(
                    operation,
                    "200",
                    (AuthorExampleName, "The listing as its author sees it, with the new version; chipMatchFound is false when the chip did not change", WithChipMatch(AuthorListing(), found: false)),
                    (ChipMatchExampleName, "The edit set a chip number that matches a live listing of the opposite type", WithChipMatch(AuthorListing(), found: true)));
                break;

            case ManageListingEndpoints.CloseName:
                AddExamples(operation, "200", (ClosedExampleName, "The listing as its author sees it after closing", ClosedListing()));
                break;

            case ManageListingEndpoints.ReopenName:
                AddExamples(operation, "200", (AuthorExampleName, "The listing as its author sees it after reopening", AuthorListing()));
                break;

            case GetListingEndpoint.Name:
                AddExamples(
                    operation,
                    "200",
                    (PublicExampleName, "What a visitor or another user gets", PublicListing()),
                    (AuthorExampleName, "What the author gets", AuthorListing()),
                    (StaffExampleName, "What a Moderator or Admin (confirmed by Auth) gets", StaffListing()));
                break;

            case MatchesEndpoints.ChipMatchesName:
                AddExamples(operation, "200", (ChipMatchExampleName, "One chip match: the other listing carries the same microchip number", ChipMatches()));
                break;

            case MatchesEndpoints.MatchesName:
                AddExamples(
                    operation,
                    "200",
                    (ChipMatchExampleName, "A chip match is live, so the AI photo analysis has not started", Author(ListingMatches("NotStartedChipMatch"))),
                    ("Analysed", "The AI analysis finished and found nothing yet", Author(ListingMatches("Analysed", withChip: false))),
                    ("NoPhoto", "The listing has no photo, so no AI suggestions are made until the author adds one", Author(ListingMatches("NoPhoto", withChip: false))),
                    ("AiSuggestions", "The AI analysis found a look-alike nearby; weaker suggestions are hidden (tier 0 shows 30 % and more)", Author(AiSuggestions(hidden: 3, next: 1))),
                    ("RevealedTier", "tier=1 adds the 20 to 29 % group; tier 2 holds nothing, so the next tier is 3", Author(RevealedTier())),
                    ("ContactStates", "Every card of the author's list carries a contact state: Available (the confirm control), Waiting with the confirmation date, CoolDown, Exchanged or Received", Author(ContactStates())),
                    ("DismissedItems", "The author removed one counterpart: it is listed in dismissedItems (no contact state) so it can be put back; the other numbers do not count it", Author(AiSuggestions(), dismissed: true))); ;
                break;

            case MatchesEndpoints.ConfirmName:
                AddExamples(operation, "201", ("Sent", "The request was sent; the other author has 7 days to answer", new JsonObject
                {
                    ["status"] = "Sent",
                    ["requestId"] = ContactRequestId,
                    ["confirmedAt"] = "2026-10-28T10:00:00+00:00",
                    ["expiresAt"] = "2026-11-04T10:00:00+00:00",
                }));
                AddExamples(operation, "200", ("AlreadyConfirmed", "This pair was confirmed before and its request is still open or was accepted: nothing was sent", new JsonObject
                {
                    ["status"] = "AlreadyConfirmed",
                    ["requestId"] = ContactRequestId,
                    ["confirmedAt"] = "2026-10-27T18:30:00+00:00",
                }));
                break;

            case ModerationEndpoints.StaffMatchesName:
                AddExamples(operation, "200", ("StaffMatches", "The matches of a listing as staff see them: every suggestion from 5 %, best first, no tiers (no dismissal filter)", StaffSuggestions()));
                break;

            case ReportListingEndpoint.Name:
                AddExamples(operation, "201", (ReportedExampleName, "The report was filed", new JsonObject { ["reported"] = true }));
                break;

            case ModerationEndpoints.QueueName:
                AddExamples(operation, "200", (ListExampleName, "One page of reported listings, most reported first", QueuePage()));
                break;

            case ModerationEndpoints.MatchFeedbackName:
                AddExamples(operation, "200", ("MatchFeedbackWeekly", "The last 12 ISO weeks, newest first; the current week is partial", MatchFeedbackWeekly()));
                break;

            case ModerationEndpoints.RestoreName:
                AddExamples(
                    operation,
                    "200",
                    (StaffExampleName, "The listing, its reports and the audit trail as staff see them", StaffResponse()),
                    (RestoredAsClosedExampleName, "A restore that ended Closed because the author already has 20 Active listings", RestoredAsClosedResponse()));
                break;

            case ModerationEndpoints.StaffListingName:
            case ModerationEndpoints.RemoveName:
            case ModerationEndpoints.DismissName:
                AddExamples(operation, "200", (StaffExampleName, "The listing, its reports and the audit trail as staff see them", StaffResponse()));
                break;

            case SearchListingsEndpoint.Name:
                AddExamples(operation, "200", (ListExampleName, "One page of public listings, searched from a point", SearchPage()));
                break;

            case MyListingsEndpoints.Name:
                AddExamples(operation, "200", (ListExampleName, "One page of the caller's listings", ListPage()));
                break;

            case ContactRequestsEndpoints.EligibilityName:
                AddExamples(
                    operation,
                    "200",
                    ("Available", "The caller may ask; these are their own Active listings to attach", ContactEligibilityAvailable()),
                    ("CoolDown", "An earlier request ended without acceptance less than 24 hours ago", new JsonObject
                    {
                        ["state"] = "CoolDown",
                        ["availableAgainAt"] = "2026-10-29T14:30:00Z",
                        ["eligibleListings"] = new JsonArray(),
                    }));
                break;

            case ContactRequestsEndpoints.CreateName:
                AddExamples(operation, "201", ("Created", "The request was sent; the author has 7 days to answer", new JsonObject
                {
                    ["id"] = ContactRequestId,
                    ["status"] = "Open",
                    ["createdAt"] = "2026-10-28T10:00:00+00:00",
                    ["expiresAt"] = "2026-11-04T10:00:00+00:00",
                }));
                break;

            case ContactRequestsEndpoints.ListName:
                AddExamples(operation, "200", (ListExampleName, "One page of received requests, open ones first, then newest first", ContactListPage()));
                break;

            case ContactRequestsEndpoints.SummaryName:
                AddExamples(operation, "200", ("Summary", "Two requests wait for the caller's answer", new JsonObject { ["receivedOpen"] = 2 }));
                break;

            case ContactRequestsEndpoints.DetailName:
                AddExamples(
                    operation,
                    "200",
                    ("AuthorView", "What the author sees: the requester's attached listings as cards", ContactDetailAuthor()),
                    ("RequesterView", "What the requester sees: the status in their own words, no closing time, no attached listings", new JsonObject
                    {
                        ["id"] = ContactRequestId,
                        ["box"] = "sent",
                        ["status"] = "NotAccepted",
                        ["createdAt"] = "2026-10-28T10:00:00+00:00",
                        ["expiresAt"] = "2026-11-04T10:00:00+00:00",
                        ["target"] = ContactCard(),
                    }));
                break;

            case ContactRequestsEndpoints.WithdrawName:
                AddExamples(
                    operation,
                    "200",
                    ("Withdrawn", "The request was open and is withdrawn now", new JsonObject { ["status"] = "Withdrawn", ["changed"] = true }),
                    ("AlreadyEnded", "The request had ended already: nothing changed, the current status is returned", new JsonObject { ["status"] = "NotAccepted", ["changed"] = false }));
                break;

            case ContactRequestsEndpoints.AcceptName:
                AddExamples(
                    operation,
                    "200",
                    ("Accepted", "The request was open and is accepted now; both e-mails are on their way", new JsonObject { ["status"] = "Accepted", ["changed"] = true, ["emailDelivery"] = "Pending" }),
                    ("AlreadyAccepted", "Answered already (also by a second tab): nothing changed, nothing is sent again", new JsonObject { ["status"] = "Accepted", ["changed"] = false, ["emailDelivery"] = "Sent" }),
                    ("NoLongerPossible", "The listing is no longer Active: the request was cancelled instead of accepted", new JsonObject { ["status"] = "Cancelled", ["changed"] = false }));
                break;

            case EmailPreferencesEndpoints.GetName:
                AddExamples(
                    operation,
                    "200",
                    ("Default", "AI-match e-mails are on (the default); the chip-match e-mail is always on", new JsonObject { ["aiMatchEmails"] = true, ["chipMatchEmailsAlwaysOn"] = true }),
                    ("SwitchedOff", "The user switched the AI-match e-mails off", new JsonObject { ["aiMatchEmails"] = false, ["chipMatchEmailsAlwaysOn"] = true }));
                break;

            case EmailPreferencesEndpoints.SetName:
                AddExamples(operation, "200", ("SwitchedOff", "The stored choice after the update (the same answer for a repeated request)", new JsonObject { ["aiMatchEmails"] = false, ["chipMatchEmailsAlwaysOn"] = true }));
                break;

            case ContactRequestsEndpoints.DeclineName:
                AddExamples(
                    operation,
                    "200",
                    ("Declined", "The request was open and is declined now", new JsonObject { ["status"] = "Declined", ["changed"] = true }),
                    ("AlreadyEnded", "The request had ended already: nothing changed, the current status is returned", new JsonObject { ["status"] = "Expired", ["changed"] = false }));
                break;
        }

        return Task.CompletedTask;
    }

    private static void AddExamples(OpenApiOperation operation, string status, params (string Name, string Summary, JsonObject Value)[] examples)
    {
        if (operation.Responses is null
            || !operation.Responses.TryGetValue(status, out var response)
            || response.Content is null
            || !response.Content.TryGetValue(JsonMediaType, out var mediaType))
        {
            return;
        }

        mediaType.Examples ??= new Dictionary<string, IOpenApiExample>();
        foreach (var (name, summary, value) in examples)
        {
            mediaType.Examples[name] = new OpenApiExample { Summary = summary, Value = value };
        }
    }

    private const string ContactRequestId = "c7b2a5d0-1e4f-4b8a-9d3c-6f0e8a2b4c19";
    private const string OwnListingId = "8d1e5b3a-2c7f-4a90-b6d4-0e9f1a3c5b72";

    private static JsonObject ContactCard() => new()
    {
        ["id"] = ListingId,
        ["title"] = "Found cat - Antakalnis",
        ["type"] = "Found",
        ["species"] = "Cat",
        ["areaText"] = "Vilnius, Antakalnis",
        ["occurredOn"] = "2026-10-14",
        ["sightingOnly"] = false,
        ["thumbnailPhotoId"] = PhotoId,
        ["available"] = true,
    };

    private static JsonObject ContactEligibilityAvailable() => new()
    {
        ["state"] = "Available",
        ["dailyLimit"] = 10,
        ["eligibleListings"] = new JsonArray(new JsonObject
        {
            ["id"] = OwnListingId,
            ["title"] = "Lost cat - Zirmunai",
            ["type"] = "Lost",
            ["species"] = "Cat",
            ["areaText"] = "Vilnius, Zirmunai",
            ["occurredOn"] = "2026-10-12",
            ["sightingOnly"] = false,
            ["available"] = true,
        }),
    };

    private static JsonObject ContactListPage() => new()
    {
        ["items"] = new JsonArray(new JsonObject
        {
            ["id"] = ContactRequestId,
            ["box"] = "received",
            ["status"] = "Open",
            ["createdAt"] = "2026-10-28T10:00:00+00:00",
            ["expiresAt"] = "2026-11-04T10:00:00+00:00",
            ["target"] = ContactCard(),
            ["attachedCount"] = 2,
        }),
        ["page"] = 1,
        ["pageSize"] = 20,
        ["total"] = 1,
    };

    private static JsonObject ContactDetailAuthor() => new()
    {
        ["id"] = ContactRequestId,
        ["box"] = "received",
        ["status"] = "Open",
        ["createdAt"] = "2026-10-28T10:00:00+00:00",
        ["expiresAt"] = "2026-11-04T10:00:00+00:00",
        ["target"] = ContactCard(),
        ["attached"] = new JsonArray(
            new JsonObject
            {
                ["id"] = OwnListingId,
                ["title"] = "Lost cat - Zirmunai",
                ["type"] = "Lost",
                ["species"] = "Cat",
                ["areaText"] = "Vilnius, Zirmunai",
                ["occurredOn"] = "2026-10-12",
                ["sightingOnly"] = false,
                ["available"] = true,
            },
            new JsonObject { ["id"] = "0b6f3d8e-9a41-4c27-8e55-7d2a1c4f9b03", ["available"] = false }),
    };

    private static JsonObject PublicListing() => new()
    {
        ["id"] = ListingId,
        ["title"] = "Found cat - Antakalnis",
        ["type"] = "Found",
        ["species"] = "Cat",
        ["status"] = "Active",
        ["areaText"] = "Vilnius, Antakalnis",
        ["approximateLocation"] = new JsonObject { ["latitude"] = 54.7233, ["longitude"] = 25.3327, ["radiusMetres"] = 500 },
        ["occurredOn"] = "2026-10-14",
        ["description"] = "Friendly grey cat with a white paw, very calm.",
        ["breed"] = "Domestic shorthair",
        ["colour"] = "Grey with white paws",
        ["size"] = "Small",
        ["collar"] = "Unknown",
        ["hasChip"] = true,
        ["sightingOnly"] = false,
        ["whereNow"] = new JsonObject { ["kind"] = "Shelter", ["name"] = "Vilnius city shelter" },
        ["photos"] = new JsonArray(new JsonObject { ["id"] = PhotoId, ["position"] = 0 }),
        ["createdAt"] = "2026-10-14T12:00:00+00:00",
        ["updatedAt"] = "2026-10-14T12:00:00+00:00",
        ["viewer"] = new JsonObject { ["isAuthor"] = false, ["isStaff"] = false },
    };

    private static JsonObject AuthorListing()
    {
        var listing = PublicListing();
        listing["viewer"] = new JsonObject { ["isAuthor"] = true, ["isStaff"] = false };
        listing["exactLocation"] = new JsonObject { ["latitude"] = 54.723412, ["longitude"] = 25.332187, ["radiusMetres"] = 500 };
        listing["chipNumber"] = "<microchip number>";
        listing["version"] = "AAAAAAAAB9E=";
        return listing;
    }

    private static JsonObject ChipCard() => new()
    {
        ["listingId"] = "c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37",
        ["kind"] = "Chip",
        ["title"] = "Found cat - Antakalnis",
        ["type"] = "Found",
        ["species"] = "Cat",
        ["occurredOn"] = "2026-10-14",
        ["areaText"] = "Vilnius, Antakalnis",
        ["thumbnailPhotoId"] = PhotoId,
        ["scorePercent"] = 100,
        ["distanceBand"] = "Under1Km",
        ["daysApart"] = 2,
        ["reasons"] = new JsonArray("SameMicrochip"),
    };

    private static JsonObject ChipMatches() => new() { ["items"] = new JsonArray(ChipCard()), ["moreCount"] = 0 };

    /// <summary>The author's answer always carries dismissedItems (empty, or with one removed counterpart); the staff view does not.</summary>
    private static JsonObject Author(JsonObject response, bool dismissed = false)
    {
        var card = VectorCard(98, 1, "From5To20Km", "SameSpecies", "SimilarAppearance", "CloseInTime");
        card["listingId"] = "e1000000-0000-4000-8000-000000000003";
        card["title"] = "Lost dog - Vilnius";
        response["dismissedItems"] = dismissed ? new JsonArray(card) : new JsonArray();
        return response;
    }

    private static JsonObject ListingMatches(string state, bool withChip = true) => new()
    {
        ["analysisState"] = state,
        ["chipItems"] = withChip ? new JsonArray(ChipCard()) : new JsonArray(),
        ["moreChipMatches"] = 0,
        ["items"] = new JsonArray(),
        ["shownTier"] = 0,
        ["hiddenCount"] = 0,
    };

    private static JsonObject WithContact(JsonObject card, string state, string? confirmedAt = null, string? availableAgainAt = null, string? receivedRequestId = null)
    {
        var contact = new JsonObject { ["state"] = state };
        if (confirmedAt is not null)
        {
            contact["confirmedAt"] = confirmedAt;
        }

        if (availableAgainAt is not null)
        {
            contact["availableAgainAt"] = availableAgainAt;
        }

        if (receivedRequestId is not null)
        {
            contact["receivedRequestId"] = receivedRequestId;
        }

        card["contact"] = contact;
        return card;
    }

    private static JsonObject ContactStates()
    {
        var response = ListingMatches("Analysed");
        response["chipItems"] = new JsonArray(WithContact(ChipCard(), "Waiting", confirmedAt: "2026-10-27T18:30:00+00:00"));
        response["items"] = new JsonArray(
            WithContact(VectorCard(82, 3, "From1To5Km", "SameSpecies", "SimilarAppearance"), "Available"),
            WithContact(VectorCard(64, 5, "From5To20Km", "SameSpecies"), "CoolDown", confirmedAt: "2026-10-26T09:00:00+00:00", availableAgainAt: "2026-10-29T14:30:00Z"),
            WithContact(VectorCard(41, 9, "Over20Km", "SameSpecies"), "Exchanged", confirmedAt: "2026-10-20T09:00:00+00:00"),
            WithContact(VectorCard(33, 12, "Over20Km", "SameSpecies"), "Received", receivedRequestId: ContactRequestId));
        return response;
    }

    private static JsonObject VectorCard(int scorePercent, int daysApart, string band, params string[] reasons)
    {
        var card = ChipCard();
        card["kind"] = "Vector";
        card["scorePercent"] = scorePercent;
        card["daysApart"] = daysApart;
        card["distanceBand"] = band;
        card["reasons"] = new JsonArray([.. reasons.Select(reason => (JsonNode?)JsonValue.Create(reason))]);
        return card;
    }

    private static JsonObject AiSuggestions(int hidden = 0, int? next = null)
    {
        var response = ListingMatches("Analysed", withChip: false);
        response["items"] = new JsonArray(VectorCard(82, 3, "From1To5Km", "SameSpecies", "SimilarAppearance", "Nearby", "CloseInTime"));
        response["hiddenCount"] = hidden;
        if (next is not null)
        {
            response["nextTier"] = next;
        }

        return response;
    }

    private static JsonObject RevealedTier()
    {
        var response = ListingMatches("Analysed", withChip: false);
        response["items"] = new JsonArray(
            VectorCard(82, 3, "From1To5Km", "SameSpecies", "SimilarAppearance", "Nearby", "CloseInTime"),
            VectorCard(24, 20, "Over20Km", "SameSpecies"));
        response["shownTier"] = 1;
        response["hiddenCount"] = 1;
        response["nextTier"] = 3;
        return response;
    }

    private static JsonObject StaffSuggestions()
    {
        var response = ListingMatches("Analysed", withChip: false);
        response["items"] = new JsonArray(
            VectorCard(82, 3, "From1To5Km", "SameSpecies", "SimilarAppearance", "Nearby", "CloseInTime"),
            VectorCard(24, 20, "Over20Km", "SameSpecies"),
            VectorCard(12, 2, "Under1Km", "SameSpecies", "Nearby", "CloseInTime", "DifferentColour"),
            VectorCard(7, 90, "Over20Km", "SameSpecies"));
        response["shownTier"] = 3;
        return response;
    }

    private static JsonObject WithChipMatch(JsonObject listing, bool found)
    {
        listing["chipMatchFound"] = found;
        return listing;
    }

    private static JsonObject StaffListing()
    {
        var listing = PublicListing();
        listing["viewer"] = new JsonObject { ["isAuthor"] = false, ["isStaff"] = true };
        listing["exactLocation"] = new JsonObject { ["latitude"] = 54.723412, ["longitude"] = 25.332187, ["radiusMetres"] = 500 };
        listing["chipNumber"] = "<microchip number>";
        listing["authorEmail"] = "author@example.com";
        return listing;
    }

    private static JsonObject StaffResponse() => new()
    {
        ["listing"] = StaffListing(),
        ["reports"] = new JsonArray(new JsonObject
        {
            ["id"] = "7c1d0e52-9b3a-4e68-a0f4-6d2b8c5e1a93",
            ["reason"] = "OffensiveContent",
            ["comment"] = "The photo is not a pet.",
            ["reporterEmail"] = "reporter@example.com",
            ["createdAt"] = "2026-10-15T08:00:00+00:00",
        }),
        ["totalReports"] = 1,
        ["audit"] = new JsonArray(),
        ["totalAudit"] = 0,
    };

    private static JsonObject RestoredAsClosedResponse()
    {
        var response = StaffResponse();
        response["actionNotice"] = "restored-as-closed-active-limit";
        response["audit"] = new JsonArray(new JsonObject
        {
            ["action"] = "Restored",
            ["reason"] = "Reviewed, content is fine",
            ["actorEmail"] = "moderator@example.com",
            ["occurredAt"] = "2026-10-16T09:30:00+00:00",
            ["resultingStatus"] = "Closed",
            ["activeLimitApplied"] = true,
        });
        response["totalAudit"] = 1;
        return response;
    }

    private static JsonObject MatchFeedbackWeekly()
    {
        var weeks = new JsonArray();
        var monday = new DateOnly(2026, 12, 7);
        for (var index = 0; index < 12; index++)
        {
            var start = monday.AddDays(-7 * index);
            weeks.Add(new JsonObject
            {
                ["week"] = $"2026-W{50 - index:00}",
                ["weekStart"] = start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["confirmed"] = index switch { 0 => 2, 1 => 5, _ => 0 },
                ["rejected"] = index switch { 0 => 1, 1 => 3, _ => 0 },
                ["partial"] = index == 0,
            });
        }

        return new JsonObject { ["weeks"] = weeks, ["generatedAt"] = "2026-12-08T09:30:00+00:00" };
    }

    private static JsonObject QueuePage() => new()
    {
        ["items"] = new JsonArray(new JsonObject
        {
            ["listingId"] = ListingId,
            ["title"] = "Found cat - Antakalnis",
            ["type"] = "Found",
            ["species"] = "Cat",
            ["status"] = "Active",
            ["openReportCount"] = 3,
            ["oldestOpenReportAt"] = "2026-10-15T08:00:00+00:00",
            ["reasons"] = new JsonArray(
                new JsonObject { ["reason"] = "OffensiveContent", ["count"] = 2 },
                new JsonObject { ["reason"] = "Other", ["count"] = 1 }),
        }),
        ["page"] = 1,
        ["pageSize"] = 20,
        ["total"] = 1,
    };

    private static JsonObject ClosedListing()
    {
        var listing = AuthorListing();
        listing["status"] = "Closed";
        listing["closeReason"] = "Reunited";
        listing["closedAt"] = "2026-10-15T09:30:00+00:00";
        return listing;
    }


    private static JsonObject SearchPage() => new()
    {
        ["items"] = new JsonArray(new JsonObject
        {
            ["id"] = ListingId,
            ["title"] = "Found cat - Antakalnis",
            ["type"] = "Found",
            ["species"] = "Cat",
            ["areaText"] = "Vilnius, Antakalnis",
            ["occurredOn"] = "2026-10-14",
            ["sightingOnly"] = false,
            ["thumbnailPhotoId"] = PhotoId,
            ["approxDistanceKm"] = 2.1,
            ["createdAt"] = "2026-10-14T12:00:00+00:00",
        }),
        ["page"] = 1,
        ["pageSize"] = 20,
        ["total"] = 1,
    };

    private static JsonObject ListPage() => new()
    {
        ["items"] = new JsonArray(new JsonObject
        {
            ["id"] = ListingId,
            ["title"] = "Found cat - Antakalnis",
            ["type"] = "Found",
            ["species"] = "Cat",
            ["status"] = "Active",
            ["areaText"] = "Vilnius, Antakalnis",
            ["occurredOn"] = "2026-10-14",
            ["thumbnailPhotoId"] = PhotoId,
            ["createdAt"] = "2026-10-14T12:00:00+00:00",
            ["sightingOnly"] = false,
            ["whereNowKind"] = "Shelter",
        }),
        ["page"] = 1,
        ["pageSize"] = 20,
        ["total"] = 1,
    };
}
