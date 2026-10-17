using Main.Application.Abstractions;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace Main.Infrastructure.Persistence;

/// <summary>EF Core's sequential GUID generator, used where a key must be known before the row is saved (blob names).</summary>
internal sealed class EfSequentialIdGenerator : ISequentialIdGenerator
{
    private readonly SequentialGuidValueGenerator _generator = new();

    public Guid NewId() => _generator.Next(null!);
}
