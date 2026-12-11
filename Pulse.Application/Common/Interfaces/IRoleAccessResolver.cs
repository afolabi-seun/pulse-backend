using Pulse.Domain.Permissions;

namespace Pulse.Application.Common.Interfaces;

/// <summary>
/// RBAC port. Reads the engineer's actual, currently active RoleAssignment row(s) and unions the
/// Role(s) those point to — today always exactly one (IRoleAssignmentSync keeps it that way;
/// multiple simultaneous roles per person is a later phase), but the union already works for more
/// than one, since RolePermissionResolver takes any IEnumerable&lt;Role&gt;. Used by
/// Pulse.Api.Authorization.RequiresPermissionAttribute. Unlike Cadence, there is no bare-role-name
/// bridge overload here — Cadence kept one only to support its own now-retired incremental-build
/// scaffolding (Scoped*Policy prototypes), which this port has no equivalent of.
/// </summary>
public interface IRoleAccessResolver
{
    Task<IReadOnlyDictionary<string, Scope>> ResolveAsync(Guid engineerId, CancellationToken ct = default);
}
