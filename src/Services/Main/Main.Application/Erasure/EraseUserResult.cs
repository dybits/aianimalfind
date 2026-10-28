namespace Main.Application.Erasure;

/// <summary>What one erase call did (FEAT-010). Counted for this call only: a repeated call finds nothing and answers zeros.</summary>
/// <param name="ListingsErased">Listings hard-deleted by this call (any status, soft-deleted ones included).</param>
/// <param name="PhotoFoldersPending">Photo folders handed to Main's retrier for asynchronous deletion from Blob (one per erased listing; the call never deletes Blob folders inline).</param>
/// <param name="ContactRequestsDeleted">Contact requests deleted by this call (FEAT-011; requester, author or target owner), with their attachments and queued e-mails.</param>
public sealed record EraseUserResult(int ListingsErased, int PhotoFoldersPending, int ContactRequestsDeleted = 0);
