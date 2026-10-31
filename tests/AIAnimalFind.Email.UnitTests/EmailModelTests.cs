
namespace AIAnimalFind.Email.UnitTests;

/// <summary>The message and the send result (FEAT-011 T2): guards, header-injection safety, factory shapes, no personal data in <c>ToString</c>.</summary>
public sealed class EmailModelTests
{
    private static readonly Guid _id = Guid.Parse("22222222-0000-0000-0000-000000000001");

    [Fact]
    public void Message_ValidInput_KeepsEveryPart()
    {
        var message = new EmailMessage(_id, " jane@example.org ", "Subject", "Plain", "<p>Html</p>", "bob@example.org");

        message.MessageId.ShouldBe(_id);
        message.To.ShouldBe("jane@example.org");
        message.ReplyTo.ShouldBe("bob@example.org");
        message.Subject.ShouldBe("Subject");
        message.Text.ShouldBe("Plain");
        message.Html.ShouldBe("<p>Html</p>");
    }

    [Fact]
    public void Message_OptionalParts_AreNull()
    {
        var message = new EmailMessage(_id, "jane@example.org", "Subject", "Plain");

        message.Html.ShouldBeNull();
        message.ReplyTo.ShouldBeNull();
    }

    [Fact]
    public void Message_EmptyId_Throws()
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(Guid.Empty, "jane@example.org", "S", "T"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("@example.org")]
    [InlineData("jane@")]
    [InlineData("a@b@example.org")]
    [InlineData("jane@example")]
    [InlineData("jane@.org")]
    [InlineData("jane@example.")]
    [InlineData("Jane <jane@example.org>")]
    [InlineData("jane@example.org, bob@example.org")]
    [InlineData("jane@example.org\r\nBcc: evil@example.org")]
    [InlineData("jane doe@example.org")]
    public void Message_BadRecipient_Throws(string? address)
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, address!, "S", "T"));
    }

    [Theory]
    [InlineData("bob@example.org\nBcc: evil@example.org")]
    [InlineData("<bob@example.org>")]
    public void Message_BadReplyTo_Throws(string address)
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", "S", "T", null, address));
    }

    [Fact]
    public void Message_AddressLongerThanTheLimit_Throws()
    {
        var address = new string('a', EmailMessage.MaxAddressLength) + "@example.org";

        Should.Throw<ArgumentException>(() => new EmailMessage(_id, address, "S", "T"));
    }

    [Theory]
    [InlineData("Line one\r\nBcc: evil@example.org")]
    [InlineData("Line one\nLine two")]
    [InlineData("Line one\rLine two")]
    public void Message_SubjectWithLineBreak_Throws(string subject)
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", subject, "T"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Message_BlankSubjectOrText_Throws(string? value)
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", value!, "T"));
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", "S", value!));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Message_BlankHtml_Throws(string html)
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", "S", "T", html));
    }

    [Fact]
    public void Message_TooLongSubjectOrBody_Throws()
    {
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", new string('s', EmailMessage.MaxSubjectLength + 1), "T"));
        Should.Throw<ArgumentException>(() => new EmailMessage(_id, "jane@example.org", "S", new string('t', EmailMessage.MaxBodyLength + 1)));
    }

    [Fact]
    public void Message_ToString_PrintsTheIdOnly_NeverAddressSubjectOrBody()
    {
        var message = new EmailMessage(_id, "jane@example.org", "Secret subject", "Secret body", "<b>Secret html</b>", "bob@example.org");

        var text = message.ToString();

        text.ShouldContain(_id.ToString());
        text.ShouldNotContain("jane");
        text.ShouldNotContain("bob");
        text.ShouldNotContain("example.org");
        text.ShouldNotContain("Secret");
    }

    [Fact]
    public void Result_Sent_HasNoCodeAndNoWait()
    {
        var result = EmailSendResult.Sent();

        result.Outcome.ShouldBe(EmailSendOutcome.Sent);
        result.IsSent.ShouldBeTrue();
        result.Code.ShouldBeNull();
        result.RetryAfter.ShouldBeNull();
    }

    [Fact]
    public void Result_Throttled_CarriesTheWait()
    {
        var result = EmailSendResult.Throttled(TimeSpan.FromSeconds(42));

        result.Outcome.ShouldBe(EmailSendOutcome.Throttled);
        result.IsSent.ShouldBeFalse();
        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(42));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Result_ThrottledWithNonPositiveWait_Throws(int seconds)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => EmailSendResult.Throttled(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void Result_Failures_CarryTheCode()
    {
        var transient = EmailSendResult.TransientFailure("http-503");
        var permanent = EmailSendResult.PermanentFailure("InvalidRecipient");

        transient.Outcome.ShouldBe(EmailSendOutcome.TransientFailure);
        transient.Code.ShouldBe("http-503");
        permanent.Outcome.ShouldBe(EmailSendOutcome.PermanentFailure);
        permanent.Code.ShouldBe("InvalidRecipient");
        permanent.IsSent.ShouldBeFalse();
    }

    [Fact]
    public void Result_LongCode_IsCappedAt64Characters()
    {
        EmailSendResult.PermanentFailure(new string('x', 200)).Code!.Length.ShouldBe(EmailSendResult.MaxCodeLength);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Result_BlankCode_Throws(string code)
    {
        Should.Throw<ArgumentException>(() => EmailSendResult.TransientFailure(code));
        Should.Throw<ArgumentException>(() => EmailSendResult.PermanentFailure(code));
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S11")]
    [InlineData("InvalidRecipient", "InvalidRecipient")]
    [InlineData("http-503", "http-503")]
    [InlineData("bad code@example.test", "bad_code_example.test")]
    [InlineData("  padded  ", "padded")]
    [InlineData("a/b:c", "a_b_c")]
    public void FailureCodes_KeepOnlyLettersDigitsDotUnderscoreAndHyphen(string code, string expected)
    {
        EmailSendResult.TransientFailure(code).Code.ShouldBe(expected);
        EmailSendResult.PermanentFailure(code).Code.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void FailureCodes_AreCappedAfterCleaning()
    {
        EmailSendResult.TransientFailure(new string('x', 100) + "@").Code!.Length.ShouldBe(EmailSendResult.MaxCodeLength);
    }
}
