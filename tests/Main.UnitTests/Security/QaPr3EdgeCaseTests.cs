using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Features.MyListings;
using Main.Application.Listings.Details;
using Main.Application.Listings.Mine;
using Main.Domain;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence.Migrations;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Options;

namespace Main.UnitTests.Security;

/// <summary>QA edge cases for FEAT-008 PR 3 (US-4): the type x sighting x where-now matrix, names, photos, 409 before 400, public output, migration text.</summary>
public sealed class QaPr3EdgeCaseTests : IDisposable
{
    private readonly ManageListingFixture _manage = new();

    public void Dispose() => _manage.Dispose();

    // ---- create matrix: type x sighting x kind x name ----------------------------------------------------------------------------------

    public static TheoryData<ListingType, bool, WhereNowKind?, string?> CreateMatrix()
    {
        var data = new TheoryData<ListingType, bool, WhereNowKind?, string?>();
        foreach (var type in new[] { ListingType.Lost, ListingType.Found })
        {
            foreach (var sighting in new[] { false, true })
            {
                foreach (var kind in new WhereNowKind?[] { null, WhereNowKind.WithFinder, WhereNowKind.Shelter, WhereNowKind.VetClinic })
                {
                    foreach (var name in new[] { null, "Home shelter", "   " })
                    {
                        data.Add(type, sighting, kind, name);
                    }
                }
            }
        }

        return data;
    }

    private static string? ExpectedCode(ListingType type, bool sighting, WhereNowKind? kind, string? name)
    {
        if (sighting && type == ListingType.Lost)
        {
            return DomainErrorCodes.SightingOnlyNotFound;
        }

        var carries = type == ListingType.Found && !sighting;
        if (!carries)
        {
            return kind is not null || !string.IsNullOrWhiteSpace(name) ? DomainErrorCodes.WhereNowNotAllowed : null;
        }

        if (kind is null)
        {
            return DomainErrorCodes.WhereNowRequired;
        }

        if (kind == WhereNowKind.WithFinder)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(name) ? DomainErrorCodes.WhereNowNameRequired : null;
    }

    [Theory]
    [MemberData(nameof(CreateMatrix))]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [Trait("AC", "FEAT-008/US-4/S4")]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Create_TheWholeMatrix_FollowsOneRule(ListingType type, bool sighting, WhereNowKind? kind, string? name)
    {
        var data = ListingBuilder.New(type, photos: 1, sightingOnly: sighting) with { WhereNow = kind, WhereNowName = name };
        var expected = ExpectedCode(type, sighting, kind, name);

        if (expected is not null)
        {
            Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(expected);
            return;
        }

        var listing = Listing.Create(data, ListingBuilder.Now);
        listing.WhereNow.ShouldBe(kind);
        listing.WhereNowName.ShouldBe(kind is WhereNowKind.Shelter or WhereNowKind.VetClinic ? name!.Trim() : null);
        listing.SightingOnly.ShouldBe(sighting);
        listing.Type.ShouldBe(type);
    }

    // ---- edit: toggling the sighting flag, a type that cannot change ---------------------------------------------------------------------------

    private static ListingEdit EditOf(bool sightingOnly, WhereNowKind? kind, string? name, IReadOnlyList<Guid>? remove = null, int added = 0) => new(
        new DateOnly(2026, 10, 14), "Vilnius, Antakalnis", GeoPoint.Create(54.7234, 25.3321), 500, "Text", null, null, null, null,
        CollarInfo.Unknown, sightingOnly, false, null, remove ?? [], [.. Enumerable.Range(1, added).Select(n => new NewListingPhoto(new Guid($"00000000-0000-0000-0000-{n + 50:D12}"), 800, 600, 1, 1))],
        kind, name);

    private static Listing Stored(ListingType type, bool sighting, WhereNowKind? kind = null, string? name = null) =>
        Listing.Create(ListingBuilder.New(type, photos: 1, sightingOnly: sighting, whereNow: kind, whereNowName: name), ListingBuilder.Now);

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void Edit_ShelterToSightingAndBack_ClearsTheNameThenRequiresAKind()
    {
        var listing = Stored(ListingType.Found, false, WhereNowKind.Shelter, "Vilnius city shelter");
        var later = ListingBuilder.Now.AddHours(1);

        listing.Edit(EditOf(true, null, null), later);
        (listing.SightingOnly, listing.WhereNow, listing.WhereNowName).ShouldBe((true, null, null));

        Should.Throw<DomainException>(() => listing.Edit(EditOf(false, null, null), later)).Code.ShouldBe(DomainErrorCodes.WhereNowRequired);
        (listing.SightingOnly, listing.WhereNow).ShouldBe((true, null));

        listing.Edit(EditOf(false, WhereNowKind.VetClinic, "Antakalnis vet clinic"), later);
        (listing.SightingOnly, listing.WhereNow, listing.WhereNowName).ShouldBe((false, WhereNowKind.VetClinic, "Antakalnis vet clinic"));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S8")]
    [InlineData(WhereNowKind.WithFinder, null)]
    [InlineData(WhereNowKind.Shelter, "Vilnius city shelter")]
    public void Edit_SightingOnWithAKindSent_IsRefused_AndTheStoredValuesStay(WhereNowKind kind, string? name)
    {
        var listing = Stored(ListingType.Found, false, WhereNowKind.Shelter, "Vilnius city shelter");

        Should.Throw<DomainException>(() => listing.Edit(EditOf(true, kind, name), ListingBuilder.Now.AddHours(1))).Code.ShouldBe(DomainErrorCodes.WhereNowNotAllowed);

        (listing.SightingOnly, listing.WhereNow, listing.WhereNowName).ShouldBe((false, WhereNowKind.Shelter, "Vilnius city shelter"));
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S9")]
    [InlineData(true, null, null, DomainErrorCodes.SightingOnlyNotFound)]
    [InlineData(false, WhereNowKind.Shelter, "Vilnius city shelter", DomainErrorCodes.WhereNowNotAllowed)]
    [InlineData(false, WhereNowKind.WithFinder, null, DomainErrorCodes.WhereNowNotAllowed)]
    public void Edit_ALostListingCannotBecomeASightingOrGetAWhereNow_TheTypeNeverChanges(bool sighting, WhereNowKind? kind, string? name, string code)
    {
        var listing = Stored(ListingType.Lost, false);

        Should.Throw<DomainException>(() => listing.Edit(EditOf(sighting, kind, name), ListingBuilder.Now.AddHours(1))).Code.ShouldBe(code);

        (listing.Type, listing.SightingOnly, listing.WhereNow).ShouldBe((ListingType.Lost, false, null));
    }

    // ---- photo minimum -------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S5")]
    [InlineData(false, 0, false)]
    [InlineData(false, 1, true)]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)]
    [InlineData(true, 5, true)]
    public void Create_Found_NeedsOnePhoto_SightingToo(bool sighting, int photos, bool accepted)
    {
        var data = ListingBuilder.New(ListingType.Found, photos, sightingOnly: sighting);

        if (accepted)
        {
            Listing.Create(data, ListingBuilder.Now).Photos.Count.ShouldBe(photos);
        }
        else
        {
            Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.PhotosFoundNeedsOne);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public void Create_Lost_NeedsNoPhoto()
    {
        Listing.Create(ListingBuilder.New(ListingType.Lost, photos: 0), ListingBuilder.Now).Photos.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S5")]
    [InlineData(false)]
    [InlineData(true)]
    public void Edit_RemovingTheOnlyPhotoOfAFound_OrASighting_IsRefused_UnlessANewOneIsAdded(bool sighting)
    {
        var listing = Stored(ListingType.Found, sighting, sighting ? null : WhereNowKind.WithFinder);
        var only = listing.Photos.Single().Id;
        var kind = sighting ? (WhereNowKind?)null : WhereNowKind.WithFinder;

        Should.Throw<DomainException>(() => listing.Edit(EditOf(sighting, kind, null, [only]), ListingBuilder.Now.AddHours(1))).Code.ShouldBe(DomainErrorCodes.PhotosFoundNeedsOne);
        listing.Photos.Count.ShouldBe(1);

        listing.Edit(EditOf(sighting, kind, null, [only], added: 1), ListingBuilder.Now.AddHours(1));
        listing.Photos.Count.ShouldBe(1);
        listing.Photos.Single().Id.ShouldNotBe(only);
    }

    // ---- the place name -------------------------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData(1, DomainErrorCodes.WhereNowNameLength)]
    [InlineData(2, null)]
    [InlineData(100, null)]
    [InlineData(101, DomainErrorCodes.WhereNowNameLength)]
    [InlineData(5000, DomainErrorCodes.WhereNowNameLength)]
    public void Name_Boundaries_ForBothKinds(int length, string? code)
    {
        foreach (var kind in new[] { WhereNowKind.Shelter, WhereNowKind.VetClinic })
        {
            var name = new string('n', length);
            if (code is null)
            {
                WhereNow.Resolve(ListingType.Found, false, kind, name).ShouldBe((kind, name));
            }
            else
            {
                Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, kind, name)).Code.ShouldBe(code);
            }
        }
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData("  ab  ", "ab")]
    [InlineData(" Vilnius city shelter ", "Vilnius city shelter")]
    [InlineData("Žvėryno gyvūnų prieglauda", "Žvėryno gyvūnų prieglauda")]
    [InlineData("St. Mary's \"Paws\" & Co <clinic>", "St. Mary's \"Paws\" & Co <clinic>")]
    public void Name_IsTrimmed_AndOrdinaryTextIsKeptAsTyped(string typed, string stored)
    {
        WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, typed).Name.ShouldBe(stored);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Name_OfExactly100CharactersPlusPadding_IsAccepted_AndOf101AfterTrimmingIsNot()
    {
        WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, "  " + new string('n', 100) + "  ").Name!.Length.ShouldBe(100);
        Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, "  " + new string('n', 101) + "  ")).Code
            .ShouldBe(DomainErrorCodes.WhereNowNameLength);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S7")]
    [InlineData("shelter‮evil")]
    [InlineData("‮shelter")]
    [InlineData("shel​ter")]
    [InlineData("shel⁦ter")]
    [InlineData("shelter\u0000x")]
    [InlineData("shel\nter")]
    [InlineData("shel\rter")]
    [InlineData("shel\tter")]
    [InlineData("shel\u007Fter")]
    [InlineData("shel﻿ter")]
    public void Name_WithControlOrBidiCharacters_IsUnsafe_OnTheRawText(string name)
    {
        Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, WhereNowKind.VetClinic, name)).Code.ShouldBe(DomainErrorCodes.WhereNowNameUnsafe);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S7")]
    public void Name_UnsafeBeatsLength_SoTheMessageNeverHintsAtTheRealText()
    {
        Should.Throw<DomainException>(() => WhereNow.Resolve(ListingType.Found, false, WhereNowKind.Shelter, new string('n', 150) + "‮")).Code
            .ShouldBe(DomainErrorCodes.WhereNowNameUnsafe);
    }

    // ---- WithFinder drops the name, whatever it says -------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [InlineData("My street 5, Vilnius")]
    [InlineData("a")]
    [InlineData("‮bidi")]
    [InlineData("   ")]
    public void WithFinder_DropsAnyName_EvenOneThatWouldBeRefusedForAShelter(string name)
    {
        WhereNow.Resolve(ListingType.Found, false, WhereNowKind.WithFinder, name).ShouldBe((WhereNowKind.WithFinder, null));

        var listing = Listing.Create(ListingBuilder.New(whereNow: WhereNowKind.WithFinder, whereNowName: name), ListingBuilder.Now);
        listing.WhereNowName.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void Edit_ClinicToWithFinder_DropsTheStoredNameAndAnyNewOne()
    {
        var listing = Stored(ListingType.Found, false, WhereNowKind.VetClinic, "Antakalnis vet clinic");

        listing.Edit(EditOf(false, WhereNowKind.WithFinder, "My street 5"), ListingBuilder.Now.AddHours(1));

        (listing.WhereNow, listing.WhereNowName).ShouldBe((WhereNowKind.WithFinder, null));
    }

    // ---- public output never shows a finder name ------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void PublicDetails_ForAListingPublishedWithAFinderName_NeverCarryTheName()
    {
        var listing = Listing.Create(ListingBuilder.New(whereNow: WhereNowKind.WithFinder, whereNowName: "Leaky finder name"), ListingBuilder.Now);
        var view = ListingViews.ForPublic(ManageListingFixture.RowOf(listing));

        var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view), JsonForTests.Options);

        json.ShouldNotContain("Leaky finder name");
        json.ShouldContain("\"whereNow\":{\"kind\":\"WithFinder\"}");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void PublicDetails_TheJsonHasNoFinderFieldAtAll()
    {
        var view = ListingViews.ForPublic(RowBuilder.Public(whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter"));

        var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view), JsonForTests.Options);

        foreach (var forbidden in new[] { "finderName", "finderAddress", "authorName", "address\"" })
        {
            json.ShouldNotContain(forbidden, Case.Insensitive);
        }
    }

    // ---- 409 before 400 ----------------------------------------------------------------------------------------------------------------------------

    private async Task<IResult> PutAsync(Listing stored, string version, Action<Dictionary<string, string>> change)
    {
        var fields = new Dictionary<string, string>
        {
            ["version"] = version,
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7234",
            ["longitude"] = "25.3321",
            ["radiusMetres"] = "600",
        };
        change(fields);
        var context = await MultipartRequest.BuildAsync(fields);
        return await EditListingEndpoint.HandleAsync(
            stored.Id, context.Request, MultipartRequest.Principal(), _manage.EditHandler(), Options.Create(_manage.Options), TestContext.Current.CancellationToken);
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S8")]
    [InlineData("none", null)]
    [InlineData("Shelter", "")]
    [InlineData("Shelter", "x")]
    [InlineData("Shelter", "name‮")]
    public async Task Put_AStaleVersionWithAnInvalidWhereNow_Is409_NotA400(string kind, string? name)
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _manage.WithRow(stored).WithTransaction(stored);

        var result = await PutAsync(stored, Convert.ToBase64String([9, 9, 9]), fields =>
        {
            if (kind != "none")
            {
                fields["whereNow"] = kind;
                fields["whereNowName"] = name!;
            }
        });

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public async Task Put_ACurrentVersionWithTheSameInvalidWhereNow_Is400()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _manage.WithRow(stored).WithTransaction(stored);

        var result = await PutAsync(stored, Convert.ToBase64String(ManageListingFixture.Version), fields => fields["whereNow"] = "Shelter");

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["whereNowName"].ShouldBe(["whereNowName.required"]);
    }

    // ---- the sighting flag in the API shapes ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Search_AndMyListings_AndDetails_ExposeSightingOnly()
    {
        var item = new MyListingSummaryResponse(
            Guid.NewGuid(), "t", ListingType.Found, Species.Cat, ListingStatus.Active, "Vilnius", new DateOnly(2026, 10, 14), null, null, ListingBuilder.Now, null, true, null);
        var myJson = JsonSerializer.Serialize(item, JsonForTests.Options);
        myJson.ShouldContain("\"sightingOnly\":true");
        myJson.ShouldNotContain("whereNowName");

        var details = ListingResponseMapper.ToResponse(ListingViews.ForPublic(RowBuilder.Public()));
        JsonSerializer.Serialize(details, JsonForTests.Options).ShouldContain("\"sightingOnly\":");

        typeof(ListingSummaryResponse).GetProperty(nameof(ListingSummaryResponse.SightingOnly)).ShouldNotBeNull();
    }

    // ---- migration and constraint text ----------------------------------------------------------------------------------------------------------

    private static readonly AddFoundWhereNow _migration = new();

    private static string Constraint(string name) =>
        _migration.UpOperations.OfType<AddCheckConstraintOperation>().Single(c => c.Name == name).Sql;

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Constraint_KindList_MatchesTheEnum()
    {
        var kinds = string.Join(", ", Enum.GetValues<WhereNowKind>().Select(k => (int)k).Order());

        Constraint("CK_Listings_WhereNow").ShouldBe($"[WhereNow] IS NULL OR [WhereNow] IN ({kinds})");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Constraint_Consistency_NamesEveryRule()
    {
        var sql = Constraint("CK_Listings_WhereNowConsistency");

        sql.ShouldContain("[WhereNow] IS NULL AND [WhereNowName] IS NULL AND ([Type] = 1 OR [SightingOnly] = 1)");
        sql.ShouldContain("[Type] = 2 AND [SightingOnly] = 0");
        sql.ShouldContain("[WhereNow] = 1 AND [WhereNowName] IS NULL");
        sql.ShouldContain("[WhereNow] IN (2, 3) AND [WhereNowName] IS NOT NULL AND LEN([WhereNowName]) BETWEEN 2 AND 100");
        ((int)ListingType.Lost).ShouldBe(1);
        ((int)ListingType.Found).ShouldBe(2);
        ((int)WhereNowKind.Shelter).ShouldBe(2);
        ((int)WhereNowKind.VetClinic).ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Constraint_EveryLenTest_IsGuardedByAnIsNotNullTest()
    {
        var sql = Constraint("CK_Listings_WhereNowConsistency");
        var len = sql.IndexOf("LEN(", StringComparison.Ordinal);

        len.ShouldBeGreaterThan(0);
        sql[..len].LastIndexOf("[WhereNowName] IS NOT NULL", StringComparison.Ordinal).ShouldBeGreaterThan(sql[..len].LastIndexOf("[WhereNow] IN (2, 3)", StringComparison.Ordinal));
        sql.Split("LEN(").Length.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Backfill_IsRerunnable_TouchesOnlyNonSightingFound_AndWritesOnlyTheKind()
    {
        var sql = _migration.UpOperations.OfType<SqlOperation>().Single().Sql;

        sql.ShouldStartWith("UPDATE [main].[Listings] SET [WhereNow] = 1 WHERE");
        sql.ShouldContain("[WhereNow] IS NULL");
        sql.ShouldNotContain("WhereNowName");
        sql.ShouldNotContain("DELETE", Case.Insensitive);
        sql.ShouldNotContain("PhotoCount", Case.Insensitive);
        sql.Count(c => c == ';').ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Down_UndoesExactlyWhatUpAdded()
    {
        var down = _migration.DownOperations;

        down.OfType<DropCheckConstraintOperation>().Select(o => o.Name).ShouldBe(["CK_Listings_WhereNowConsistency", "CK_Listings_WhereNow"], ignoreOrder: true);
        down.OfType<DropColumnOperation>().Select(o => o.Name).ShouldBe(["WhereNow", "WhereNowName"], ignoreOrder: true);
        down.Count.ShouldBe(4);
        var ordered = down.ToList();
        ordered.FindIndex(o => o is DropColumnOperation).ShouldBeGreaterThan(ordered.FindLastIndex(o => o is DropCheckConstraintOperation));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Columns_AreNullable_SoOldRowsAndLostListingsNeedNoValue()
    {
        _migration.UpOperations.OfType<AddColumnOperation>().ShouldAllBe(c => c.IsNullable && c.Table == "Listings" && c.Schema == "main");
        _migration.UpOperations.OfType<AddColumnOperation>().ShouldAllBe(c => c.DefaultValue == null && c.DefaultValueSql == null);
    }
}
