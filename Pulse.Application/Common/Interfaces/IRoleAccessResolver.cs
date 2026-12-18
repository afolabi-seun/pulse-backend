using Pulse.Domain.Permissions;

namespace Pulse.Application.Common.Interfaces;

/// <summary>
/// RBAC port. Reads the engineer's actual, currently active RoleAssignment row(s) and unions the
/// Role(s) those point to — RB-04: a person can hold several at once, each contributing its own
/// grants at the widest scope any of them offers a given permission (RolePermissionResolver takes
/// any IEnumerable&lt;Role&gt;). Used by Pulse.Api.Authorization.RequiresPermissionAttribute. Unlike
/// Cadence, there is no bare-role-name bridge overload here — Cadence kept one only to support its
/// own now-retired incremental-build scaffolding (Scoped*Policy prototypes), which this port has no
/// equivalent of.
/// </summary>
public interface IRoleAccessResolver
{
    Task<IReadOnlyDictionary<string, Scope>> ResolveAsync(Guid engineerId, CancellationToken ct = default);

    /// <summary>Every role name this engineer currently, actively holds (RB-04) — what GiveRoleCommand/
    /// RemoveRoleCommand check against to no-op on an already-held role, or refuse removing someone's
    /// only one.</summary>
    Task<IReadOnlySet<string>> GetActiveRoleNamesAsync(Guid engineerId, CancellationToken ct = default);
}
