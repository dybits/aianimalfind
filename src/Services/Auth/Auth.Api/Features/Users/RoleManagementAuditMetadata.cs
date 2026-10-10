using Auth.Infrastructure.Audit;

namespace Auth.Api.Features.Users;

/// <summary>
/// Marks an endpoint of the role management group. When authorization refuses a caller on such an endpoint, the
/// authorization result handler writes the denied-call audit entry 1504 with the operation named here.
/// </summary>
/// <param name="Operation">The operation of the endpoint (grant, revoke, lookup).</param>
internal sealed record RoleManagementAuditMetadata(RoleOperation Operation);
