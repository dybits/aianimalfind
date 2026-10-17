namespace Main.Domain.Listings;

/// <summary>The search radius of a listing in metres: 50 to 10 000 (BR-4, US-1).</summary>
public readonly record struct Radius
{
    public const int MinMetres = 50;
    public const int MaxMetres = 10_000;

    private Radius(int metres) => Metres = metres;

    public int Metres { get; }

    /// <summary>The radius that public responses show: never smaller than the 300 m grid of the public point (ADR-0015).</summary>
    public int PublicMetres => Math.Max(Metres, (int)LocationFuzzer.CellMetres);

    public static Radius Create(int metres) =>
        metres is < MinMetres or > MaxMetres
            ? throw new DomainException("radiusMetres", DomainErrorCodes.RadiusOutOfRange)
            : new Radius(metres);
}
