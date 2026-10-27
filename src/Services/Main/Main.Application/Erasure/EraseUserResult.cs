namespace Main.Application.Erasure;

/// <summary>What one erase call did (FEAT-010). Counted for this call only: a repeated call finds nothing and answers zeros.</summary>
/// <param name="ListingsErased">Listings hard-deleted by this call (any status, soft-deleted ones included).</param>
/// <param name="PhotoFoldersPending">Photo folders this call could not delete from Blob; Main's retrier finishes them.</param>
public sealed record EraseUserResult(int ListingsErased, int PhotoFoldersPending);
