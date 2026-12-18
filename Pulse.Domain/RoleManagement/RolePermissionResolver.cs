using Pulse.Domain.Permissions;

namespace Pulse.Domain.RoleManagement;

/// <summary>
/// RBAC port: "Their access is the union of their roles, at the widest scope any role grants." Pure
/// function over already-loaded Role entities — callers resolve which assignments are currently active
/// (RoleAssignment.IsActiveOn) and which roles those point to before calling this.
/// </summary>
public static class RolePermissionResolver
{
    public static IReadOnlyDictionary<string, Scope> Resolve(IEnumerable<Role> activeRoles)
    {
        var result = new Dictionary<string, Scope>();
        foreach (var role in activeRoles)
        {
            if (!role.IsActive) continue;
            foreach (var grant in role.Permissions)
            {
                if (!result.TryGetValue(grant.PermissionKey, out var existing) || grant.Scope > existing)
                    result[grant.PermissionKey] = grant.Scope;
            }
        }
        return result;
    }
}
