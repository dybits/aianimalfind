using System.Collections.Frozen;
using Auth.Api.Features.Users;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Describes the query parameters of the operations that have any (the generator does not carry the XML documentation of a
/// parameter object into the document): what each parameter means, its limits and its default.
/// </summary>
internal sealed class QueryParameterDescriptionsOperationTransformer : IOpenApiOperationTransformer
{
    private static readonly FrozenDictionary<string, FrozenDictionary<string, string>> _descriptions =
        new Dictionary<string, FrozenDictionary<string, string>>
        {
            [ListUsersEndpoint.Name] = new Dictionary<string, string>
            {
                ["email"] = "Email prefix, 3 to 254 characters, matched case-insensitively from the start of the address. Example: ben@",
                ["role"] = "Only users holding this role: User, Moderator or Admin (case-sensitive).",
                ["page"] = "1-based page number (default 1).",
                ["pageSize"] = "Users per page, 1 to 50 (default 20).",
            }.ToFrozenDictionary(),
        }.ToFrozenDictionary();

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.OperationId is null
            || !_descriptions.TryGetValue(operation.OperationId, out var descriptions)
            || operation.Parameters is null)
        {
            return Task.CompletedTask;
        }

        foreach (var parameter in operation.Parameters.OfType<OpenApiParameter>())
        {
            if (parameter.Name is not null && descriptions.TryGetValue(parameter.Name, out var description))
            {
                parameter.Description = description;
            }
        }

        return Task.CompletedTask;
    }
}
