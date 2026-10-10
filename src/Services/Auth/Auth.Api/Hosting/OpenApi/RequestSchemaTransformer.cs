using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Features.Refresh;
using Auth.Api.Features.Register;
using Auth.Api.Features.Users;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Auth.Api.Hosting.OpenApi;

/// <summary>
/// Makes the request schemas say what the server does. The DTOs use nullable members so that a missing field reaches the
/// validator and gets a field-level 400 instead of a binding failure; the generated schema must not repeat that
/// implementation detail. Register and login require both fields, non-null. Refresh and logout accept an empty body or an
/// empty token (answers 401 and 204), so their token is optional.
/// </summary>
internal sealed class RequestSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        var type = context.JsonTypeInfo.Type;
        if (context.JsonPropertyInfo is not null)
        {
            return Task.CompletedTask;
        }

        if (type == typeof(RegisterRequest) || type == typeof(LoginRequest))
        {
            RequireNonNull(schema, "email", "password");
        }
        else if (type == typeof(GoogleSignInRequest))
        {
            RequireNonNull(schema, "idToken", "nonceVerifier");
        }
        else if (type == typeof(GrantRoleRequest))
        {
            RequireNonNull(schema, "role");
        }
        else if (type == typeof(RefreshRequest) || type == typeof(LogoutRequest))
        {
            schema.Required?.Remove("refreshToken");
        }

        return Task.CompletedTask;
    }

    internal static void RequireNonNull(OpenApiSchema schema, params string[] properties)
    {
        schema.Required ??= new HashSet<string>();
        foreach (var name in properties)
        {
            schema.Required.Add(name);
            if (schema.Properties is not null
                && schema.Properties.TryGetValue(name, out var property)
                && property is OpenApiSchema concrete
                && concrete.Type is { } propertyType)
            {
                concrete.Type = propertyType & ~JsonSchemaType.Null;
            }
        }
    }
}
