using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentValidation.Results;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Listings.Create;
using Main.Application.Listings.Details;
using Main.Application.Listings.Photos;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace Main.UnitTests.Security;

/// <summary>
/// QA edge cases outside the image pipeline: the full visibility matrix over every viewer and status (nothing private ever leaves in a
/// public answer), the quota boundaries, date boundaries around midnight and leap days, form parameter pollution, unusual tokens.
/// Two tests are skipped on purpose: they state the expected behaviour for the defects QA-1 and QA-2 of the QA report and fail today.
/// </summary>
public sealed class QaEdgeCaseTests : IDisposable
{
    private static readonly Guid _stranger = Guid.Parse("99999999-0000-0000-0000-000000000009");

    private readonly TestTokens _tokens = new();

    public void Dispose() => _tokens.Dispose();

    // ------------------------------------------------------------------ visibility sweep

    public static TheoryData<ListingStatus, bool> StatusAndDeleted()
    {
        var data = new TheoryData<ListingStatus, bool>();
        foreach (var status in Enum.GetValues<ListingStatus>())
        {
            data.Add(status, false);
            data.Add(status, true);
        }

        return data;
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [Trait("AC", "FEAT-005/BR-4")]
    [Trait("AC", "FEAT-005/BR-6")]
    [MemberData(nameof(StatusAndDeleted))]
    public async Task Detail_ForEveryNonAuthorViewer_NeverLeaksAnythingPrivateWhateverTheStatus(ListingStatus status, bool deleted)
    {
        var queries = new Mock<IListingQueries>(MockBehavior.Strict); // GetAuthorOnlyAsync is not set up: calling it fails the test
        queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.Public(status, deleted, emailShared: true, phoneShared: true));
        var handler = new GetListingHandler(queries.Object);

        foreach (Guid? viewer in new Guid?[] { null, _stranger })
        {
            var result = await handler.HandleAsync(ListingBuilder.ListingId, viewer, TestContext.Current.CancellationToken);

            var expectedVisible = status == ListingStatus.Active && !deleted;
            result.IsSuccess.ShouldBe(expectedVisible, $"{status} deleted={deleted} viewer={viewer}");
            if (!result.IsSuccess)
            {
                result.Status.ShouldBe(status == ListingStatus.Closed && !deleted ? ResultStatus.Gone : ResultStatus.NotFound);
                continue;
            }

            var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(result.Value), JsonForTests.Options);
            foreach (var secret in new[] { "54.723412", "25.332187", "985112345678901", ListingBuilder.AuthorId.ToString(), "@", "+370", "Removal", "closeReason" })
            {
                json.ShouldNotContain(secret);
            }
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [MemberData(nameof(StatusAndDeleted))]
    public async Task Photo_IsOpenedOnlyWhenTheViewerMaySeeIt_ForEveryViewerAndStatus(ListingStatus status, bool deleted)
    {
        foreach (var (viewer, isAuthor) in new (Guid? Id, bool Author)[] { (null, false), (_stranger, false), (ListingBuilder.AuthorId, true) })
        {
            var queries = new Mock<IListingQueries>(MockBehavior.Strict);
            queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, status, deleted));
            var store = new Mock<IPhotoStore>(MockBehavior.Strict);
            store.Setup(s => s.OpenReadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new StoredPhoto(new MemoryStream([1]), 1));

            var result = await new GetPhotoHandler(queries.Object, store.Object)
                .HandleAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, viewer, TestContext.Current.CancellationToken);

            var allowed = !deleted && (status == ListingStatus.Active || isAuthor);
            result.IsSuccess.ShouldBe(allowed, $"{status} deleted={deleted} author={isAuthor}");
            store.Verify(s => s.OpenReadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<CancellationToken>()), allowed ? Times.Once : Times.Never);
            if (result.IsSuccess)
            {
                await result.Value.DisposeAsync();
            }
        }
    }

    // ------------------------------------------------------------------ quotas

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public void EvaluateCaps_FifthListingOfTheWindow_WaitsUntilTheOldestLeavesIt()
    {
        var oldest = ListingBuilder.Now.AddHours(-10);

        var denied = CreateListingHandler.EvaluateCaps(new ListingQuota(5, oldest, 5), new ListingsOptions(), ListingBuilder.Now).ShouldNotBeNull();

        denied.Status.ShouldBe(ResultStatus.TooManyRequests);
        denied.Code.ShouldBe(ResultCodes.DailyListingLimit);
        denied.RetryAfter.ShouldBe(TimeSpan.FromHours(14));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S1")]
    [InlineData(4, 19, null)]
    [InlineData(4, 20, ResultCodes.ActiveListingLimit)]
    [InlineData(5, 0, ResultCodes.DailyListingLimit)]
    [InlineData(5, 20, ResultCodes.DailyListingLimit)]
    [InlineData(500, 500, ResultCodes.DailyListingLimit)]
    public void EvaluateCaps_Boundaries_DailyLimitWinsOverTheActiveLimit(int created, int active, string? code)
    {
        var result = CreateListingHandler.EvaluateCaps(new ListingQuota(created, ListingBuilder.Now.AddHours(-1), active), new ListingsOptions(), ListingBuilder.Now);

        result?.Code.ShouldBe(code);
        (result is null).ShouldBe(code is null);
    }

    // ------------------------------------------------------------------ dates, time zones, unicode

    private static ValidationResult Validate(DateTimeOffset now, DateOnly date, string area = "Vilnius, Antakalnis", string? description = "x") =>
        new CreateListingValidator(new FakeTimeProvider(now), Options.Create(new ListingsOptions()))
            .Validate(CreateListingFixture.Command(photos: 1, occurredOn: date) with { AreaText = area, Description = description });

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("2026-10-14T09:59:59+00:00", "2026-10-15", false)]
    [InlineData("2026-10-14T10:00:00+00:00", "2026-10-15", true)]
    [InlineData("2026-10-14T23:59:59+00:00", "2026-10-15", true)]
    [InlineData("2026-10-14T23:59:59+00:00", "2026-10-16", false)]
    [InlineData("2026-10-15T00:00:00+00:00", "2026-10-15", true)]
    [InlineData("2026-10-15T00:00:00+02:00", "2026-10-15", true)]
    public void Validate_FutureDate_IsDecidedInUtcWithTheFourteenHourAllowance(string now, string date, bool valid)
    {
        var errors = ValidationErrors.From(Validate(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

        errors.ContainsKey("occurredOn").ShouldBe(!valid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("2028-02-29T12:00:00+00:00", "2027-02-28", true)]
    [InlineData("2028-02-29T12:00:00+00:00", "2027-02-27", false)]
    [InlineData("2028-03-01T12:00:00+00:00", "2027-03-01", true)]
    [InlineData("2028-03-01T12:00:00+00:00", "2027-02-28", false)]
    [InlineData("2026-12-31T23:59:59+00:00", "2025-12-31", true)]
    [InlineData("2026-12-31T23:59:59+00:00", "2025-12-30", false)]
    public void Validate_OneYearLimit_HandlesLeapDaysAndYearEnds(string now, string date, bool valid)
    {
        var errors = ValidationErrors.From(Validate(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

        errors.ContainsKey("occurredOn").ShouldBe(!valid);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_DefaultDate_IsTooOld()
    {
        ValidationErrors.From(Validate(ListingBuilder.Now, default)).ShouldContainKey("occurredOn");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("Vilnius, Antakalnis", true)]
    [InlineData("Šiauliai, Žaliakalnis", true)]
    [InlineData("Київ, Оболонь", true)]
    [InlineData("東京都渋谷区", true)]
    [InlineData("שלום עולם", true)]
    [InlineData("   ", false)]
    [InlineData("\t\n\t", false)]
    [InlineData("ab", false)]
    public void Validate_Area_AcceptsAnyScriptAndRefusesBlankText(string area, bool valid)
    {
        ValidationErrors.From(Validate(ListingBuilder.Now, new DateOnly(2026, 10, 14), area)).ContainsKey("areaText").ShouldBe(!valid);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_Description_WhitespacePaddingDoesNotCountButTwoThousandAndOneRealCharactersDo()
    {
        var padded = "  " + new string('a', 2000) + "   \n";

        ValidationErrors.From(Validate(ListingBuilder.Now, new DateOnly(2026, 10, 14), description: padded)).ShouldNotContainKey("description");
        ValidationErrors.From(Validate(ListingBuilder.Now, new DateOnly(2026, 10, 14), description: new string('a', 2001))).ShouldContainKey("description");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_Description_IsCountedInUtf16UnitsSoOneThousandEmojiAreRefused()
    {
        // Characterisation (QA note N-1): an emoji is two UTF-16 units, so 1001 emoji (2002 units) are refused although a person sees 1001 characters.
        var emoji = string.Concat(Enumerable.Repeat("🐱", 1001));

        ValidationErrors.From(Validate(ListingBuilder.Now, new DateOnly(2026, 10, 14), description: emoji)).ShouldContainKey("description");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [InlineData(",,,")]
    [InlineData("...")]
    [InlineData(" - - ")]
    public void Area_OfOnlyPunctuation_IsRefusedSoNoTitleEndsWithADash(string area)
    {
        AreaText.IsValid(area).ShouldBeFalse();
        Should.Throw<DomainException>(() => AreaText.Create(area)).Code.ShouldBe(DomainErrorCodes.AreaTextLength);
        AreaText.IsValid(",A,").ShouldBeTrue();
        ListingTitle.Create(ListingType.Found, Species.Cat, AreaText.Create("Vilnius, Antakalnis")).ShouldBe("Found cat - Antakalnis");
    }

    // ------------------------------------------------------------------ form parameter pollution

    private static async Task<CreateListingFormReader.FormReadResult> ReadAsync(Action<Dictionary<string, string>> change)
    {
        var fields = MultipartRequest.ValidFields();
        change(fields);
        var context = await MultipartRequest.BuildAsync(fields, 0, null);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);
        return CreateListingFormReader.Read(form, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("species", "Dog,Cat")]
    [InlineData("species", "Cat,Bird")]
    [InlineData("size", "Small,Medium")]
    [InlineData("collar", "Yes,No")]
    public async Task Read_CommaSeparatedEnumNames_AreInvalidNotACombinedValue(string field, string value)
    {
        var result = await ReadAsync(fields => fields[field] = value);

        result.Errors.ShouldContainKey(field);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("0x10")]
    [InlineData("1_000")]
    [InlineData("１００")]
    [InlineData("1e3")]
    [InlineData("500 ")]
    [InlineData("")]
    public async Task Read_RadiusThatIsNotPlainDecimalIntegerDigits_IsNeverSilentlyReinterpreted(string radius)
    {
        var result = await ReadAsync(fields => fields["radiusMetres"] = radius);

        if (result.Command is { } command)
        {
            command.RadiusMetres.ShouldBe(500, "only plain whitespace around digits may be tolerated");
        }
        else
        {
            result.Errors.ShouldContainKey("radiusMetres");
        }
    }

    // ------------------------------------------------------------------ tokens

    private static TokenValidationParameters Parameters(TestTokens tokens)
    {
        var p = AuthenticationSetup.CreateValidationParameters(new Main.Infrastructure.Auth.MainJwtOptions { Issuer = TestTokens.Issuer, Audience = TestTokens.Audience });
        p.IssuerSigningKeys = [tokens.PublicKey];
        return p;
    }

    private Task<TokenValidationResult> ValidateAsync(string token) => new JsonWebTokenHandler().ValidateTokenAsync(token, Parameters(_tokens));

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Token_WithoutAnExpiry_IsRefused()
    {
        var payload = $$"""{"iss":"{{TestTokens.Issuer}}","aud":"{{TestTokens.Audience}}","sub":"{{Guid.NewGuid()}}"}""";
        var token = new JsonWebTokenHandler().CreateToken(
            payload,
            new SigningCredentials(_tokens.SigningKey, SecurityAlgorithms.RsaSha256),
            new Dictionary<string, object> { ["typ"] = "at+jwt" });
        Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(token.Split('.')[1])).ShouldNotContain("\"exp\"");

        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S4")]
    [InlineData(SecurityAlgorithms.RsaSha384)]
    [InlineData(SecurityAlgorithms.RsaSha512)]
    public async Task Token_SignedWithAnotherRsaHashAlgorithm_IsRefused(string algorithm)
    {
        (await ValidateAsync(_tokens.Create(algorithm: algorithm))).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Token_WithAlgNoneHeaderAndTheValidPayload_IsRefused()
    {
        var good = _tokens.Create().Split('.');
        var header = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"at+jwt","kid":"test-key-1"}"""));

        (await ValidateAsync($"{header}.{good[1]}.")).IsValid.ShouldBeFalse();
        (await ValidateAsync($"{header}.{good[1]}.{good[2]}")).IsValid.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S4")]
    [InlineData("")]
    [InlineData("Bearer")]
    [InlineData("a.b.c")]
    [InlineData("a.b")]
    [InlineData("....")]
    [InlineData("eyJhbGciOiJSUzI1NiJ9.e30.")]
    public async Task Token_Garbage_IsRefusedWithoutThrowing(string token)
    {
        (await ValidateAsync(token)).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Token_OfOneMegabyte_IsRefusedWithoutThrowing()
    {
        (await ValidateAsync(new string('A', 1_000_000) + ".b.c")).IsValid.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void CurrentUser_AnIdentityWithoutAnAuthenticationType_IsNotSignedInWhateverItClaims()
    {
        var identity = new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim("email", "a@example.com")]);

        CurrentUser.TryGet(new ClaimsPrincipal(identity), requireEmail: true, out _).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S4")]
    [InlineData("0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("{0f8fad5b-d9cb-469f-a165-70867728950e}")]
    [InlineData("  0f8fad5b-d9cb-469f-a165-70867728950e  ")]
    public void CurrentUser_SubjectInAnyGuidSpelling_IsTheSameUser(string subject)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", subject)], "test"));

        CurrentUser.TryGet(principal, requireEmail: false, out var user).ShouldBeTrue();
        user.Id.ShouldBe(ListingBuilder.AuthorId);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public void CurrentUser_EmailOfExactlyTwoHundredFiftyFourCharacters_IsAccepted()
    {
        var email = new string('a', 242) + "@example.com";
        email.Length.ShouldBe(254);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim("email", email)], "test"));

        CurrentUser.TryGet(principal, requireEmail: true, out var user).ShouldBeTrue();
        user.Email.ShouldBe(email);
    }
}
