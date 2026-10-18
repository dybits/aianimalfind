namespace AiAnalysis.Domain;

/// <summary>The embedding of a listing's merged traits (<c>ai.ListingEmbeddings</c>, native <c>vector(1536)</c>). Vectors of different models are never compared.</summary>
public sealed class ListingEmbedding
{
    /// <summary>The number of dimensions of <c>text-embedding-3-small</c>.</summary>
    public const int Dimensions = 1536;

    // For EF Core.
    private ListingEmbedding()
    {
        ModelId = string.Empty;
        Vector = [];
        TraitsHash = [];
    }

    public ListingEmbedding(Guid listingId, string modelId, float[] vector, byte[] traitsHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(vector);
        ArgumentNullException.ThrowIfNull(traitsHash);

        if (vector.Length != Dimensions)
        {
            throw new ArgumentException($"An embedding has {Dimensions} dimensions.", nameof(vector));
        }

        ListingId = listingId;
        ModelId = modelId;
        Vector = vector;
        TraitsHash = traitsHash;
        CreatedAt = now;
    }

    public Guid ListingId { get; private set; }

    public string ModelId { get; private set; }

    public float[] Vector { get; private set; }

    /// <summary>The hash of the text the vector was made from.</summary>
    public byte[] TraitsHash { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Replaces the vector (the traits changed or the model did).</summary>
    public void Update(string modelId, float[] vector, byte[] traitsHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(vector);
        ArgumentNullException.ThrowIfNull(traitsHash);

        if (vector.Length != Dimensions)
        {
            throw new ArgumentException($"An embedding has {Dimensions} dimensions.", nameof(vector));
        }

        ModelId = modelId;
        Vector = vector;
        TraitsHash = traitsHash;
        CreatedAt = now;
    }
}
