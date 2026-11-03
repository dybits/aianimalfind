using AIAnimalFind.Web.Main;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The words for every refusal of the contact endpoints (T30): fixed Web text per code, never a text of Main.</summary>
public sealed class ContactProblemMapperTests
{
    private static readonly DateTimeOffset _again = new(2026, 10, 29, 14, 30, 0, TimeSpan.Zero);

    private static MainFailure Failure(int status, string? code = null, TimeSpan? retryAfter = null, DateTimeOffset? again = null, params (string Field, string Code)[] fields) =>
        new(status, code, fields.GroupBy(f => f.Field).ToDictionary(g => g.Key, g => g.Select(f => f.Code).ToArray()), retryAfter, "00-abc", null, again);

    private static MainFailure Unavailable() => MainFailure.Unavailable(MainUnavailableReason.Timeout);

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S6")]
    [Trait("AC", "FEAT-011/US-1/S11")]
    [InlineData(409, "listing-not-contactable", "This listing is no longer accepting contact.")]
    [InlineData(409, "own-listing", "This is your own listing.")]
    [InlineData(409, "attachment-not-eligible", "One of the listings you chose cannot be attached any more. Please reload the page and choose again.")]
    [InlineData(409, "contact-request-open", "You already sent a request for this listing.")]
    [InlineData(409, "contact-already-shared", "You already exchanged e-mails about this listing.")]
    [InlineData(409, "try-again", "Your previous request is still being processed. Please try again in a moment.")]
    [InlineData(409, "something-new", "Something went wrong. Please reload the page and try again.")]
    [InlineData(409, null, "Something went wrong. Please reload the page and try again.")]
    [InlineData(404, null, "Something went wrong. Please reload the page and try again.")]
    [InlineData(503, "database-unavailable", "Contact requests are temporarily unavailable. Please try again in a moment.")]
    [InlineData(500, null, "Something went wrong. Please reload the page and try again.")]
    public void Create_EveryCode_IsOneFixedSentence(int status, string? code, string expected)
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(status, code));

        errors.Summary.ShouldBe([expected]);
        errors.Fields.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S8")]
    public void Create_Cooldown_NamesTheTime()
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(409, "contact-cooldown", again: _again));

        errors.Summary.ShouldBe(["You can send a new request for this listing after 29 October 2026, 14:30 UTC."]);
    }

    [Fact]
    public void Create_CooldownWithoutATime_StillSaysItIsTemporary()
    {
        MainProblemMapper.MapContactCreate(Failure(409, "contact-cooldown")).Summary.ShouldBe(["You can send a new request for this listing a little later."]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S9")]
    public void Create_DailyLimit_UsesTheStorySentenceWithTheTime()
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(429, "contact-daily-limit", TimeSpan.FromHours(1), _again), dailyLimit: 10);

        errors.Summary.ShouldBe(["Daily limit reached (10). Try again after 29 October 2026, 14:30 UTC."]);
        errors.RetryAfter.ShouldBe(TimeSpan.FromHours(1));
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S9")]
    [InlineData(5, "Daily limit reached (5). Try again later.")]
    [InlineData(null, "Daily limit reached. Try again later.")]
    [InlineData(0, "Daily limit reached. Try again later.")]
    [InlineData(101, "Daily limit reached. Try again later.")]
    public void Create_DailyLimit_ShowsTheNumberMainSent_OrNoNumber(int? limit, string expected)
    {
        MainProblemMapper.MapContactCreate(Failure(429, "contact-daily-limit"), limit).Summary.ShouldBe([expected]);
    }

    [Fact]
    public void Create_DailyLimitWithoutATime_SaysTryAgainLater()
    {
        MainProblemMapper.MapContactCreate(Failure(429, "contact-daily-limit"), dailyLimit: 10).Summary.ShouldBe(["Daily limit reached (10). Try again later."]);
    }

    [Fact]
    public void Create_RateLimiter429_UsesTheWaitOfTheHeader()
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(429, retryAfter: TimeSpan.FromMinutes(30)));

        errors.Summary.ShouldBe(["Too many requests. Try again in 30 minutes."]);
        errors.RetryAfter.ShouldBe(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void Create_RateLimiter429_WithoutAWait_SaysWaitAMoment()
    {
        MainProblemMapper.MapContactCreate(Failure(429)).Summary.ShouldBe(["Too many requests. Please wait a moment and try again."]);
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S3")]
    [Trait("AC", "FEAT-011/US-1/S4")]
    [Trait("AC", "FEAT-011/US-1/S7")]
    [InlineData("consent", "consent.required", "consent", "Please agree to share your e-mail if the owner accepts.")]
    [InlineData("consentVersion", "consentVersion.unknown", "consent", "The agreement text has changed. Please reload the page and try again.")]
    [InlineData("attachments", "attachments.required", "attachments", "Choose at least one of your listings so the owner knows who is asking.")]
    [InlineData("attachments", "attachments.too-many", "attachments", "You can attach up to 3 listings.")]
    [InlineData("attachments", "attachments.duplicate", "attachments", "Each listing can be attached only once.")]
    public void Create_BadRequest_IsShownNextToTheField(string field, string code, string target, string expected)
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(400, fields: [(field, code)]), listingType: "Lost");

        errors.Fields[target].ShouldBe([expected]);
        errors.Summary.ShouldBeEmpty();
    }

    [Fact]
    public void Create_BadRequest_WithTwoFields_ShowsBoth()
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(400, fields: [("consent", "consent.required"), ("attachments", "attachments.required")]));

        errors.Fields.Keys.Order().ShouldBe(["attachments", "consent"]);
    }

    [Fact]
    public void Create_BadRequest_WithAnUnknownCode_AddsTheGenericSummary()
    {
        var errors = MainProblemMapper.MapContactCreate(Failure(400, fields: [("consent", "consent.required"), ("other", "other.weird")]));

        errors.Fields["consent"].ShouldNotBeEmpty();
        errors.Summary.ShouldBe(["We could not read your request. Please try again."]);
    }

    [Fact]
    public void Create_BadRequest_WithNothingKnown_IsTheGenericSummary()
    {
        MainProblemMapper.MapContactCreate(Failure(400)).Summary.ShouldBe(["We could not read your request. Please try again."]);
    }

    [Fact]
    public void Create_NoAnswerAndAuthOutage_AreTheUnavailableSentence()
    {
        MainProblemMapper.MapContactCreate(Unavailable()).Summary.ShouldBe(["Contact requests are temporarily unavailable. Please try again in a moment."]);
        MainProblemMapper.MapContactCreate(Failure(503, MainFailure.AuthKeysUnavailableCode)).Summary.ShouldBe(["Contact requests are temporarily unavailable. Please try again in a moment."]);
    }

    [Theory]
    [InlineData(429, null, "Too many requests. Please wait a moment and try again.")]
    [InlineData(503, "database-unavailable", "This is temporarily unavailable. Please try again in a moment.")]
    [InlineData(500, null, "Something went wrong. Please reload the page and try again.")]
    [InlineData(409, "contact-request-closed", "Something went wrong. Please reload the page and try again.")]
    public void Answer_EveryFailure_IsOneFixedSentence(int status, string? code, string expected)
    {
        MainProblemMapper.MapContactAnswer(Failure(status, code)).ShouldBe(expected);
    }

    [Fact]
    public void Answer_429_WithAWait_NamesIt()
    {
        MainProblemMapper.MapContactAnswer(Failure(429, retryAfter: TimeSpan.FromSeconds(45))).ShouldBe("Too many requests. Try again in 45 seconds.");
    }

    [Fact]
    public void Answer_NoAnswer_IsTheUnavailableSentence()
    {
        MainProblemMapper.MapContactAnswer(Unavailable()).ShouldBe("This is temporarily unavailable. Please try again in a moment.");
    }

    [Fact]
    public void AnswerNotice_IsThrottledOnlyForAReal429()
    {
        MainProblemMapper.ContactAnswerNotice(Failure(429)).ShouldBe("throttled");
        MainProblemMapper.ContactAnswerNotice(Failure(503)).ShouldBe("unavailable");
        MainProblemMapper.ContactAnswerNotice(Unavailable()).ShouldBe("unavailable");
        MainProblemMapper.ContactAnswerNotice(Failure(500)).ShouldBe("unavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void Texts_OfAnswerNotices_AreFixedAndUnknownNamesHaveNone()
    {
        ContactTexts.NoticeText("sent", "Lost").ShouldBe("Request sent. The owner has 7 days to answer.");
        ContactTexts.NoticeText("unchanged").ShouldBe("This request had been answered already. Nothing was changed.");
        ContactTexts.NoticeText("<script>").ShouldBeNull();
        ContactTexts.NoticeText(null).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S3")]
    [InlineData("Open", false, "Open")]
    [InlineData("Accepted", false, "Accepted")]
    [InlineData("Withdrawn", false, "Withdrawn")]
    [InlineData("NotAccepted", false, "Not accepted")]
    [InlineData("Declined", false, "Not accepted")]
    [InlineData("Expired", false, "Not accepted")]
    [InlineData("Cancelled", false, "Not accepted")]
    [InlineData("Open", true, "Waiting for your answer")]
    [InlineData("Declined", true, "Declined")]
    [InlineData("Expired", true, "Expired")]
    [InlineData("Cancelled", true, "Cancelled")]
    [InlineData("Withdrawn", true, "Status unavailable")]
    [InlineData("Something", true, "Status unavailable")]
    [InlineData(null, false, "Status unavailable")]
    public void StatusText_RequesterNeverSeesDeclinedOrExpired(string? status, bool author, string expected)
    {
        ContactTexts.StatusText(status, author).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Accepted", "Pending", "Your e-mail is on its way. It can take a few minutes.")]
    [InlineData("Accepted", "Sent", "The e-mail was sent.")]
    [InlineData("Accepted", "Failed", "We could not send the e-mail. Please try again later.")]
    [InlineData("Accepted", null, null)]
    [InlineData("Accepted", "Weird", null)]
    [InlineData("Open", "Pending", null)]
    public void DeliveryText_OnlyForAcceptedRequests(string status, string? delivery, string? expected)
    {
        ContactTexts.DeliveryText(status, delivery).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Available", "Available")]
    [InlineData("OwnListing", "OwnListing")]
    [InlineData("NotContactable", "NotContactable")]
    [InlineData("NoEligibleListing", "NoEligibleListing")]
    [InlineData("RequestOpen", "RequestOpen")]
    [InlineData("CoolDown", "CoolDown")]
    [InlineData("AlreadyShared", "AlreadyShared")]
    [InlineData("DailyLimit", "DailyLimit")]
    [InlineData("available", "Unknown")]
    [InlineData("Brand-new", "Unknown")]
    [InlineData(null, "Unknown")]
    public void ContactStates_ParseTheNamesOfMain(string? name, string expected)
    {
        ContactStates.Parse(name).ToString().ShouldBe(expected);
    }
}
