using Pulse.Application.Common.Interfaces;
using Pulse.Domain.Permissions;

namespace Pulse.Application.Users;

/// <summary>
/// RBAC port (RB-20), adapted from Cadence's UserManagementScope — but simpler, matching Pulse's own
/// real confinement, which is role-eligibility only (<see cref="Domain.Engineers.Roles.CreatableByDeptHead"/>):
/// unlike Cadence, Pulse's handlers never additionally check that the target (or the team they're
/// placed in) actually belongs to the caller's own department — only that the ROLE being
/// created/assigned/removed is one the caller's department may hold. Confirmed directly against
/// UsersController/ImportUsersCommand before this cutover; porting Cadence's team/department
/// membership check here would be a real behavior change, not a faithful translation.
///
/// Organisation scope is unrestricted; Department scope confines the caller to roles
/// <see cref="Domain.Engineers.Roles.CreatableByDeptHead"/> admits for their own role; anything
/// else is refused outright (no unscoped fallback for writes).
/// </summary>
public static class UserManagementScope
{
    public record Problem(string Code, string Message);

    /// <param name="permissionKey">Defaults to "users.manage"; ImportUsersCommand passes
    /// "import.users" instead — a genuinely different permission (AnyHead-gated, excludes
    /// project_manager/product_manager, unlike users.manage's PmOrAbove), but the exact same
    /// Organisation-vs-Department-vs-nothing shape once resolved.</param>
    public static async Task<(bool? IsOrgWide, Problem? Problem)> ResolveAsync(
        Guid actorId, IRoleAccessResolver resolver, CancellationToken ct, string permissionKey = "users.manage")
    {
        var resolved = await resolver.ResolveAsync(actorId, ct);
        var scope = resolved.TryGetValue(permissionKey, out var granted) ? granted : (Scope?)null;

        return scope switch
        {
            Scope.Organisation => (true, null),
            Scope.Department => (false, null),
            _ => (null, new Problem("FORBIDDEN", "You do not have access to manage users.")),
        };
    }
}
