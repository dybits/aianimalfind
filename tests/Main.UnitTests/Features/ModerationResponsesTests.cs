using System.Text.Json;
using Main.Api.Features.Moderation;
using Main.Application.Abstractions;
using Main.Application.Moderation;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Features;

/// <summary>Staff views after an account erasure (FEAT-010): a missing reporter or actor email maps to null, is left out of the JSON, and never throws.</summary>
public sealed class ModerationResponsesTests
{
    private static readonly JsonSerializerOptions _json = JsonOptions();

    private static JsonSerializerOptions JsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }

    private static StaffListingView View(string? reporterEmail, string? actorEmail)
    {
        var listing = Main.Application.Listings.Details.ListingViews.ForAuthor(ListingBuilder.Created());
        var report = new StaffReportRow(Guid.NewGuid(), ReportReason.Other, null, reporterEmail, ListingBuilder.Now, null, null);
        var audit = new AuditRow(ModerationActionKind.Removed, "Spam", actorEmail, ListingBuilder.Now, ListingStatus.Removed);
        return new StaffListingView(listing, [report], [audit]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S3")]
    [Trait("AC", "FEAT-010/US-2/S4")]
    public void From_NullReporterAndActorEmail_MapsToNull_WithoutAnException()
    {
        var response = StaffListingResponse.From(View(reporterEmail: null, actorEmail: null));

        response.Reports.Single().ReporterEmail.ShouldBeNull();
        response.Audit.Single().ActorEmail.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S3")]
    [Trait("AC", "FEAT-010/US-2/S4")]
    public void Serialize_NullEmails_AreLeftOutOfTheJson_SoWebShowsDeletedUser()
    {
        var json = JsonSerializer.Serialize(StaffListingResponse.From(View(null, null)), _json);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("reports")[0].TryGetProperty("reporterEmail", out _).ShouldBeFalse();
        document.RootElement.GetProperty("audit")[0].TryGetProperty("actorEmail", out _).ShouldBeFalse();
        document.RootElement.GetProperty("audit")[0].GetProperty("reason").GetString().ShouldBe("Spam");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S4")]
    public void Serialize_LiveEmails_AreStillWritten()
    {
        var json = JsonSerializer.Serialize(StaffListingResponse.From(View("reporter@example.com", "mod@example.com")), _json);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("reports")[0].GetProperty("reporterEmail").GetString().ShouldBe("reporter@example.com");
        document.RootElement.GetProperty("audit")[0].GetProperty("actorEmail").GetString().ShouldBe("mod@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S4")]
    public void AuditRow_AndStaffReportRow_AcceptANullEmail_AndStayRedactedInLogs()
    {
        new AuditRow(ModerationActionKind.Restored, "ok", null, ListingBuilder.Now).ToString().ShouldBe("[redacted]");
        new StaffReportRow(Guid.NewGuid(), ReportReason.Other, "c", null, ListingBuilder.Now, null, null).ToString().ShouldBe("[redacted]");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S4")]
    public void ModerationAction_ForALiveActor_StillRequiresAnEmail_ButAnErasedRowMayHaveNone()
    {
        Should.Throw<ArgumentException>(() => ModerationAction.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), " ", ModerationActionKind.Removed, "reason", ListingBuilder.Now));
        ModerationAction.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "mod@example.com", ModerationActionKind.Removed, "reason", ListingBuilder.Now)
            .ActorEmail.ShouldBe("mod@example.com");
    }
}
