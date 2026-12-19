using Pulse.Application.Auth;
using Pulse.Application.Common.Interfaces;

namespace Pulse.Application.RoleManagement;

/// <summary>A role is sensitive when it carries any permission above the Standard tier. Worked out from
/// the role's live grants and the catalog, so there is no list of role names to keep up to date.</summary>
public static class SensitiveRoles
{
    public const string CreateRefusal =
        "This role needs a second person's approval. Create the account with another role, then give this role from the user's page.";

    public static async Task<bool> IsSensitiveAsync(string roleName, IRoleRepository roles, CancellationToken ct)
    {
        var role = await roles.GetByNameAsync(roleName, ct);
        return role is not null && role.Permissions.Any(p =>
            PermissionCatalog.All.TryGetValue(p.PermissionKey, out var permission)
            && permission.TierByScope.TryGetValue(p.Scope, out var tier)
            && tier != PermissionCatalog.Tier.Standard);
    }
}
