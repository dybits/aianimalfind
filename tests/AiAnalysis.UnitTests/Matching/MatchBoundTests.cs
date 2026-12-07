using AiAnalysis.Application.Matching;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-022 US-4: the search bound is derived from the settings, never configured, and never narrower than what can still be stored.</summary>
public sealed class MatchBoundTests
{
    [Fact]
    [Trait("AC", "FEAT-022/US-4/S1")]
    public void Defaults_Give541Km_580DaysAfter_31DaysBefore()
    {
        var (radius, after, before) = MatchBound.For(new MatchingOptions());

        (radius, after, before).ShouldBe((541_000d, 580, 31));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S2")]
    public void FollowsTheSettings_SmallerDistanceLoss_AndLowerMinimum()
    {
        MatchBound.For(new MatchingOptions { DistanceLossPerStep = 0.05 }).RadiusMetres.ShouldBe(879_000d);

        var (radius, after, before) = MatchBound.For(new MatchingOptions { StoredMinScore = 0.03 });

        (radius, after, before).ShouldBe((634_000d, 680, 36));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S2")]
    public void HugeDistances_ClampToHalfTheEarth()
    {
        var radius = MatchBound.For(new MatchingOptions { DistanceStepKm = 100, DistanceLossPerStep = 0.01, StoredMinScore = 0.01 }).RadiusMetres;

        radius.ShouldBe(MatchBound.MaxRadiusMetres);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S2")]
    public void NeverNarrowerThanThePerfectMatchDistance()
    {
        var o = new MatchingOptions { SimilarityFloor = 0.30, SimilarityCeiling = 0.90 };
        var (radius, _, _) = MatchBound.For(o);

        // A perfect appearance at the last whole kilometre inside the bound still reaches the stored minimum.
        HybridScorer.Score(0.1, radius - 1_000, 0, o).Score.ShouldBeGreaterThanOrEqualTo(o.StoredMinScore);
    }

    public static TheoryData<double, double, double, double, double, double> Grid()
    {
        var data = new TheoryData<double, double, double, double, double, double>();
        foreach (var step in new[] { 5d, 15d, 50d })
        {
            foreach (var loss in new[] { 0.02, 0.08, 0.3, 0.5 })
            {
                foreach (var half in new[] { 3d, 7d, 30d })
                {
                    foreach (var lateStep in new[] { 7d, 14d, 30d })
                    {
                        foreach (var lateLoss in new[] { 0.03, 0.07, 0.2 })
                        {
                            foreach (var min in new[] { 0.02, 0.05, 0.2, 0.5 })
                            {
                                data.Add(step, loss, half, lateStep, lateLoss, min);
                            }
                        }
                    }
                }
            }
        }

        return data;
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-4/S1")]
    [MemberData(nameof(Grid))]
    public void Property_OneUnitBeyondTheBoundIsNeverStored_AndAtTheBoundItStillCan(double step, double loss, double half, double lateStep, double lateLoss, double min)
    {
        var o = new MatchingOptions { DistanceStepKm = step, DistanceLossPerStep = loss, EarlyHalfLifeDays = half, LateStepDays = lateStep, LateLossPerStep = lateLoss, StoredMinScore = min, SimilarityFloor = 0.30, SimilarityCeiling = 0.90 };
        if (!new MatchingOptionsValidator().Validate(null, o).Succeeded)
        {
            return;
        }

        var (radius, after, before) = MatchBound.For(o);
        const double perfect = 0.1; // appearance 1.0

        if (radius < MatchBound.MaxRadiusMetres)
        {
            HybridScorer.Score(perfect, radius + 1_000, 0, o).Score.ShouldBeLessThan(min);
            HybridScorer.Score(perfect, Math.Max(0, radius - 1_000), 0, o).Score.ShouldBeGreaterThanOrEqualTo(min);
        }

        HybridScorer.Score(perfect, 0, after + 1, o).Score.ShouldBeLessThan(min);
        HybridScorer.Score(perfect, 0, after - 1, o).Score.ShouldBeGreaterThanOrEqualTo(min);
        HybridScorer.Score(perfect, 0, -(before + 1), o).Score.ShouldBeLessThan(min);
        HybridScorer.Score(perfect, 0, -(before - 1), o).Score.ShouldBeGreaterThanOrEqualTo(min);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S1")]
    public void RankParameters_FollowTheOptions_AndAreOneSourceForSqlAndScorer()
    {
        var p = RankParameters.From(new MatchingOptions { SimilarityFloor = 0.30, SimilarityCeiling = 0.90 });

        p.SimFloor.ShouldBe(0.30);
        p.SimRange.ShouldBe(0.60, 1e-12);
        p.GeoLnPerMetre.ShouldBe(Math.Log(0.92) / 15_000, 1e-15);
        p.LateLnPerDay.ShouldBe(Math.Log(0.93) / 14, 1e-15);
        p.EarlyLnPerDay.ShouldBe(Math.Log(0.5) / 7, 1e-15);
        p.MinRankScore.ShouldBe(0.0495, 1e-12);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S3")]
    public void TheBound_IsNotAConfiguredLimit()
    {
        var names = typeof(MatchingOptions).GetProperties().Select(property => property.Name).ToList();

        names.ShouldNotContain(name => name.Contains("Radius", StringComparison.OrdinalIgnoreCase) || name.Contains("Window", StringComparison.OrdinalIgnoreCase));
        names.ShouldNotContain("MinScore");
        names.ShouldNotContain("Weights");
    }
}
