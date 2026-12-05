using System.Text.Json.Nodes;
using Main.Api.Features.ContactRequests;
using Main.Api.Features.Listings;
using Main.Api.Features.Matches;
using Main.Api.Features.Moderation;
using Main.Api.Features.MyAccount;
using Main.Api.Features.Reports;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Main.Api.Hosting.OpenApi;

/// <summary>
/// Adds a named request example to the operations with a JSON body, so Scalar shows what to send. The examples contain no real data:
/// ids are made up and the texts are generic (the multipart create and edit requests have their own example in
/// <see cref="MultipartRequestOperationTransformer"/>).
/// </summary>
internal sealed class JsonRequestExamplesOperationTransformer : IOpenApiOperationTransformer
{
    private const string AttachedListingId = "8d1e5b3a-2c7f-4a90-b6d4-0e9f1a3c5b72";
    private const string TargetListingId = "5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10";

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        switch (operation.OperationId)
        {
            case ManageListingEndpoints.CloseName:
                AddExample(operation, "Reunited", "The pet is home again", new JsonObject { ["reason"] = "Reunited" });
                break;

            case ReportListingEndpoint.Name:
                AddExample(operation, "OffensiveContent", "The photo is not a pet", new JsonObject
                {
                    ["reason"] = "OffensiveContent",
                    ["comment"] = "The photo is not a pet.",
                });
                break;

            case ContactRequestsEndpoints.CreateName:
                AddExample(operation, "AskToContact", "Ask the author of a listing to share contact details, with one own listing attached", new JsonObject
                {
                    ["listingId"] = TargetListingId,
                    ["attachedListingIds"] = new JsonArray(AttachedListingId),
                    ["consent"] = true,
                    ["consentVersion"] = 1,
                });
                break;

            case MatchesEndpoints.ConfirmName:
                AddExample(operation, "ConfirmMatch", "Confirm a match and ask the other author to share e-mail addresses", new JsonObject
                {
                    ["consent"] = true,
                    ["consentVersion"] = 1,
                });
                break;

            case EmailPreferencesEndpoints.SetName:
                AddExample(operation, "SwitchOff", "Stop the e-mails about very likely AI matches", new JsonObject { ["aiMatchEmails"] = false });
                AddExample(operation, "SwitchOn", "Get the e-mails about very likely AI matches again", new JsonObject { ["aiMatchEmails"] = true });
                break;

            case ModerationEndpoints.RemoveName:
                AddExample(operation, "Remove", "Remove a listing from the public view", new JsonObject { ["reason"] = "Not a real pet listing" });
                break;

            case ModerationEndpoints.RestoreName:
                AddExample(operation, "Restore", "Restore a removed listing", new JsonObject { ["reason"] = "Reviewed, content is fine" });
                break;

            case ModerationEndpoints.DismissName:
                AddExample(operation, "Dismiss", "Dismiss the open reports of a listing", new JsonObject { ["reason"] = "Reports checked, nothing wrong" });
                break;
        }

        return Task.CompletedTask;
    }

    private static void AddExample(OpenApiOperation operation, string name, string summary, JsonObject value)
    {
        if (operation.RequestBody?.Content is null
            || !operation.RequestBody.Content.TryGetValue(SuccessExamplesOperationTransformer.JsonMediaType, out var mediaType))
        {
            return;
        }

        mediaType.Examples ??= new Dictionary<string, IOpenApiExample>();
        mediaType.Examples[name] = new OpenApiExample { Summary = summary, Value = value };
    }
}
