using System.Text.RegularExpressions;
using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Domain.Email;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Application.Email;

/// <summary>The e-mail templates (FEAT-011 T8): constant subjects, encoded titles, only configured links, no requester data, Reply-To rules.</summary>
public sealed partial class EmailTemplateRendererTests
{
    private const string WebBase = "https://web.example";
    private const string Recipient = "author.private@example.org";
    private const string Counterpart = "requester.private@example.org";

    private static readonly Guid _request = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid _message = Guid.Parse("55555555-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _expires = new(2026, 11, 4, 10, 0, 0, TimeSpan.FromHours(2));

    private static EmailTemplateRenderer Renderer(string baseUrl = WebBase) =>
        new(Options.Create(new EmailSenderOptions { WebBaseUrl = baseUrl }));

    private static DueEmail Row(EmailKind kind, Guid? request = null, Guid? counterpart = null) =>
        new(1, _message, kind, Guid.NewGuid(), counterpart, request, 0, _expires);

    private static EmailContext Context(string title = "Lost grey cat near the park") => new(title, _expires);

    private static EmailMessage Render(EmailKind kind, EmailContext? context = null, bool counterpart = false, string baseUrl = WebBase) =>
        Renderer(baseUrl).Render(
            Row(kind, kind == EmailKind.ContactNotAcceptedNeutral ? null : _request, kind == EmailKind.ContactAccepted ? Guid.NewGuid() : null),
            Recipient,
            counterpart ? Counterpart : null,
            context);

    [GeneratedRegex(@"https?://[^\s""<>]+")]
    private static partial Regex Url();

    [Theory]
    [InlineData(EmailKind.ContactRequested, EmailTemplateRenderer.RequestedSubject)]
    [InlineData(EmailKind.ContactAccepted, EmailTemplateRenderer.AcceptedSubject)]
    [InlineData(EmailKind.ContactNotAccepted, EmailTemplateRenderer.NotAcceptedSubject)]
    [InlineData(EmailKind.ContactNotAcceptedNeutral, EmailTemplateRenderer.NotAcceptedSubject)]
    [Trait("AC", "FEAT-011/BR-13")]
    public void Subject_IsAConstantPerKind_AndNeverContainsUserText(EmailKind kind, string expected)
    {
        var message = Render(kind, Context("A very special title"), counterpart: kind == EmailKind.ContactAccepted);

        message.Subject.ShouldBe(expected);
        EmailTemplateRenderer.SubjectOf(kind).ShouldBe(expected);
        message.Subject.ShouldNotContain("special");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-7")]
    public void ContactRequested_NamesTheListingAndTheDeadline_ButNothingOfTheRequester()
    {
        var message = Render(EmailKind.ContactRequested, Context(), counterpart: true);

        message.To.ShouldBe(Recipient);
        message.ReplyTo.ShouldBeNull();
        message.Text.ShouldContain("Lost grey cat near the park");
        message.Text.ShouldContain("2026-11-04 08:00 UTC");
        message.Text.ShouldContain($"{WebBase}/my/contact-requests/{_request}");
        message.Html!.ShouldContain("Lost grey cat near the park");
        message.Text.ShouldContain("No e-mail address or phone number is shared until you accept");
        message.Text.ShouldNotContain("you see who asked");
        foreach (var body in new[] { message.Text, message.Html!, message.Subject })
        {
            body.ShouldNotContain(Counterpart);
            body.ShouldNotContain("requester");
            body.ShouldNotContain(Recipient);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-13")]
    public void Title_IsHtmlEncodedInTheHtmlPart_AndStrippedOfControlCharacters()
    {
        var message = Render(EmailKind.ContactRequested, Context("<script>alert(1)</script> & \"x\"\r\nBcc: evil@example.org"));

        message.Html!.ShouldNotContain("<script>");
        message.Html!.ShouldContain("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;x&quot;Bcc: evil@example.org");
        message.Text.ShouldContain("alert(1)");
        message.Text.ShouldNotContain("\"x\"\r\nBcc");
        message.Subject.ShouldBe(EmailTemplateRenderer.RequestedSubject);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-13")]
    public void Title_FormatCharacters_BidiOverridesAndZeroWidth_AreStripped()
    {
        var message = Render(EmailKind.ContactNotAccepted, Context("Cat\u202Eabc\u200Bdef\u2066ghi\uFEFF"));

        message.Text.ShouldContain("Catabcdefghi");
        message.Html!.ShouldContain("Catabcdefghi");
        foreach (var hidden in new[] { "\u202E", "\u200B", "\u2066", "\uFEFF" })
        {
            message.Text.ShouldNotContain(hidden);
            message.Html!.ShouldNotContain(hidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-13")]
    public void LongTitle_IsCapped()
    {
        var message = Render(EmailKind.ContactNotAccepted, Context(new string('t', 5000)));

        message.Text.ShouldNotContain(new string('t', 141));
    }

    [Theory]
    [InlineData(EmailKind.ContactRequested)]
    [InlineData(EmailKind.ContactAccepted)]
    [InlineData(EmailKind.ContactNotAccepted)]
    [InlineData(EmailKind.ContactNotAcceptedNeutral)]
    [Trait("AC", "FEAT-011/BR-13")]
    public void EveryLink_StartsWithTheConfiguredWebOrigin_AndThereIsNoImage(EmailKind kind)
    {
        var message = Render(kind, Context(), counterpart: kind == EmailKind.ContactAccepted);

        var urls = Url().Matches(message.Text).Concat(Url().Matches(message.Html!)).Select(match => match.Value).ToList();
        urls.ShouldNotBeEmpty();
        urls.ShouldAllBe(url => url.StartsWith(WebBase + "/", StringComparison.Ordinal));
        message.Html!.ShouldNotContain("<img", Case.Insensitive);
        message.Html!.ShouldNotContain("<script", Case.Insensitive);
        message.Html!.ShouldNotContain("src=", Case.Insensitive);
    }

    [Theory]
    [InlineData("https://web.example")]
    [InlineData("https://web.example/")]
    [InlineData("https://web.example///")]
    public void WebBaseUrl_WithOrWithoutTrailingSlash_GivesTheSameLink(string baseUrl)
    {
        var message = Render(EmailKind.ContactRequested, Context(), baseUrl: baseUrl);

        message.Text.ShouldContain($"https://web.example/my/contact-requests/{_request}");
        message.Text.ShouldNotContain("//my/");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-9")]
    public void ContactAccepted_CarriesTheCounterpartAddress_AndSetsItAsReplyTo()
    {
        var message = Render(EmailKind.ContactAccepted, Context(), counterpart: true);

        message.To.ShouldBe(Recipient);
        message.ReplyTo.ShouldBe(Counterpart);
        message.Text.ShouldContain(Counterpart);
        message.Html!.ShouldContain(Counterpart);
        message.Text.ShouldNotContain(Recipient);
    }

    [Theory]
    [InlineData(EmailKind.ContactRequested)]
    [InlineData(EmailKind.ContactNotAccepted)]
    [InlineData(EmailKind.ContactNotAcceptedNeutral)]
    [Trait("AC", "FEAT-011/BR-9")]
    public void OtherKinds_NeverHaveAReplyTo(EmailKind kind)
    {
        Render(kind, Context()).ReplyTo.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void NeutralKind_HasNoListingDataAndNoRequestLink()
    {
        var message = Render(EmailKind.ContactNotAcceptedNeutral, Context("Secret listing title"));

        foreach (var body in new[] { message.Text, message.Html! })
        {
            body.ShouldNotContain("Secret listing title");
            body.ShouldNotContain(_request.ToString());
            body.ShouldNotContain("my/contact-requests");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-9")]
    public void NotAccepted_TextIsTheSameWhateverTheReasonWas()
    {
        var first = Renderer().Render(Row(EmailKind.ContactNotAccepted, _request), Recipient, null, Context());
        var second = Renderer().Render(Row(EmailKind.ContactNotAccepted, _request), Recipient, null, Context());

        first.Text.ShouldBe(second.Text);
        first.Html.ShouldBe(second.Html);
        first.Text.ShouldNotContain("declined", Case.Insensitive);
        first.Text.ShouldNotContain("expired", Case.Insensitive);
        first.Text.ShouldNotContain("cancel", Case.Insensitive);
    }

    [Theory]
    [InlineData(EmailKind.ContactRequested)]
    [InlineData(EmailKind.ContactAccepted)]
    [InlineData(EmailKind.ContactNotAccepted)]
    [Trait("AC", "FEAT-011/BR-13")]
    public void KindsThatNameAListing_NeedTheContext(EmailKind kind)
    {
        Should.Throw<ArgumentException>(() => Render(kind, null, counterpart: true));
    }

    [Fact]
    public void ContactAccepted_WithoutTheCounterpartAddress_Throws()
    {
        Should.Throw<ArgumentException>(() => Render(EmailKind.ContactAccepted, Context(), counterpart: false));
    }

    [Fact]
    public void KindWithARequest_ButNoRequestId_Throws()
    {
        Should.Throw<ArgumentException>(() => Renderer().Render(Row(EmailKind.ContactRequested, null), Recipient, null, Context()));
    }

    [Fact]
    public void UnknownKind_IsNotSupported()
    {
        Should.Throw<NotSupportedException>(() => Renderer().Render(Row((EmailKind)99, _request), Recipient, null, Context()));
    }

    [Fact]
    public void MissingWebBaseUrl_Throws()
    {
        Should.Throw<InvalidOperationException>(() => Render(EmailKind.ContactRequested, Context(), baseUrl: ""));
    }

    [Fact]
    public void MessageId_IsTheRowsMessageId()
    {
        Render(EmailKind.ContactNotAccepted, Context()).MessageId.ShouldBe(_message);
    }
}
