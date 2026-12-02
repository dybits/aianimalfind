using System.Text.Json;
using AIAnimalFind.Contracts.Listings;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Outbox;

public sealed class OutboxWriterTests : IDisposable
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void AddListingErased_WritesOneRowWithTheContractNameAndTheListingIdOnly()
    {
        var listingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        new OutboxWriter(_db).AddListingErased(listingId, ListingBuilder.Now);

        var row = _db.OutboxMessages.Local.ShouldHaveSingleItem();
        row.Type.ShouldBe("ListingErasedV1");
        row.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.DispatchedAt.ShouldBeNull();
        var message = JsonSerializer.Deserialize<ListingErasedV1>(row.Payload, _json)!;
        message.ListingId.ShouldBe(listingId);
        message.MessageId.ShouldBe(row.MessageId);
        message.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.Payload.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        row.Payload.ShouldNotContain("@");
        row.Payload.ShouldNotContain("latitude");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void AddListingErased_TwoListings_GetDifferentMessageIds()
    {
        var writer = new OutboxWriter(_db);

        writer.AddListingErased(Guid.NewGuid(), ListingBuilder.Now);
        writer.AddListingErased(Guid.NewGuid(), ListingBuilder.Now);

        _db.OutboxMessages.Local.Select(row => row.MessageId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public void AddListingStateChanged_WritesOnePendingRowWithTheContractNameAndOnlyTheListingId()
    {
        var listingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        new OutboxWriter(_db).AddListingStateChanged(listingId, ListingBuilder.Now);

        var row = _db.OutboxMessages.Local.ShouldHaveSingleItem();
        row.Type.ShouldBe("ListingStateChangedV1");
        row.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.DispatchedAt.ShouldBeNull();
        row.Attempts.ShouldBe(0);
        row.MessageId.Version.ShouldBe(7);

        var payload = JsonSerializer.Deserialize<ListingStateChangedV1>(row.Payload, _json)!;
        payload.ListingId.ShouldBe(listingId);
        row.Payload.ShouldNotContain("Author");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public void AddListingStateChanged_OneRowPerCall_SoOneRowPerTriggeringCommand()
    {
        var writer = new OutboxWriter(_db);

        writer.AddListingStateChanged(Guid.NewGuid(), ListingBuilder.Now);
        writer.AddListingStateChanged(Guid.NewGuid(), ListingBuilder.Now);

        _db.OutboxMessages.Local.Count.ShouldBe(2);
        _db.OutboxMessages.Local.Select(row => row.MessageId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public void AddListingStateChanged_EmptyId_Throws()
    {
        Should.Throw<ArgumentException>(() => new OutboxWriter(_db).AddListingStateChanged(Guid.Empty, ListingBuilder.Now));
    }

    [Theory]
    [InlineData("{\"listingId\":\"11111111-2222-3333-4444-555555555555\",\"traceParent\":\"00-aa-bb-01\"}", true)]
    [InlineData("{\"listingId\":\"00000000-0000-0000-0000-000000000000\"}", false)]
    [InlineData("not json", false)]
    [InlineData("null", false)]
    public void TryParse_ReadsOnlyAValidPayload(string payload, bool valid)
    {
        (ListingStateChangedV1.TryParse(payload) is not null).ShouldBe(valid);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void AddListingPurged_WritesOnePendingRowWithTheInternalTypeAndTheListingIdOnly()
    {
        var listingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        new OutboxWriter(_db).AddListingPurged(listingId, ListingBuilder.Now);

        var row = _db.OutboxMessages.Local.ShouldHaveSingleItem();
        row.Type.ShouldBe("ListingPurgedV1");
        row.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.DispatchedAt.ShouldBeNull();
        var payload = ListingPurgedV1.TryParse(row.Payload).ShouldNotBeNull();
        payload.ListingId.ShouldBe(listingId);
        payload.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.Payload.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        row.Payload.ShouldNotContain("@");
        row.Payload.ShouldNotContain("latitude");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void AddListingPurged_EmptyId_Throws()
    {
        Should.Throw<ArgumentException>(() => new OutboxWriter(_db).AddListingPurged(Guid.Empty, ListingBuilder.Now));
    }

    [Theory]
    [Trait("AC", "FEAT-028/US-1/S1")]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"listingId\":\"00000000-0000-0000-0000-000000000000\",\"occurredAt\":\"2026-10-14T12:00:00+00:00\"}")]
    public void ListingPurgedPayload_Unreadable_IsNull(string payload)
    {
        ListingPurgedV1.TryParse(payload).ShouldBeNull();
    }
}
