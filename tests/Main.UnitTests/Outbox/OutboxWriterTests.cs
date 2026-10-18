using System.Text.Json;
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
}
