using Main.Application.Listings;
using Main.Domain.Listings;

namespace Main.UnitTests.Application;

/// <summary>The complete visibility matrix (viewer x status x deleted) for the detail and for the photos, from hand-built values.</summary>
public sealed class ListingVisibilityTests
{
    public static TheoryData<ViewerKind, ListingStatus, bool, ListingVisibilityDecision> ListingMatrix => new()
    {
        // Active
        { ViewerKind.Anonymous, ListingStatus.Active, false, ListingVisibilityDecision.ShowPublic },
        { ViewerKind.User, ListingStatus.Active, false, ListingVisibilityDecision.ShowPublic },
        { ViewerKind.Author, ListingStatus.Active, false, ListingVisibilityDecision.ShowAuthor },
        // Closed: "no longer active" for everyone but the author
        { ViewerKind.Anonymous, ListingStatus.Closed, false, ListingVisibilityDecision.Gone },
        { ViewerKind.User, ListingStatus.Closed, false, ListingVisibilityDecision.Gone },
        { ViewerKind.Author, ListingStatus.Closed, false, ListingVisibilityDecision.ShowAuthor },
        // Removed: the same not-found as an unknown id for everyone but the author
        { ViewerKind.Anonymous, ListingStatus.Removed, false, ListingVisibilityDecision.NotFound },
        { ViewerKind.User, ListingStatus.Removed, false, ListingVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Removed, false, ListingVisibilityDecision.ShowAuthor },
        // Deleted: nobody, not even the author
        { ViewerKind.Anonymous, ListingStatus.Active, true, ListingVisibilityDecision.NotFound },
        { ViewerKind.User, ListingStatus.Active, true, ListingVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Active, true, ListingVisibilityDecision.NotFound },
        { ViewerKind.Anonymous, ListingStatus.Closed, true, ListingVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Closed, true, ListingVisibilityDecision.NotFound },
        { ViewerKind.User, ListingStatus.Removed, true, ListingVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Removed, true, ListingVisibilityDecision.NotFound },
    };

    public static TheoryData<ViewerKind, ListingStatus, bool, PhotoVisibilityDecision> PhotoMatrix => new()
    {
        { ViewerKind.Anonymous, ListingStatus.Active, false, PhotoVisibilityDecision.PublicCacheable },
        { ViewerKind.User, ListingStatus.Active, false, PhotoVisibilityDecision.PublicCacheable },
        { ViewerKind.Author, ListingStatus.Active, false, PhotoVisibilityDecision.PublicCacheable },
        { ViewerKind.Anonymous, ListingStatus.Closed, false, PhotoVisibilityDecision.NotFound },
        { ViewerKind.User, ListingStatus.Closed, false, PhotoVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Closed, false, PhotoVisibilityDecision.PrivateNoStore },
        { ViewerKind.Anonymous, ListingStatus.Removed, false, PhotoVisibilityDecision.NotFound },
        { ViewerKind.User, ListingStatus.Removed, false, PhotoVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Removed, false, PhotoVisibilityDecision.PrivateNoStore },
        { ViewerKind.Anonymous, ListingStatus.Active, true, PhotoVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Active, true, PhotoVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Closed, true, PhotoVisibilityDecision.NotFound },
        { ViewerKind.Author, ListingStatus.Removed, true, PhotoVisibilityDecision.NotFound },
        { ViewerKind.User, ListingStatus.Closed, true, PhotoVisibilityDecision.NotFound },
    };

    [Theory]
    [MemberData(nameof(ListingMatrix))]
    [Trait("AC", "FEAT-005/US-5/S1")]
    [Trait("AC", "FEAT-005/US-5/S2")]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void DecideListing_Matrix(ViewerKind viewer, ListingStatus status, bool isDeleted, ListingVisibilityDecision expected)
    {
        ListingVisibility.DecideListing(viewer, status, isDeleted).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(PhotoMatrix))]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void DecidePhoto_Matrix(ViewerKind viewer, ListingStatus status, bool isDeleted, PhotoVisibilityDecision expected)
    {
        ListingVisibility.DecidePhoto(viewer, status, isDeleted).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void UnknownRemovedAndDeleted_AreTheSameAnswerForAVisitor()
    {
        var removed = ListingVisibility.DecideListing(ViewerKind.Anonymous, ListingStatus.Removed, isDeleted: false);
        var deleted = ListingVisibility.DecideListing(ViewerKind.Anonymous, ListingStatus.Active, isDeleted: true);

        removed.ShouldBe(deleted);
        removed.ShouldBe(ListingVisibilityDecision.NotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void APhotoIsNeverEasierToReachThanItsListing()
    {
        foreach (var viewer in Enum.GetValues<ViewerKind>())
        {
            foreach (var status in Enum.GetValues<ListingStatus>())
            {
                foreach (var deleted in new[] { false, true })
                {
                    var listing = ListingVisibility.DecideListing(viewer, status, deleted);
                    var photo = ListingVisibility.DecidePhoto(viewer, status, deleted);

                    if (listing is ListingVisibilityDecision.NotFound or ListingVisibilityDecision.Gone)
                    {
                        photo.ShouldBe(PhotoVisibilityDecision.NotFound, $"{viewer}/{status}/deleted={deleted}");
                    }
                }
            }
        }
    }

    [Fact]
    public void ViewerOf_ComparesTheTokenSubjectWithTheAuthor()
    {
        var author = Guid.NewGuid();

        ListingVisibility.ViewerOf(null, author).ShouldBe(ViewerKind.Anonymous);
        ListingVisibility.ViewerOf(Guid.NewGuid(), author).ShouldBe(ViewerKind.User);
        ListingVisibility.ViewerOf(author, author).ShouldBe(ViewerKind.Author);
    }
}
