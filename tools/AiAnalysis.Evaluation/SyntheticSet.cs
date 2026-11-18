using AiAnalysis.Domain;

namespace AiAnalysis.Evaluation;

/// <summary>
/// A generated labelled set (for a dry run without real data): <c>n</c> true pairs, each with a "hard negative" - a Found listing whose picture is
/// closer to the Lost one than the true counterpart's, but that is far away and weeks later. The same seed always gives the same set, so a result can
/// be repeated. The vectors are random directions with controlled noise; nothing here is a real animal.
/// </summary>
internal static class SyntheticSet
{
    public const int Dimensions = 16;

    public static LabelledSet Generate(int pairs, int seed)
    {
        if (pairs is < 1 or > 5000)
        {
            throw new LabelledSetException("--synthetic must be between 1 and 5000.");
        }

        var random = new Random(seed);
        var listings = new List<EvalListing>();
        var labelled = new List<EvalPair>();
        var start = new DateOnly(2026, 3, 1);
        for (var i = 0; i < pairs; i++)
        {
            var baseDirection = Direction(random);
            var lat = 54.0 + (random.NextDouble() * 2);
            var lon = 24.0 + (random.NextDouble() * 2);
            var day = start.AddDays(random.Next(0, 120));
            var author = $"author-{i}";

            var lost = NextGuid(random);
            var found = NextGuid(random);
            var decoy = NextGuid(random);
            var lostVector = Noisy(baseDirection, 0.35, random);

            // The true counterpart: a noisy copy of the same animal, a few kilometres and days away.
            listings.Add(new EvalListing(lost, ListingKind.Lost, SpeciesKind.Dog, day, new GeoPoint(lat, lon), author, lostVector));
            listings.Add(new EvalListing(found, ListingKind.Found, SpeciesKind.Dog, day.AddDays(random.Next(0, 6)), new GeoPoint(lat + (random.NextDouble() * 0.03), lon + (random.NextDouble() * 0.03)), $"finder-{i}", Noisy(baseDirection, 0.4, random)));

            // The hard negative: a picture closer to the Lost one, but 30 to 80 km away and 40 to 55 days later.
            listings.Add(new EvalListing(decoy, ListingKind.Found, SpeciesKind.Dog, day.AddDays(random.Next(40, 56)), new GeoPoint(lat + 0.3 + (random.NextDouble() * 0.4), lon + 0.3 + (random.NextDouble() * 0.4)), $"decoy-{i}", Noisy(lostVector, 0.2, random)));
            labelled.Add(new EvalPair(lost, found));
        }

        return new LabelledSet(listings, labelled);
    }

    private static Guid NextGuid(Random random)
    {
        var bytes = new byte[16];
        random.NextBytes(bytes);
        return new Guid(bytes);
    }

    private static float[] Direction(Random random) => Normalise([.. Enumerable.Range(0, Dimensions).Select(_ => (float)((random.NextDouble() * 2) - 1))]);

    private static float[] Noisy(float[] direction, double noise, Random random) =>
        Normalise([.. direction.Select(value => value + (float)(((random.NextDouble() * 2) - 1) * noise))]);

    private static float[] Normalise(float[] vector)
    {
        var norm = Math.Sqrt(vector.Sum(value => (double)value * value));
        return norm == 0 ? vector : [.. vector.Select(value => (float)(value / norm))];
    }
}
