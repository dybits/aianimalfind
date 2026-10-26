using System.Diagnostics;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings.Contact;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Security;

/// <summary>QA edge cases of PR 2: photo position arithmetic, contact visibility over every viewer and state, phone input, edit form fields.</summary>
public sealed class QaPr2EdgeCaseTests
{
    private static readonly DateTimeOffset _later = ListingBuilder.Now.AddHours(3);
    private static readonly Guid _stranger = Guid.Parse("99999999-0000-0000-0000-000000000009");

    private static Listing Active(ListingType type = ListingType.Found, int photos = 3) => ListingBuilder.Created(type, photos);

    private static NewListingPhoto NewPhoto(int n) => new(new Guid($"99999999-0000-0000-0000-{n:D12}"), 800, 600, 100_000, 10_000);

    private static ListingEdit Edit(IReadOnlyCollection<Guid>? remove = null, IReadOnlyList<NewListingPhoto>? added = null, bool showEmail = false, string? phone = null) =>
        new(new DateOnly(2026, 10, 13), "Vilnius, Zverynas", GeoPoint.Create(54.7234, 25.3321), 800, "t", null, null, null, null, CollarInfo.Unknown, false, showEmail, phone, remove ?? [], added ?? [], WhereNowKind.WithFinder);

    private static void PositionsShouldBeContiguous(Listing listing) =>
        listing.Photos.Select(p => p.Position).Order().ShouldBe(Enumerable.Range(0, listing.Photos.Count));

    // ---- photo positions (the unique (ListingId, Position) index is checked live in MB1) ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_RemovingTheFirstOfThree_KeepsTheOrderAndCompacts()
    {
        var listing = Active();
        var ids = listing.Photos.Select(p => p.Id).ToList();

        listing.Edit(Edit(remove: [ids[0]]), _later);

        listing.Photos.OrderBy(p => p.Position).Select(p => p.Id).ShouldBe([ids[1], ids[2]]);
        PositionsShouldBeContiguous(listing);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public void Edit_RemoveOneAddOne_AtFivePhotos_StaysAtFiveAndContiguous()
    {
        var listing = Active(photos: 5);

        listing.Edit(Edit(remove: [listing.Photos[2].Id], added: [NewPhoto(1)]), _later);

        listing.Photos.Count.ShouldBe(5);
        listing.Photos.OrderBy(p => p.Position).Last().Id.ShouldBe(NewPhoto(1).Id);
        PositionsShouldBeContiguous(listing);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public void Edit_ReplacingAllFiveFoundPhotos_IsAllowed()
    {
        var listing = Active(photos: 5);
        var all = listing.Photos.Select(p => p.Id).ToList();

        var removed = listing.Edit(Edit(remove: all, added: [.. Enumerable.Range(1, 5).Select(NewPhoto)]), _later);

        removed.Count.ShouldBe(5);
        listing.Photos.Select(p => p.Id).ShouldBe(Enumerable.Range(1, 5).Select(n => NewPhoto(n).Id), ignoreOrder: true);
        PositionsShouldBeContiguous(listing);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public void Edit_DuplicateRemoveIds_CountOnce()
    {
        var listing = Active();
        var first = listing.Photos[0].Id;

        // 3 - 1 + 3 = 5 is fine; counting the duplicate twice would wrongly allow a sixth.
        listing.Edit(Edit(remove: [first, first], added: [NewPhoto(1), NewPhoto(2), NewPhoto(3)]), _later);
        listing.Photos.Count.ShouldBe(5);

        var other = Active();
        var ex = Should.Throw<DomainException>(() => other.Edit(Edit(remove: [other.Photos[0].Id, other.Photos[0].Id], added: [.. Enumerable.Range(1, 4).Select(NewPhoto)]), _later));
        ex.Code.ShouldBe(DomainErrorCodes.PhotosTooMany);
        other.Photos.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S8")]
    public void Edit_FailedRule_LeavesPhotosPositionsAndFieldsUntouched()
    {
        var listing = Active(photos: 2);
        var before = (listing.Description, listing.Photos.Select(p => (p.Id, p.Position)).ToList());

        Should.Throw<DomainException>(() => listing.Edit(Edit(remove: [listing.Photos[0].Id, listing.Photos[1].Id]), _later));
        Should.Throw<DomainException>(() => listing.Edit(Edit(remove: [Guid.NewGuid()]), _later));

        listing.Description.ShouldBe(before.Description);
        listing.Photos.Select(p => (p.Id, p.Position)).ShouldBe(before.Item2);
    }

    // ---- close / reopen sequences ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public void CloseReopenClose_CanRepeat_AndReopenClearsTheReason()
    {
        var listing = Active();

        listing.Close(CloseReason.Reunited, _later);
        listing.Reopen(_later.AddHours(1));
        listing.CloseReason.ShouldBeNull();
        listing.ClosedAt.ShouldBeNull();
        listing.Close(CloseReason.Other, _later.AddHours(2));

        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.CloseReason.ShouldBe(CloseReason.Other);
        Should.Throw<DomainException>(() => listing.Edit(Edit(), _later)).Code.ShouldBe(DomainErrorCodes.ListingNotEditable);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S3")]
    public void DeletedListing_CannotBeClosedReopenedOrEdited()
    {
        var listing = Active();
        listing.Delete(_later);

        Should.Throw<DomainException>(() => listing.Close(CloseReason.Other, _later));
        Should.Throw<DomainException>(() => listing.Reopen(_later));
        Should.Throw<DomainException>(() => listing.Edit(Edit(), _later));
    }

    // ---- contact consent ----

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S5")]
    public void Edit_WithdrawThenShareAgain_RestoresOnlyWhatIsSentAndNeverAnOldPhone()
    {
        var listing = Active();
        listing.Edit(Edit(showEmail: true, phone: " +37060000000 "), _later);
        listing.ContactPhone.ShouldBe("+37060000000");

        listing.Edit(Edit(), _later);
        listing.ShowEmail.ShouldBeFalse();
        listing.ContactPhone.ShouldBeNull();

        listing.Edit(Edit(showEmail: true), _later);
        listing.ContactPhone.ShouldBeNull("sharing the email again must not bring back an erased phone");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S4")]
    [InlineData("1234567\n", "1234567")]
    [InlineData("\t+1234567 ", "+1234567")]
    public void Phone_SurroundingWhitespaceIncludingNewlines_IsTrimmed(string input, string expected) =>
        PhoneNumber.Normalize(input).ShouldBe(expected);

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S4")]
    [InlineData("+")]
    [InlineData("12345\n67")]
    [InlineData("1234567​")]
    [InlineData("+1234567;DROP")]
    [InlineData("tel:+1234567")]
    [InlineData("(+370) 600 00000")]
    public void Phone_OddInputs_AreRefused(string input) => PhoneNumber.Normalize(input).ShouldBeNull();

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S4")]
    public void Phone_OneMegabyteOfDigits_IsRefusedFastWithoutBacktracking()
    {
        var clock = Stopwatch.StartNew();

        PhoneNumber.Normalize(new string('9', 1_000_000)).ShouldBeNull();
        PhoneNumber.Normalize("+" + new string('9', 1_000_000) + "x").ShouldBeNull();

        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1));
    }

    public static TheoryData<ListingStatus, bool, bool> States()
    {
        var data = new TheoryData<ListingStatus, bool, bool>();
        foreach (var status in Enum.GetValues<ListingStatus>())
        {
            foreach (var deleted in new[] { false, true })
            {
                foreach (var author in new[] { false, true })
                {
                    data.Add(status, deleted, author);
                }
            }
        }

        return data;
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S2")]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [MemberData(nameof(States))]
    public async Task Contact_Matrix_ValuesOnlyForActiveOrOwnNonDeletedListings(ListingStatus status, bool deleted, bool isAuthor)
    {
        var queries = new Mock<IListingQueries>(MockBehavior.Strict);
        queries.Setup(q => q.GetContactAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRow(ListingBuilder.AuthorId, status, deleted, true, "+37060000000", "author@example.com"));

        var result = await new GetContactHandler(queries.Object)
            .HandleAsync(ListingBuilder.ListingId, isAuthor ? ListingBuilder.AuthorId : _stranger, TestContext.Current.CancellationToken);

        var visible = !deleted && (status == ListingStatus.Active || isAuthor);
        result.IsSuccess.ShouldBe(visible, $"{status} deleted={deleted} author={isAuthor}");
        if (!visible)
        {
            result.Status.ShouldBe(ResultStatus.NotFound);
        }
    }

    // ---- edit form reader ----

    private static async Task<EditListingFormReader.FormReadResult> ReadAsync(Action<Dictionary<string, string>>? change = null, params string[] remove)
    {
        var fields = new Dictionary<string, string>
        {
            ["version"] = Convert.ToBase64String(ManageListingFixture.Version),
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7234",
            ["longitude"] = "25.3321",
            ["radiusMetres"] = "600",
        };
        change?.Invoke(fields);
        var context = await MultipartRequest.BuildAsync(fields, repeated: remove.Select(v => new KeyValuePair<string, string>("removePhotoIds", v)));
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);
        return EditListingFormReader.Read(form, ListingBuilder.ListingId, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S9")]
    [InlineData("AAAAAAAAB9E=", true)]
    [InlineData("AAAA", true)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAA=", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAA", false)]
    [InlineData("not base64!", false)]
    [InlineData("   ", false)]
    public async Task Version_OnlyShortBase64IsAccepted(string version, bool valid)
    {
        var result = await ReadAsync(f => f["version"] = version);

        (result.Command is not null).ShouldBe(valid);
        if (!valid)
        {
            result.Errors.ShouldContainKey("version");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task RemovePhotoIds_BlankValuesAreIgnored_AndDuplicatesAreKept_ForTheDomainToCountOnce()
    {
        var id = Guid.NewGuid().ToString();

        var command = (await ReadAsync(null, "", " ", id, id)).Command.ShouldNotBeNull();

        command.RemovePhotoIds.Count.ShouldBeGreaterThanOrEqualTo(1);
        command.RemovePhotoIds.Distinct().Count().ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S1")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("{not-a-guid}")]
    [InlineData("1; DROP TABLE ListingPhotos")]
    public async Task RemovePhotoIds_EmptyOrMalformedGuid_Is400(string value)
    {
        (await ReadAsync(null, value)).Errors.ShouldContainKey("removePhotoIds");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task RemovePhotoIds_MoreThanSixteen_IsRefused()
    {
        var many = Enumerable.Range(0, 17).Select(_ => Guid.NewGuid().ToString()).ToArray();

        (await ReadAsync(null, many)).Errors.ShouldContainKey("removePhotoIds");
    }

    [Theory]
    [InlineData("size", "Small,Medium")]
    [InlineData("collar", "Yes,No")]
    [InlineData("showEmail", "true,false")]
    public async Task EditForm_CommaListsInChoiceFields_AreInvalid(string field, string value)
    {
        (await ReadAsync(f => f[field] = value)).Errors.ShouldContainKey(field);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S4")]
    public async Task EditForm_PhoneWithoutShowPhone_IsReadButTheHandlerIgnoresItLater()
    {
        var command = (await ReadAsync(f => f["phone"] = "not a phone")).Command.ShouldNotBeNull();

        command.ShowPhone.ShouldBeFalse();
    }
}
