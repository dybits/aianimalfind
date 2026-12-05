using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Application.Email;

/// <summary>The request mail of a match confirmation (FEAT-029 T7, ADR-0040): own wording by origin, nothing of the requester, the listing-contact mail unchanged.</summary>
public sealed class MatchRequestMailTests
{
    private const string WebBase = "https://web.example";
    private const string Recipient = "finder.private@example.org";

    private static readonly Guid _request = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid _message = Guid.Parse("55555555-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _expires = new(2026, 12, 12, 10, 0, 0, TimeSpan.FromHours(2));

    private static EmailTemplateRenderer Renderer() => new(Options.Create(new EmailSenderOptions { WebBaseUrl = WebBase }));

    private static EmailMessage Render(ContactRequestOrigin origin, ListingType target, string title = "Found grey cat - Antakalnis", EmailKind kind = EmailKind.ContactRequested) =>
        Renderer().Render(new DueEmail(1, _message, kind, Guid.NewGuid(), null, _request, 0, _expires), Recipient, null, new EmailContext(title, _expires, origin, target));

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void MatchRequest_ForALostTarget_SaysTheyThinkTheyFoundYourPet()
    {
        var message = Render(ContactRequestOrigin.MatchConfirmation, ListingType.Lost, "Lost grey cat - Antakalnis");

        message.Subject.ShouldBe(EmailTemplateRenderer.MatchRequestedSubject);
        message.Subject.ShouldBe("Someone marked your listing as a match");
        message.To.ShouldBe(Recipient);
        message.ReplyTo.ShouldBeNull();
        message.Text.ShouldBe(string.Join(
            "\r\n",
            "Hello,",
            "",
            "Someone marked your listing as a match. Do you want to share your email so you can contact each other?",
            "Your listing: \"Lost grey cat - Antakalnis\"",
            "They think they have found your pet.",
            "No e-mail address or phone number is shared until you accept, and your address stays private if you decline or do nothing.",
            "",
            "You can answer until 2026-12-12 08:00 UTC:",
            $"{WebBase}/my/contact-requests/{_request}",
            "",
            "Opening the link never answers the request for you.",
            "",
            "You receive this message because of a contact request on AIAnimalFind. Please do not reply to it: the sender address is not monitored.") + "\r\n");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void MatchRequest_ForAFoundTarget_SaysTheyThinkThisIsTheirPet()
    {
        var message = Render(ContactRequestOrigin.MatchConfirmation, ListingType.Found);

        message.Text.ShouldContain("They think this is their pet.");
        message.Text.ShouldNotContain("They think they have found your pet.");
        message.Html!.ShouldContain("They think this is their pet.");
        message.Html!.ShouldContain($"href=\"{WebBase}/my/contact-requests/{_request}\"");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void MatchRequest_HtmlEncodesTheTitle_AndStripsControlCharacters()
    {
        var message = Render(ContactRequestOrigin.MatchConfirmation, ListingType.Lost, "<b>x</b> & \"y\"\r\nBcc: evil@example.org");

        message.Html!.ShouldContain("&lt;b&gt;x&lt;/b&gt; &amp; &quot;y&quot;Bcc: evil@example.org");
        message.Html!.ShouldNotContain("<b>x</b>");
        message.Text.ShouldNotContain("\r\nBcc:");
        message.Subject.ShouldNotContain("x");
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-6")]
    public void MatchRequest_CarriesNothingOfTheRequester_NoAddressNameChipScoreOrPhoto()
    {
        var message = Render(ContactRequestOrigin.MatchConfirmation, ListingType.Lost);

        foreach (var body in new[] { message.Text, message.Html!, message.Subject })
        {
            body.ShouldNotContain("requester", Case.Insensitive);
            body.ShouldNotContain("microchip", Case.Insensitive);
            body.ShouldNotContain("score", Case.Insensitive);
            body.ShouldNotContain("%");
            body.ShouldNotContain("<img");
            body.ShouldNotContain(Recipient);
        }

        message.Html!.Split("href=").Length.ShouldBe(2, "exactly one link");
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-7")]
    public void ListingContactRequest_IsUnchanged_ByteForByte()
    {
        var message = Render(ContactRequestOrigin.ListingContact, ListingType.Lost, "Lost grey cat - Antakalnis");

        message.Subject.ShouldBe(EmailTemplateRenderer.RequestedSubject);
        message.Text.ShouldBe(string.Join(
            "\r\n",
            "Hello,",
            "",
            "A signed-in AIAnimalFind user would like to exchange e-mail addresses with you about your listing \"Lost grey cat - Antakalnis\".",
            "No e-mail address or phone number is shared until you accept, and your address stays private if you decline or do nothing.",
            "",
            "You can answer until 2026-12-12 08:00 UTC:",
            $"{WebBase}/my/contact-requests/{_request}",
            "",
            "Opening the link never answers the request for you.",
            "",
            "You receive this message because of a contact request on AIAnimalFind. Please do not reply to it: the sender address is not monitored.") + "\r\n");
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-7")]
    public void AContextWithoutAnOrigin_IsTheListingContactWording()
    {
        var message = Renderer().Render(new DueEmail(1, _message, EmailKind.ContactRequested, Guid.NewGuid(), null, _request, 0, _expires), Recipient, null, new EmailContext("T", _expires));

        message.Subject.ShouldBe(EmailTemplateRenderer.RequestedSubject);
    }

    [Theory]
    [InlineData(EmailKind.ContactNotAccepted, EmailTemplateRenderer.NotAcceptedSubject)]
    [InlineData(EmailKind.ContactNotAcceptedNeutral, EmailTemplateRenderer.NotAcceptedSubject)]
    [Trait("AC", "FEAT-029/BR-7")]
    public void NotAcceptedMails_AreOriginAgnostic(EmailKind kind, string subject)
    {
        var listing = Renderer().Render(new DueEmail(1, _message, kind, Guid.NewGuid(), null, _request, 0, _expires), Recipient, null, new EmailContext("T", _expires, ContactRequestOrigin.ListingContact, ListingType.Lost));
        var match = Renderer().Render(new DueEmail(1, _message, kind, Guid.NewGuid(), null, _request, 0, _expires), Recipient, null, new EmailContext("T", _expires, ContactRequestOrigin.MatchConfirmation, ListingType.Lost));

        match.Subject.ShouldBe(subject);
        match.Text.ShouldBe(listing.Text);
        match.Html.ShouldBe(listing.Html);
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-7")]
    public void AcceptedMail_IsOriginAgnostic()
    {
        var row = new DueEmail(1, _message, EmailKind.ContactAccepted, Guid.NewGuid(), Guid.NewGuid(), _request, 0, _expires);

        var listing = Renderer().Render(row, Recipient, "other@example.org", new EmailContext("T", _expires, ContactRequestOrigin.ListingContact, ListingType.Lost));
        var match = Renderer().Render(row, Recipient, "other@example.org", new EmailContext("T", _expires, ContactRequestOrigin.MatchConfirmation, ListingType.Found));

        match.Subject.ShouldBe(EmailTemplateRenderer.AcceptedSubject);
        match.Text.ShouldBe(listing.Text);
        match.ReplyTo.ShouldBe("other@example.org");
    }

    [Fact]
    public void SubjectOf_OnlyTheRequestedKindBranchesOnTheOrigin()
    {
        EmailTemplateRenderer.SubjectOf(EmailKind.ContactRequested, ContactRequestOrigin.MatchConfirmation).ShouldBe(EmailTemplateRenderer.MatchRequestedSubject);
        EmailTemplateRenderer.SubjectOf(EmailKind.ContactAccepted, ContactRequestOrigin.MatchConfirmation).ShouldBe(EmailTemplateRenderer.AcceptedSubject);
        EmailTemplateRenderer.SubjectOf(EmailKind.ContactRequested).ShouldBe(EmailTemplateRenderer.RequestedSubject);
    }
}
