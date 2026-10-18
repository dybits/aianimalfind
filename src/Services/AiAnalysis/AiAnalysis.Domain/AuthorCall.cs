namespace AiAnalysis.Domain;

/// <summary>
/// One model call made for an author (<c>ai.AuthorCalls</c>): the per-author 24-hour cap counts these rows. They have no foreign key to the
/// listing on purpose, so deleting or purging a listing does not give the author a fresh budget. Written by atomic SQL only; rows older than
/// the window are removed when the author's next call is reserved.
/// </summary>
public sealed class AuthorCall
{
    // For EF Core.
    private AuthorCall()
    {
        AuthorRef = [];
    }

    public long Id { get; private set; }

    /// <summary>The 32-byte author reference (SHA-256 hash).</summary>
    public byte[] AuthorRef { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
