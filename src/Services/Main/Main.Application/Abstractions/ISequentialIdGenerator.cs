namespace Main.Application.Abstractions;

/// <summary>
/// Chooses a primary key before the row is saved (the photo blobs are uploaded first and their names contain the ids). The
/// implementation is EF Core's sequential GUID generator, so the keys sort well in SQL Server (ADR-0003).
/// </summary>
public interface ISequentialIdGenerator
{
    Guid NewId();
}
